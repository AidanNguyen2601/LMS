using System.Text.RegularExpressions;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

public sealed record SharedCopyResult(Course Course, int ExamLessonsToFix);

/// <summary>Quy tắc sao chép khoá mẫu dùng chung giữa doanh nghiệp. Thuần C# — xem tests.</summary>
public static partial class SharedTemplateRules
{
    [GeneratedRegex(@"/files/editor/([0-9a-fA-F-]{36})/([A-Za-z0-9_.-]+)")]
    private static partial Regex EditorImage();

    /// <summary>Đổi đường dẫn ảnh trình soạn thảo của doanh nghiệp nguồn sang doanh nghiệp đích; trả về tên file cần sao chép.</summary>
    public static (string? Body, List<string> Files) RewriteEditorImages(string? body, Guid fromTenant, Guid toTenant)
    {
        var files = new List<string>();
        if (string.IsNullOrEmpty(body)) return (body, files);
        var result = EditorImage().Replace(body, m =>
        {
            if (!Guid.TryParse(m.Groups[1].Value, out var t) || t != fromTenant || !EditorImageService.IsValidName(m.Groups[2].Value)) return m.Value;
            files.Add(m.Groups[2].Value);
            return $"/files/editor/{toTenant}/{m.Groups[2].Value}";
        });
        return (result, files.Distinct().ToList());
    }
}

/// <summary>
/// Thư viện khoá mẫu dùng chung: quản trị nền tảng soạn khoá trong doanh nghiệp nền tảng, đặt làm khoá mẫu và chia sẻ; mọi doanh nghiệp tạo khoá
/// của mình từ đó. Bản tạo ra là bản sao độc lập trong doanh nghiệp đích (file bài giảng, gói SCORM/xAPI/cmi5, ảnh nội dung được sao chép;
/// video/tài liệu Office chuyển đổi lại). Đề thi thuộc module Đánh giá: phát sự kiện SharedCourseCopied để module đó sao chép đề + ngân hàng câu hỏi và gắn vào bài thi.
/// Truy vấn liên doanh nghiệp có chủ đích, luôn lọc theo TenantId của doanh nghiệp nền tảng.
/// </summary>
public sealed class SharedTemplateService(DbContext db, IFileStorage storage, ITenantContext tenant, ICurrentUser user, IVideoTranscoder transcoder, IDocumentConverter documents,
    Lms.SharedKernel.Events.IEventBus events)
{
    private Task<Guid?> PlatformTenantIdAsync(CancellationToken ct) =>
        db.Set<Tenant>().AsNoTracking().Where(t => t.IsPlatform).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);

    public async Task<bool> IsPlatformTenantAsync(CancellationToken ct = default) =>
        tenant.TenantId is { } tid && await PlatformTenantIdAsync(ct) == tid;

    /// <summary>Bật/tắt chia sẻ (chỉ quản trị ở doanh nghiệp nền tảng; khoá phải là khoá mẫu).</summary>
    public async Task SetSharedAsync(Guid courseId, bool shared, CancellationToken ct = default)
    {
        if (!await IsPlatformTenantAsync(ct)) throw new ForbiddenException("Chỉ quản trị nền tảng chia sẻ được khoá mẫu cho các doanh nghiệp.");
        var c = await db.Set<Course>().FirstOrDefaultAsync(x => x.Id == courseId, ct) ?? throw new NotFoundException("khoá học");
        if (shared && !c.IsTemplate) throw new ValidationException("Hãy đặt khoá làm khoá mẫu trước khi chia sẻ.");
        c.IsSharedTemplate = shared;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Khoá mẫu dùng chung (doanh nghiệp nền tảng không thấy mục này — khoá mẫu của họ đã ở danh sách riêng).</summary>
    public async Task<List<TemplateItem>> ListAsync(CancellationToken ct = default)
    {
        var pid = await PlatformTenantIdAsync(ct);
        if (pid is null || tenant.TenantId == pid) return [];
        return await db.Set<Course>().IgnoreQueryFilters().AsNoTracking().Where(c => c.TenantId == pid && c.IsTemplate && c.IsSharedTemplate)
            .OrderBy(c => c.Title)
            .Select(c => new TemplateItem(c.Id, c.Code, c.Title, c.Summary, c.Category != null ? c.Category.Name : null,
                db.Set<CourseSection>().IgnoreQueryFilters().Count(s => s.CourseId == c.Id), db.Set<Lesson>().IgnoreQueryFilters().Count(l => l.CourseId == c.Id), c.EstimatedMinutes))
            .ToListAsync(ct);
    }

    public async Task<SharedCopyResult> CreateFromSharedAsync(Guid templateId, string code, string title, CancellationToken ct = default)
    {
        new Guard().NotEmpty(code, "Code", "Mã khoá học").MaxLength(code, 50, "Code", "Mã khoá học").NotEmpty(title, "Title", "Tên khoá học").MaxLength(title, 300, "Title", "Tên khoá học").ThrowIfInvalid();
        var target = tenant.TenantId ?? throw new ForbiddenException();
        var pid = await PlatformTenantIdAsync(ct) ?? throw new NotFoundException("khoá mẫu");
        var src = await db.Set<Course>().IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == templateId && c.TenantId == pid && c.IsTemplate && c.IsSharedTemplate, ct) ?? throw new NotFoundException("khoá mẫu");
        var sections = await db.Set<CourseSection>().IgnoreQueryFilters().AsNoTracking().Where(s => s.CourseId == src.Id && s.TenantId == pid).OrderBy(s => s.SortOrder).ToListAsync(ct);
        var lessons = await db.Set<Lesson>().IgnoreQueryFilters().AsNoTracking().Where(l => l.CourseId == src.Id && l.TenantId == pid).ToListAsync(ct);
        code = code.Trim().ToUpperInvariant();
        if (await db.Set<Course>().AnyAsync(c => c.Code == code, ct)) throw new ValidationException("Mã khoá học đã tồn tại.");

        var copy = new Course
        {
            Code = code, Title = title.Trim(), Slug = TextUtil.Slugify(title), Summary = src.Summary, Level = src.Level, EstimatedMinutes = src.EstimatedMinutes,
            Visibility = src.Visibility, SelfEnrollAllowed = src.SelfEnrollAllowed, SequentialLessons = src.SequentialLessons, CertificateEnabled = src.CertificateEnabled,
            CertificateValidityMonths = src.CertificateValidityMonths, Tags = src.Tags, OwnerId = user.UserId,   // danh mục là của từng doanh nghiệp: để trống
        };
        var images = new HashSet<string>();
        string? Rewrite(string? body) { var (b, f) = SharedTemplateRules.RewriteEditorImages(body, pid, target); images.UnionWith(f); return b; }
        copy.Description = Rewrite(src.Description);

        // Gói nội dung: sao chép thư mục đã giải nén sang doanh nghiệp đích
        var packageMap = new Dictionary<Guid, Guid>();
        var copiedFolders = new List<string>();
        var folderMap = new Dictionary<string, string>();
        foreach (var pkg in await db.Set<ContentPackage>().IgnoreQueryFilters().AsNoTracking()
                     .Where(p => p.TenantId == pid && lessons.Select(l => l.PackageId).Contains(p.Id)).ToListAsync(ct))
        {
            var np = new ContentPackage
            {
                Title = pkg.Title, Standard = pkg.Standard, LaunchPath = pkg.LaunchPath, ActivityId = pkg.ActivityId, MoveOn = pkg.MoveOn, MasteryScore = pkg.MasteryScore,
                SizeBytes = pkg.SizeBytes, OriginalFileName = pkg.OriginalFileName, UnitTitle = pkg.UnitTitle, SortOrder = pkg.SortOrder,
            };
            // Gói cmi5 nhiều AU dùng chung thư mục: chỉ chép thư mục một lần cho mọi AU của gói
            if (folderMap.TryGetValue(pkg.StorageFolder, out var copied)) np.StorageFolder = copied;
            else
            {
                np.StorageFolder = folderMap[pkg.StorageFolder] = $"{target}/packages/{np.Id:N}";
                CopyDirectory(storage.GetPhysicalPath(pkg.StorageFolder), storage.GetPhysicalPath(np.StorageFolder));
                copiedFolders.Add(np.StorageFolder);
            }
            db.Add(np);
            packageMap[pkg.Id] = np.Id;
        }

        var examLessons = new List<Lms.SharedKernel.Events.CopiedExamLesson>();
        var savedFiles = new List<string>();
        try
        {
            foreach (var s in sections)
            {
                var ns = new CourseSection { CourseId = copy.Id, Title = s.Title, SortOrder = s.SortOrder };
                copy.Sections.Add(ns);
                foreach (var l in lessons.Where(x => x.SectionId == s.Id).OrderBy(x => x.SortOrder))
                {
                    var nl = new Lesson
                    {
                        CourseId = copy.Id, SectionId = ns.Id, Title = l.Title, Type = l.Type, SortOrder = l.SortOrder, DurationMinutes = l.DurationMinutes,
                        IsRequired = l.IsRequired, IsPreview = l.IsPreview, Body = Rewrite(l.Body), MediaUrl = l.MediaUrl, ExternalUrl = l.ExternalUrl,
                        MinWatchPercent = l.MinWatchPercent, PackageId = l.PackageId is { } p && packageMap.TryGetValue(p, out var np) ? np : null,
                    };
                    if (l.Type == LessonType.Exam && l.ExamId is { } srcExam) examLessons.Add(new(nl.Id, srcExam));   // module Đánh giá sao chép đề thi (sự kiện)
                    if (l.FileKey is { } key && await storage.OpenReadAsync(key, ct) is { } stream)
                    {
                        await using (stream) nl.FileKey = await storage.SaveAsync(stream, $"{target}/lessons/{copy.Id}", l.FileName ?? Path.GetFileName(key), ct);
                        savedFiles.Add(nl.FileKey);
                        nl.FileName = l.FileName;
                        var ext = Path.GetExtension(l.FileName ?? key).ToLowerInvariant();
                        nl.HlsStatus = nl.Type == LessonType.Video && CourseAdminService.HlsVideoExtensions.Contains(ext) && transcoder.IsAvailable ? HlsStatus.Pending : HlsStatus.None;
                        nl.PreviewStatus = nl.Type == LessonType.Document && CourseAdminService.OfficeExtensions.Contains(ext) && documents.IsAvailable
                                           && new FileInfo(storage.GetPhysicalPath(nl.FileKey)).Length <= CourseAdminService.MaxPreviewSourceBytes ? PreviewStatus.Pending : PreviewStatus.None;
                    }
                    copy.Lessons.Add(nl);
                }
            }
            foreach (var name in images)
            {
                var from = storage.GetPhysicalPath($"{EditorImageService.Folder(pid)}/{name}");
                var to = storage.GetPhysicalPath($"{EditorImageService.Folder(target)}/{name}");
                if (File.Exists(from) && !File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to); }
            }
            db.Add(copy);
            var copied = new Lms.SharedKernel.Events.SharedCourseCopied(target, pid, copy.Id, examLessons);
            if (examLessons.Count > 0) events.Stage(copied);   // outbox: lưu cùng giao dịch với khoá học
            await db.SaveChangesAsync(ct);
            if (examLessons.Count > 0) await events.PublishAsync(copied, ct);
        }
        catch
        {
            // Lỗi giữa chừng: dọn file đã sao chép (ảnh nội dung có thể dùng chung nên giữ lại)
            foreach (var f in savedFiles) await storage.DeleteAsync(f, CancellationToken.None);
            foreach (var d in copiedFolders) await storage.DeleteFolderAsync(d, CancellationToken.None);
            throw;
        }
        // Bài thi còn thiếu đề: khoá mẫu chưa gắn đề, hoặc sao chép đề lỗi (sự kiện được chạy lại tự động)
        var missing = await db.Set<Lesson>().CountAsync(l => l.CourseId == copy.Id && l.Type == LessonType.Exam && l.ExamId == null, ct);
        return new SharedCopyResult(copy, missing);
    }

    private static void CopyDirectory(string from, string to)
    {
        if (!Directory.Exists(from)) throw new ValidationException("Gói nội dung của khoá mẫu không còn trên máy chủ.");
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }
}
