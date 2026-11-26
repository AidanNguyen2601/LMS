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

    public async Task<ContentPackage> ImportAsync(Stream zipStream, string fileName, string? title, CancellationToken ct = default)
    {
        if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new ValidationException("Gói nội dung phải là file .zip.");
        var package = new ContentPackage { OriginalFileName = Path.GetFileName(fileName) };
        package.StorageFolder = $"{tenant.TenantId}/packages/{package.Id:N}";
        var target = storage.GetPhysicalPath(package.StorageFolder);
        // ZipArchive cần stream seek được: chép ra file tạm
        var temp = Path.GetTempFileName();
        try
        {
            await using (var fs = File.Create(temp)) await zipStream.CopyToAsync(fs, ct);
            using var zip = ZipFile.OpenRead(temp);
            var (manifest, _) = PackageManifestParser.ReadFromZip(zip);
            Directory.CreateDirectory(target);
            package.SizeBytes = SafeZip.ExtractTo(zip, target);
            var launchFile = Path.Combine(target, manifest.LaunchPath.Split('?')[0]);
            if (!File.Exists(launchFile)) throw new ValidationException($"Không thấy file khởi chạy {manifest.LaunchPath} trong gói.");
            package.Standard = manifest.Standard;
            package.LaunchPath = manifest.LaunchPath;
            package.ActivityId = manifest.ActivityId;
            package.Title = string.IsNullOrWhiteSpace(title) ? manifest.Title ?? Path.GetFileNameWithoutExtension(fileName) : title.Trim();
        }
        catch (InvalidDataException)
        {
            await storage.DeleteFolderAsync(package.StorageFolder, ct);
            throw new ValidationException("File zip bị lỗi hoặc không đọc được.");
        }
        catch
        {
            await storage.DeleteFolderAsync(package.StorageFolder, ct);
            throw;
        }
        finally { File.Delete(temp); }
        db.Add(package);
        await db.SaveChangesAsync(ct);
        return package;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Lesson>().AnyAsync(l => l.PackageId == id, ct)) throw new ValidationException("Gói đang được dùng trong bài giảng.");
        var p = await db.Set<ContentPackage>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("gói nội dung");
        db.Remove(p);
        await db.SaveChangesAsync(ct);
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
            if (await db.Set<XapiStatement>().AnyAsync(x => x.StatementId == id, ct)) { ids.Add(id); continue; }
            Guid? registration = s.TryGetProperty("context", out var c) && c.TryGetProperty("registration", out var r) && Guid.TryParse(r.GetString(), out var rg) ? rg : null;
            var timestamp = s.TryGetProperty("timestamp", out var ts) && DateTime.TryParse(ts.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var t)
                ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : clock.UtcNow;
            db.Add(new XapiStatement { StatementId = id, UserId = userId, Verb = verb, ActivityId = obj, Registration = registration, Raw = s.GetRawText(), Timestamp = timestamp });
            ids.Add(id);
            // registration = Id bài học (do trình phát truyền khi khởi chạy gói xAPI)
            if (userId is { } u && registration is { } lessonId && CompletionVerbs.Contains(verb)) completions.Add((u, lessonId));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (u, lessonId) in completions)
            if (await db.Set<Lesson>().AnyAsync(l => l.Id == lessonId && l.Type == LessonType.Package, ct))
                await progress.CompleteByIdAsync(u, lessonId, ct);
        return ids;
    }

    public Task<XapiStatement?> GetAsync(Guid statementId, CancellationToken ct = default) =>
        db.Set<XapiStatement>().AsNoTracking().FirstOrDefaultAsync(x => x.StatementId == statementId, ct);

    public Task<List<XapiStatement>> RecentAsync(Guid? userId, string? activityId, int limit, CancellationToken ct = default) =>
        db.Set<XapiStatement>().AsNoTracking().Where(x => (userId == null || x.UserId == userId) && (activityId == null || x.ActivityId == activityId))
            .OrderByDescending(x => x.Timestamp).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
}
