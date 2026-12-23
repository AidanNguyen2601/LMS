using System.IO.Compression;
using System.Text.Json;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Packages;

/// <summary>Nhập gói SCORM 1.2 / 2004 / xAPI (zip): giải nén an toàn vào kho file, đọc manifest lấy file khởi chạy.</summary>
public sealed class PackageService(DbContext db, IFileStorage storage, ITenantContext tenant)
{
    public Task<List<ContentPackage>> ListAsync(CancellationToken ct = default) =>
        db.Set<ContentPackage>().AsNoTracking().OrderByDescending(p => p.CreatedAt).ToListAsync(ct);

    public Task<ContentPackage?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.Set<ContentPackage>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);

    /// <summary>Nhập gói, trả gói đầu tiên (gói cmi5 nhiều AU vẫn tạo đủ mỗi AU một gói — xem <see cref="ImportAllAsync"/>).</summary>
    public async Task<ContentPackage> ImportAsync(Stream zipStream, string fileName, string? title, CancellationToken ct = default) =>
        (await ImportAllAsync(zipStream, fileName, title, ct))[0];

    /// <summary>
    /// Nhập gói zip. SCORM/xAPI: một gói. cmi5 nhiều AU: mỗi AU một gói (dùng chung thư mục đã giải nén, cùng StorageFolder),
    /// tên "Tên gói — tên AU"; tạo nhanh một chương với mỗi AU là một bài bằng <see cref="CourseAdminService.AddPackageSectionAsync"/>.
    /// </summary>
    public async Task<List<ContentPackage>> ImportAllAsync(Stream zipStream, string fileName, string? title, CancellationToken ct = default)
    {
        if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new ValidationException("Gói nội dung phải là file .zip.");
        var folderId = Guid.CreateVersion7();
        var folder = $"{tenant.TenantId}/packages/{folderId:N}";
        var target = storage.GetPhysicalPath(folder);
        var result = new List<ContentPackage>();
        // ZipArchive cần stream seek được: chép ra file tạm
        var temp = Path.GetTempFileName();
        try
        {
            await using (var fs = File.Create(temp)) await zipStream.CopyToAsync(fs, ct);
            using var zip = ZipFile.OpenRead(temp);
            var (units, packageTitle, _) = PackageManifestParser.ReadUnitsFromZip(zip);
            Directory.CreateDirectory(target);
            var size = SafeZip.ExtractTo(zip, target);
            var baseTitle = !string.IsNullOrWhiteSpace(title) ? title.Trim()
                : (units.Count == 1 ? units[0].Title : packageTitle) is { Length: > 0 } mt ? mt : Path.GetFileNameWithoutExtension(fileName);
            for (var i = 0; i < units.Count; i++)
            {
                var m = units[i];
                if (!File.Exists(Path.Combine(target, m.LaunchPath.Split('?')[0]))) throw new ValidationException($"Không thấy file khởi chạy {m.LaunchPath} trong gói.");
                result.Add(new ContentPackage
                {
                    Id = i == 0 ? folderId : Guid.CreateVersion7(),
                    OriginalFileName = Path.GetFileName(fileName), StorageFolder = folder, SizeBytes = size,
                    Standard = m.Standard, LaunchPath = m.LaunchPath, ActivityId = m.ActivityId, MoveOn = m.MoveOn, MasteryScore = m.MasteryScore,
                    Title = PackageManifestParser.UnitTitle(baseTitle, m.Title, i, units.Count),
                    UnitTitle = units.Count > 1 ? m.Title : null, SortOrder = i,
                });
            }
        }
        catch (InvalidDataException)
        {
            await storage.DeleteFolderAsync(folder, ct);
            throw new ValidationException("File zip bị lỗi hoặc không đọc được.");
        }
        catch
        {
            await storage.DeleteFolderAsync(folder, ct);
            throw;
        }
        finally { File.Delete(temp); }
        db.AddRange(result);
        await db.SaveChangesAsync(ct);
        return result;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Lesson>().AnyAsync(l => l.PackageId == id, ct)) throw new ValidationException("Gói đang được dùng trong bài giảng.");
        var p = await db.Set<ContentPackage>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("gói nội dung");
        db.Remove(p);
        await db.SaveChangesAsync(ct);
        // Gói cmi5 nhiều AU dùng chung thư mục: chỉ xoá file khi không còn AU nào của gói
        if (!await db.Set<ContentPackage>().AnyAsync(x => x.StorageFolder == p.StorageFolder, ct))
            await storage.DeleteFolderAsync(p.StorageFolder, ct);
    }

    /// <summary>Đường dẫn vật lý của một file trong gói (đã chống truy cập ra ngoài thư mục gói).</summary>
    public string? ResolveFile(ContentPackage package, string relativePath)
    {
        var root = storage.GetPhysicalPath(package.StorageFolder);
        var full = Path.Combine(root, relativePath.Replace('\\', '/').TrimStart('/'));
        return SafeZip.IsInside(root, full) && File.Exists(full) ? Path.GetFullPath(full) : null;
    }
}

/// <summary>SCORM runtime: lưu/đọc dữ liệu CMI cho trình phát (window.API / API_1484_11 ở trình duyệt).</summary>
public sealed class ScormRuntimeService(DbContext db, ProgressService progress)
{
    public async Task<Dictionary<string, string>> GetDataAsync(Guid userId, Guid lessonId, CancellationToken ct = default)
    {
        var rt = await db.Set<ScormRuntime>().AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId && r.LessonId == lessonId, ct);
        return rt is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(rt.DataJson) ?? [];
    }

    public async Task<ScormOutcome> SaveAsync(Guid userId, Guid lessonId, Dictionary<string, string> data, CancellationToken ct = default)
    {
        var lesson = await db.Set<Lesson>().FirstOrDefaultAsync(l => l.Id == lessonId && l.Type == LessonType.Package, ct) ?? throw new NotFoundException("bài SCORM");
        var package = await db.Set<ContentPackage>().FirstOrDefaultAsync(p => p.Id == lesson.PackageId, ct) ?? throw new NotFoundException("gói nội dung");
        if (!await db.Set<Enrollment>().AnyAsync(e => e.UserId == userId && e.CourseId == lesson.CourseId, ct)) throw new ForbiddenException("Bạn chưa ghi danh khoá học.");
        // Giới hạn kích thước để tránh lạm dụng (suspend_data SCORM 2004 tối đa 64k ký tự)
        var limited = data.Where(kv => kv.Key.StartsWith("cmi.") && kv.Key.Length <= 255).Take(2000)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Length > 65536 ? kv.Value[..65536] : kv.Value);
        var rt = await db.Set<ScormRuntime>().FirstOrDefaultAsync(r => r.UserId == userId && r.LessonId == lessonId, ct);
        if (rt is null) db.Add(rt = new ScormRuntime { UserId = userId, LessonId = lessonId, PackageId = package.Id });
        var merged = JsonSerializer.Deserialize<Dictionary<string, string>>(rt.DataJson) ?? [];
        foreach (var kv in limited) merged[kv.Key] = kv.Value;
        rt.DataJson = JsonSerializer.Serialize(merged);
        var outcome = ScormStatusInterpreter.Interpret(package.Standard, merged);
        rt.CompletionStatus = outcome.CompletionStatus;
        rt.SuccessStatus = outcome.SuccessStatus;
        rt.ScoreRaw = outcome.Score;
        await db.SaveChangesAsync(ct);
        if (outcome.Completed) await progress.CompleteByIdAsync(userId, lessonId, ct);
        return outcome;
    }
}

/// <summary>
/// LRS tối giản cho gói xAPI chạy trong hệ thống: lưu statement, đánh dấu hoàn thành bài khi nhận verb completed/passed.
/// Chưa phải LRS đầy đủ chuẩn (state/activity profile API) — xem docs/ROADMAP.md.
/// </summary>
public sealed class XapiService(DbContext db, IClock clock, ProgressService progress)
{
    private static readonly HashSet<string> CompletionVerbs =
    [
        "http://adlnet.gov/expapi/verbs/completed", "http://adlnet.gov/expapi/verbs/passed", "https://w3id.org/xapi/adl/verbs/satisfied",
    ];

    public async Task<List<Guid>> StoreAsync(Guid? userId, JsonElement body, Guid? statementIdFromQuery, CancellationToken ct = default)
    {
        var statements = body.ValueKind == JsonValueKind.Array ? body.EnumerateArray().ToList() : [body];
        if (statements.Count is 0 or > 100) throw new ValidationException("Cần 1–100 statement mỗi lần gửi.");
        var ids = new List<Guid>();
        var completions = new HashSet<(Guid User, Guid Lesson)>();
        foreach (var s in statements)
        {
            var verb = s.TryGetProperty("verb", out var v) && v.TryGetProperty("id", out var vid) ? vid.GetString() : null;
            var obj = s.TryGetProperty("object", out var o) && o.TryGetProperty("id", out var oid) ? oid.GetString() : null;
            if (string.IsNullOrEmpty(verb) || string.IsNullOrEmpty(obj) || !s.TryGetProperty("actor", out _))
                throw new ValidationException("Statement thiếu actor, verb.id hoặc object.id.");
            var id = statementIdFromQuery ?? (s.TryGetProperty("id", out var sid) && Guid.TryParse(sid.GetString(), out var g) ? g : Guid.NewGuid());
            if (ids.Contains(id)) continue;   // trùng id ngay trong cùng lô
            var existing = await db.Set<XapiStatement>().FirstOrDefaultAsync(x => x.StatementId == id, ct);
            if (existing is not null)
            {
                // Gửi lại đúng statement: bỏ qua (idempotent). Cùng id nhưng khác nội dung: 409 theo chuẩn xAPI
                if (!XapiRules.SameContent(existing.Raw, s)) throw new ConflictException("Statement cùng id đã tồn tại với nội dung khác.");
                ids.Add(id); continue;
            }
            if (XapiRules.TryGetVoidTarget(s, out var targetId))
            {
                if (userId is null) throw new ValidationException("Không xác định được người học để vô hiệu statement.");
                var target = await db.Set<XapiStatement>().FirstOrDefaultAsync(x => x.StatementId == targetId && x.UserId == userId, ct)
                             ?? throw new ValidationException("Không tìm thấy statement cần vô hiệu (chỉ vô hiệu được statement của chính mình).");
                if (target.Verb == XapiRules.VoidedVerb) throw new ValidationException("Không thể vô hiệu một statement vô hiệu.");
                target.Voided = true;
            }
            Guid? registration = s.TryGetProperty("context", out var c) && c.TryGetProperty("registration", out var r) && Guid.TryParse(r.GetString(), out var rg) ? rg : null;
            var timestamp = s.TryGetProperty("timestamp", out var ts) && DateTime.TryParse(ts.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t)
                ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : clock.UtcNow;
            var (actorKey, relActivities, relAgents) = XapiIndex.Related(s);
            db.Add(new XapiStatement
            {
                StatementId = id, UserId = userId, Verb = verb, ActivityId = obj, Registration = registration, Raw = s.GetRawText(), Timestamp = timestamp,
                ActorKey = actorKey, RelatedActivities = XapiIndex.Pack(relActivities), RelatedAgents = XapiIndex.Pack(relAgents),
            });
            ids.Add(id);
            // registration = Id bài học (do trình phát truyền khi khởi chạy gói xAPI/cmi5)
            if (userId is { } u && registration is { } lessonId && CompletionVerbs.Contains(verb)) completions.Add((u, lessonId));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (u, lessonId) in completions) await EvaluateCompletionAsync(u, lessonId, ct);
        return ids;
    }

    /// <summary>
    /// Gói xAPI: completed/passed/satisfied → hoàn thành bài. Gói cmi5: theo moveOn của AU (VD CompletedAndPassed cần cả hai) — khi thoả,
    /// LMS ghi statement "satisfied" (chuẩn cmi5) rồi hoàn thành bài.
    /// </summary>
    private async Task EvaluateCompletionAsync(Guid userId, Guid lessonId, CancellationToken ct)
    {
        var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId && l.Type == LessonType.Package, ct);
        if (lesson?.PackageId is not { } pid) return;
        var pkg = await db.Set<ContentPackage>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct);
        if (pkg?.Standard != PackageStandard.Cmi5) { await CompleteLessonAsync(userId, lessonId, ct); return; }
        var verbs = await db.Set<XapiStatement>().Where(x => x.UserId == userId && x.Registration == lessonId && !x.Voided).Select(x => x.Verb).Distinct().ToListAsync(ct);
        if (verbs.Contains(Cmi5Rules.Satisfied) && !verbs.Contains(Cmi5Rules.Completed) && !verbs.Contains(Cmi5Rules.Passed)) return;   // satisfied do chính LMS ghi
        if (!Cmi5Rules.IsSatisfied(pkg.MoveOn, verbs.Contains(Cmi5Rules.Completed), verbs.Contains(Cmi5Rules.Passed))) return;
        await MarkSatisfiedAsync(userId, lessonId, pkg, ct);
    }

    /// <summary>Ghi "satisfied" (nếu chưa có) và hoàn thành bài học. Gọi cả khi khởi chạy AU moveOn = NotApplicable.</summary>
    public async Task MarkSatisfiedAsync(Guid userId, Guid lessonId, ContentPackage pkg, CancellationToken ct = default)
    {
        if (!await db.Set<XapiStatement>().AnyAsync(x => x.UserId == userId && x.Registration == lessonId && x.Verb == Cmi5Rules.Satisfied, ct))
        {
            var actor = await db.Set<XapiStatement>().AsNoTracking().Where(x => x.UserId == userId && x.Registration == lessonId).OrderBy(x => x.Timestamp)
                .Select(x => x.Raw).FirstOrDefaultAsync(ct);
            var actorJson = actor is null ? null : JsonDocument.Parse(actor).RootElement.GetProperty("actor").GetRawText();
            if (actorJson is not null)
            {
                var raw = new System.Text.Json.Nodes.JsonObject
                {
                    ["actor"] = System.Text.Json.Nodes.JsonNode.Parse(actorJson),
                    ["verb"] = new System.Text.Json.Nodes.JsonObject { ["id"] = Cmi5Rules.Satisfied, ["display"] = new System.Text.Json.Nodes.JsonObject { ["en-US"] = "satisfied" } },
                    ["object"] = new System.Text.Json.Nodes.JsonObject { ["objectType"] = "Activity", ["id"] = pkg.ActivityId },
                    ["context"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["registration"] = lessonId.ToString(),
                        ["contextActivities"] = new System.Text.Json.Nodes.JsonObject
                        {
                            ["category"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["id"] = Cmi5Rules.MoveOnCategory }),
                        },
                    },
                    ["timestamp"] = clock.UtcNow.ToString("O"),
                }.ToJsonString();
                using var d = JsonDocument.Parse(raw);
                var (ak, acts, ags) = XapiIndex.Related(d.RootElement);
                db.Add(new XapiStatement
                {
                    StatementId = Guid.NewGuid(), UserId = userId, Verb = Cmi5Rules.Satisfied, ActivityId = pkg.ActivityId ?? "", Registration = lessonId,
                    Raw = d.RootElement.GetRawText(), Timestamp = clock.UtcNow, ActorKey = ak, RelatedActivities = XapiIndex.Pack(acts), RelatedAgents = XapiIndex.Pack(ags),
                });
                await db.SaveChangesAsync(ct);
            }
        }
        await CompleteLessonAsync(userId, lessonId, ct);
    }

    /// <summary>Hoàn thành bài; người xem thử (quản trị chưa ghi danh) thì bỏ qua thay vì làm hỏng việc lưu statement.</summary>
    private async Task CompleteLessonAsync(Guid userId, Guid lessonId, CancellationToken ct)
    {
        try { await progress.CompleteByIdAsync(userId, lessonId, ct); }
        catch (Lms.SharedKernel.Errors.AppException) { }
    }

    /// <summary>Lấy một statement theo id. voided = true để lấy statement đã bị vô hiệu (voidedStatementId); false để lấy statement còn hiệu lực.</summary>
    public Task<XapiStatement?> GetAsync(Guid statementId, bool voided = false, CancellationToken ct = default) =>
        db.Set<XapiStatement>().AsNoTracking().FirstOrDefaultAsync(x => x.StatementId == statementId && x.Voided == voided, ct);

    /// <summary>Truy vấn statement của một người học (không gồm statement đã vô hiệu), có lọc, sắp xếp và phân trang bằng con trỏ. Trả thêm con trỏ trang kế (null nếu hết).</summary>
    public async Task<(List<XapiStatement> Items, string? NextCursor)> QueryAsync(Guid? userId, StatementFilter f, CancellationToken ct = default)
    {
        var limit = Math.Clamp(f.Limit <= 0 ? 50 : f.Limit, 1, XapiRules.MaxLimit);
        var q = db.Set<XapiStatement>().AsNoTracking().Where(x => !x.Voided && (userId == null || x.UserId == userId));
        if (f.Activity is { Length: > 0 } a)
        {
            var needle = XapiIndex.Needle(a);
            q = f.RelatedActivities ? q.Where(x => x.RelatedActivities.Contains(needle)) : q.Where(x => x.ActivityId == a);
        }
        if (f.AgentKey is { Length: > 0 } ag)
        {
            var needle = XapiIndex.Needle(ag);
            q = f.RelatedAgents ? q.Where(x => x.RelatedAgents.Contains(needle)) : q.Where(x => x.ActorKey == ag);
        }
        if (f.Verb is { Length: > 0 } v) q = q.Where(x => x.Verb == v);
        if (f.Registration is { } r) q = q.Where(x => x.Registration == r);
        if (f.Since is { } since) q = q.Where(x => x.Timestamp > since);
        if (f.Until is { } until) q = q.Where(x => x.Timestamp <= until);
        if (XapiRules.TryParseCursor(f.Cursor, out var cts, out var cid))
            q = f.Ascending ? q.Where(x => x.Timestamp > cts || (x.Timestamp == cts && x.Id.CompareTo(cid) > 0)) : q.Where(x => x.Timestamp < cts || (x.Timestamp == cts && x.Id.CompareTo(cid) < 0));
        var ordered = f.Ascending ? q.OrderBy(x => x.Timestamp).ThenBy(x => x.Id) : q.OrderByDescending(x => x.Timestamp).ThenByDescending(x => x.Id);
        var items = await ordered.Take(limit + 1).ToListAsync(ct);
        if (items.Count <= limit) return (items, null);
        items.RemoveAt(limit);
        return (items, XapiRules.MakeCursor(items[^1].Timestamp, items[^1].Id));
    }
}
