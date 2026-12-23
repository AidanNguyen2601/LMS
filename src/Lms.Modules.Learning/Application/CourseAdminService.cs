using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Soạn khoá học: thông tin, chương, bài giảng, xuất bản; danh mục khoá học.</summary>
public sealed class CourseAdminService(DbContext db, IFileStorage storage, IClock clock, ICurrentUser user, IHtmlSanitizer sanitizer, IVideoTranscoder transcoder, IDocumentConverter documents)
{
    public const long MaxUploadBytes = 2L * 1024 * 1024 * 1024; // 2 GB / file
    /// <summary>Định dạng video được chuyển sang HLS (khi máy chủ có ffmpeg).</summary>
    public static readonly HashSet<string> HlsVideoExtensions = [".mp4", ".webm", ".mov", ".mkv"];
    /// <summary>Tài liệu Office được tạo bản PDF để xem trực tiếp (khi máy chủ có LibreOffice).</summary>
    public static readonly HashSet<string> OfficeExtensions = [".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx"];
    /// <summary>Quá cỡ này thì không chuyển PDF (LibreOffice chậm/ngốn RAM); học viên vẫn tải file gốc.</summary>
    public const long MaxPreviewSourceBytes = 100L * 1024 * 1024;
    public static readonly HashSet<string> AllowedExtensions =
        [".mp4", ".webm", ".mp3", ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".zip", ".txt"];

    // ---------- Danh mục ----------
    public Task<List<Category>> GetCategoriesAsync(CancellationToken ct = default) =>
        db.Set<Category>().AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);

    public async Task SaveCategoryAsync(Guid? id, string name, string? description, Guid? parentId, int sortOrder, CancellationToken ct = default)
    {
        new Guard().NotEmpty(name, "Name", "Tên danh mục").MaxLength(name, 200, "Name", "Tên danh mục").ThrowIfInvalid();
        if (parentId == id && id is not null) throw new ValidationException("Danh mục cha không hợp lệ.");
        var slug = TextUtil.Slugify(name);
        if (await db.Set<Category>().AnyAsync(c => c.Slug == slug && c.Id != id, ct)) throw new ValidationException("Danh mục cùng tên đã tồn tại.");
        var cat = id is { } e ? await db.Set<Category>().FirstOrDefaultAsync(c => c.Id == e, ct) ?? throw new NotFoundException("danh mục") : new Category();
        cat.Name = name.Trim(); cat.Slug = slug; cat.Description = description; cat.ParentId = parentId; cat.SortOrder = sortOrder;
        if (id is null) db.Add(cat);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Course>().AnyAsync(c => c.CategoryId == id, ct)) throw new ValidationException("Danh mục đang có khoá học.");
        if (await db.Set<Category>().AnyAsync(c => c.ParentId == id, ct)) throw new ValidationException("Danh mục còn danh mục con.");
        db.Remove(await db.Set<Category>().FirstAsync(c => c.Id == id, ct));
        await db.SaveChangesAsync(ct);
    }

    // ---------- Khoá học ----------
    public async Task<PagedResult<CourseListItem>> ListAsync(string? q, CourseStatus? status, Guid? categoryId, int page, CancellationToken ct = default)
    {
        var query = db.Set<Course>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(c => EF.Functions.ILike(c.Title, $"%{q.Trim()}%") || EF.Functions.ILike(c.Code, $"%{q.Trim()}%"));
        if (status is { } s) query = query.Where(c => c.Status == s);
        else query = query.Where(c => c.Status != CourseStatus.Archived);
        if (categoryId is { } cat) query = query.Where(c => c.CategoryId == cat);
        var enrollments = db.Set<Enrollment>();
        return await query.OrderByDescending(c => c.UpdatedAt ?? c.CreatedAt)
            .Select(c => new CourseListItem(c.Id, c.Code, c.Title, c.Category != null ? c.Category.Name : null, c.Status, c.Lessons.Count,
                enrollments.Count(e => e.CourseId == c.Id), enrollments.Count(e => e.CourseId == c.Id && e.Status == EnrollmentStatus.Completed),
                c.UpdatedAt ?? c.CreatedAt))
            .ToPagedAsync(page, 20, ct);
    }

    public async Task<Course> GetAsync(Guid id, CancellationToken ct = default)
    {
        var course = await db.Set<Course>().Include(c => c.Sections).Include(c => c.Lessons).FirstOrDefaultAsync(c => c.Id == id, ct)
                     ?? throw new NotFoundException("khoá học");
        course.Sections = course.Sections.OrderBy(s => s.SortOrder).ToList();
        course.Lessons = course.Lessons.OrderBy(l => l.SortOrder).ToList();
        return course;
    }

    public Task<List<LookupItem>> LookupAsync(bool publishedOnly, CancellationToken ct = default) =>
        db.Set<Course>().Where(c => publishedOnly ? c.Status == CourseStatus.Published : c.Status != CourseStatus.Archived)
            .OrderBy(c => c.Title).Select(c => new LookupItem(c.Id, c.Code + " – " + c.Title)).ToListAsync(ct);

    public async Task<uint> VersionOfAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<Course>().AsNoTracking().Where(c => c.Id == id).Select(c => EF.Property<uint>(c, "Version")).FirstOrDefaultAsync(ct);

    public async Task<Course> SaveAsync(Guid? id, CourseInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Code, nameof(input.Code), "Mã khoá học").MaxLength(input.Code, 50, nameof(input.Code), "Mã khoá học")
            .NotEmpty(input.Title, nameof(input.Title), "Tên khoá học").MaxLength(input.Title, 300, nameof(input.Title), "Tên khoá học")
            .Require(input.CertificateValidityMonths is null or > 0, nameof(input.CertificateValidityMonths), "Thời hạn chứng chỉ phải > 0 tháng.")
            .ThrowIfInvalid();
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Set<Course>().AnyAsync(c => c.Code == code && c.Id != id, ct)) throw new ValidationException($"Mã khoá học {code} đã tồn tại.");
        Course course;
        if (id is { } e)
        {
            course = await db.Set<Course>().FirstOrDefaultAsync(c => c.Id == e, ct) ?? throw new NotFoundException("khoá học");
            if (input.Version is { } v && v != db.Entry(course).Property<uint>("Version").CurrentValue)
                throw new ConflictException("Khoá học vừa được người khác cập nhật. Vui lòng tải lại trang rồi sửa.");
        }
        else
        {
            course = new Course { OwnerId = user.UserId };
            course.Sections.Add(new CourseSection { CourseId = course.Id, Title = "Chương 1", SortOrder = 1 });
            db.Add(course);
        }
        course.Code = code; course.Title = input.Title.Trim(); course.Slug = TextUtil.Slugify(input.Title);
        course.Summary = input.Summary; course.Description = RichText.Clean(input.Description, sanitizer); course.CategoryId = input.CategoryId;
        course.Level = input.Level; course.EstimatedMinutes = Math.Max(0, input.EstimatedMinutes); course.Visibility = input.Visibility;
        course.SelfEnrollAllowed = input.SelfEnrollAllowed; course.SequentialLessons = input.SequentialLessons;
        course.CertificateEnabled = input.CertificateEnabled; course.CertificateValidityMonths = input.CertificateValidityMonths; course.Tags = input.Tags;
        await db.SaveChangesAsync(ct);
        return course;
    }

    public async Task SetThumbnailAsync(Guid courseId, Stream content, string fileName, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp")) throw new ValidationException("Ảnh bìa phải là PNG, JPG hoặc WEBP.");
        var course = await db.Set<Course>().FirstOrDefaultAsync(c => c.Id == courseId, ct) ?? throw new NotFoundException("khoá học");
        var old = course.ThumbnailKey;
        course.ThumbnailKey = await storage.SaveAsync(content, $"{course.TenantId}/thumbnails", fileName, ct);
        await db.SaveChangesAsync(ct);
        if (old is not null) await storage.DeleteAsync(old, ct);
    }

    /// <summary>Xuất bản: kiểm tra khoá có bài, bài thi có đề, bài gói có gói nội dung.</summary>
    public async Task PublishAsync(Guid id, CancellationToken ct = default)
    {
        var course = await GetAsync(id, ct);
        var problems = new List<string>();
        if (course.Lessons.Count == 0) problems.Add("Khoá học chưa có bài giảng nào.");
        foreach (var l in course.Lessons)
        {
            if (l.Type == LessonType.Exam && l.ExamId is null) problems.Add($"Bài \"{l.Title}\" chưa chọn đề thi.");
            if (l.Type == LessonType.Package && l.PackageId is null) problems.Add($"Bài \"{l.Title}\" chưa chọn gói SCORM/xAPI.");
            if (l.Type == LessonType.Video && l.FileKey is null && string.IsNullOrWhiteSpace(l.MediaUrl)) problems.Add($"Bài \"{l.Title}\" chưa có video.");
            if (l.Type == LessonType.Document && l.FileKey is null) problems.Add($"Bài \"{l.Title}\" chưa tải tài liệu.");
            if (l.Type == LessonType.ExternalLink && string.IsNullOrWhiteSpace(l.ExternalUrl)) problems.Add($"Bài \"{l.Title}\" chưa có liên kết.");
        }
        if (problems.Count > 0) throw new ValidationException(string.Join(" ", problems));
        course.Status = CourseStatus.Published;
        course.PublishedAt ??= clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task SetStatusAsync(Guid id, CourseStatus status, CancellationToken ct = default)
    {
        if (status == CourseStatus.Published) { await PublishAsync(id, ct); return; }
        var course = await db.Set<Course>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("khoá học");
        course.Status = status;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Enrollment>().AnyAsync(e => e.CourseId == id, ct))
            throw new ValidationException("Khoá học đã có học viên ghi danh — hãy chuyển sang Lưu trữ thay vì xoá.");
        if (await db.Set<LearningPathItem>().AnyAsync(i => i.CourseId == id, ct)) throw new ValidationException("Khoá học đang nằm trong lộ trình.");
        var course = await GetAsync(id, ct);
        var files = course.Lessons.Where(l => l.FileKey != null).Select(l => l.FileKey!).Distinct().ToList();
        db.Remove(course);
        await db.SaveChangesAsync(ct);
        // Bản sao khoá học dùng chung file với khoá gốc: chỉ xoá file không còn bài giảng nào khác dùng
        var stillUsed = await db.Set<Lesson>().Where(l => l.FileKey != null && files.Contains(l.FileKey)).Select(l => l.FileKey!).Distinct().ToListAsync(ct);
        foreach (var f in files.Except(stillUsed)) await storage.DeleteAsync(f, ct);
    }

    /// <summary>Nhân bản khoá học (giữ cấu trúc chương/bài, trạng thái Nháp).</summary>
    public async Task<Course> DuplicateAsync(Guid id, CancellationToken ct = default) => await DuplicateAsync(id, null, null, ct);

    /// <summary>Nhân bản với mã/tên tuỳ chọn (dùng khi tạo khoá từ khoá mẫu). Bản sao luôn là khoá thường (không phải khoá mẫu).</summary>
    public async Task<Course> DuplicateAsync(Guid id, string? code, string? title, CancellationToken ct = default)
    {
        var src = await GetAsync(id, ct);
        if (code is not null || title is not null)
            new Guard().NotEmpty(code, "Code", "Mã khoá học").MaxLength(code, 50, "Code", "Mã khoá học").NotEmpty(title, "Title", "Tên khoá học").MaxLength(title, 300, "Title", "Tên khoá học").ThrowIfInvalid();
        var copy = new Course
        {
            Code = code is not null ? code.Trim().ToUpperInvariant() : (src.Code + "-COPY").Length > 50 ? src.Code[..44] + "-COPY" : src.Code + "-COPY",
            Title = title is not null ? title.Trim() : src.Title + " (bản sao)",
            Slug = title is not null ? TextUtil.Slugify(title) : src.Slug + "-ban-sao", Summary = src.Summary, Description = src.Description, CategoryId = src.CategoryId, Level = src.Level,
            EstimatedMinutes = src.EstimatedMinutes, Visibility = src.Visibility, SelfEnrollAllowed = src.SelfEnrollAllowed,
            SequentialLessons = src.SequentialLessons, CertificateEnabled = src.CertificateEnabled, CertificateValidityMonths = src.CertificateValidityMonths,
            Tags = src.Tags, ThumbnailKey = null, OwnerId = user.UserId,
        };
        if (code is not null && await db.Set<Course>().AnyAsync(c => c.Code == copy.Code, ct)) throw new ValidationException("Mã khoá học đã tồn tại.");
        while (await db.Set<Course>().AnyAsync(c => c.Code == copy.Code, ct)) copy.Code = copy.Code.Length < 48 ? copy.Code + "X" : throw new ValidationException("Không tạo được mã cho bản sao.");
        foreach (var s in src.Sections)
        {
            var ns = new CourseSection { CourseId = copy.Id, Title = s.Title, SortOrder = s.SortOrder };
            copy.Sections.Add(ns);
            foreach (var l in src.Lessons.Where(l => l.SectionId == s.Id))
                copy.Lessons.Add(new Lesson
                {
                    CourseId = copy.Id, SectionId = ns.Id, Title = l.Title, Type = l.Type, SortOrder = l.SortOrder, DurationMinutes = l.DurationMinutes,
                    IsRequired = l.IsRequired, IsPreview = l.IsPreview, Body = l.Body, MediaUrl = l.MediaUrl, FileKey = l.FileKey, FileName = l.FileName,
                    ExternalUrl = l.ExternalUrl, PackageId = l.PackageId, ExamId = l.ExamId, MinWatchPercent = l.MinWatchPercent,
                });
        }
        db.Add(copy);
        await db.SaveChangesAsync(ct);
        return copy;
    }

    // ---------- Thư viện khoá mẫu ----------
    public async Task SetTemplateAsync(Guid id, bool isTemplate, CancellationToken ct = default)
    {
        var c = await db.Set<Course>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("khoá học");
        if (isTemplate && await db.Set<Enrollment>().AnyAsync(e => e.CourseId == id, ct))
            throw new ValidationException("Khoá học đã có học viên ghi danh, không đặt làm khoá mẫu được. Hãy nhân bản khoá rồi đặt bản sao làm khoá mẫu.");
        c.IsTemplate = isTemplate;
        if (!isTemplate) c.IsSharedTemplate = false;   // bỏ khoá mẫu thì thôi chia sẻ
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<TemplateItem>> TemplatesAsync(CancellationToken ct = default) =>
        await db.Set<Course>().AsNoTracking().Where(c => c.IsTemplate)
            .OrderBy(c => c.Title).Select(c => new TemplateItem(c.Id, c.Code, c.Title, c.Summary, c.Category != null ? c.Category.Name : null, c.Sections.Count, c.Lessons.Count, c.EstimatedMinutes)).ToListAsync(ct);

    /// <summary>Tạo khoá học mới (Nháp) từ khoá mẫu: sao chép chương, bài giảng và thiết lập; học viên và kết quả không được sao chép.</summary>
    public async Task<Course> CreateFromTemplateAsync(Guid templateId, string code, string title, CancellationToken ct = default)
    {
        var t = await db.Set<Course>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == templateId && c.IsTemplate, ct) ?? throw new NotFoundException("khoá mẫu");
        return await DuplicateAsync(t.Id, code, title, ct);
    }

    // ---------- Chương ----------
    public async Task SaveSectionAsync(Guid courseId, Guid? sectionId, string title, CancellationToken ct = default)
    {
        new Guard().NotEmpty(title, "Title", "Tên chương").ThrowIfInvalid();
        var course = await GetAsync(courseId, ct);
        if (sectionId is { } sid)
        {
            var s = course.Sections.FirstOrDefault(x => x.Id == sid) ?? throw new NotFoundException("chương");
            s.Title = title.Trim();
        }
        else course.Sections.Add(new CourseSection { CourseId = courseId, Title = title.Trim(), SortOrder = course.Sections.Select(s => s.SortOrder).DefaultIfEmpty(0).Max() + 1 });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteSectionAsync(Guid courseId, Guid sectionId, CancellationToken ct = default)
    {
        var course = await GetAsync(courseId, ct);
        if (course.Lessons.Any(l => l.SectionId == sectionId)) throw new ValidationException("Chương còn bài giảng, hãy xoá hoặc chuyển bài trước.");
        var s = course.Sections.FirstOrDefault(x => x.Id == sectionId) ?? throw new NotFoundException("chương");
        db.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveSectionAsync(Guid courseId, Guid sectionId, int direction, CancellationToken ct = default)
    {
        var course = await GetAsync(courseId, ct);
        Swap(course.Sections, s => s.Id == sectionId, direction, (s, o) => s.SortOrder = o, s => s.SortOrder);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Thêm một chương từ gói nội dung: mỗi AU của gói cmi5 (hoặc gói SCORM/xAPI duy nhất) thành một bài bắt buộc, theo thứ tự trong cmi5.xml.
    /// Tên chương để trống = tên gói.
    /// </summary>
    public async Task<CourseSection> AddPackageSectionAsync(Guid courseId, Guid packageId, string? sectionTitle, CancellationToken ct = default)
    {
        var pkg = await db.Set<ContentPackage>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == packageId, ct) ?? throw new NotFoundException("gói nội dung");
        var units = await db.Set<ContentPackage>().AsNoTracking().Where(p => p.StorageFolder == pkg.StorageFolder)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.CreatedAt).ToListAsync(ct);
        var course = await GetAsync(courseId, ct);
        var title = string.IsNullOrWhiteSpace(sectionTitle) ? PackageGroupTitle(pkg) : sectionTitle.Trim();
        new Guard().MaxLength(title, 300, nameof(sectionTitle), "Tên chương").ThrowIfInvalid();
        var section = new CourseSection { CourseId = courseId, Title = title, SortOrder = course.Sections.Select(s => s.SortOrder).DefaultIfEmpty(0).Max() + 1 };
        course.Sections.Add(section);
        var order = course.Lessons.Select(l => l.SortOrder).DefaultIfEmpty(0).Max();
        foreach (var u in units)
            course.Lessons.Add(new Lesson
            {
                CourseId = courseId, SectionId = section.Id, Title = u.UnitTitle is { Length: > 0 } ut ? ut : u.Title, Type = LessonType.Package,
                PackageId = u.Id, IsRequired = true, SortOrder = ++order,
            });
        await db.SaveChangesAsync(ct);
        return section;
    }

    /// <summary>Tên chung của gói (bỏ phần " — tên AU" ở gói cmi5 nhiều AU).</summary>
    public static string PackageGroupTitle(ContentPackage p) =>
        p.UnitTitle is { Length: > 0 } ut && p.Title.EndsWith(" — " + ut, StringComparison.Ordinal) ? p.Title[..^(ut.Length + 3)] : p.Title;

    // ---------- Bài giảng ----------
    public async Task<Lesson> SaveLessonAsync(Guid courseId, Guid? lessonId, LessonInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, nameof(input.Title), "Tên bài").MaxLength(input.Title, 300, nameof(input.Title), "Tên bài")
            .Require(input.Type != LessonType.ExternalLink || IsHttpUrl(input.ExternalUrl), nameof(input.ExternalUrl), "Liên kết phải bắt đầu bằng http:// hoặc https://")
            .Require(string.IsNullOrWhiteSpace(input.MediaUrl) || IsHttpUrl(input.MediaUrl), nameof(input.MediaUrl), "Link video phải bắt đầu bằng http:// hoặc https://")
            .Require(input.MinWatchPercent is >= 0 and <= 100, nameof(input.MinWatchPercent), "Tỷ lệ xem tối thiểu từ 0 đến 100.")
            .ThrowIfInvalid();
        var course = await GetAsync(courseId, ct);
        if (course.Sections.All(s => s.Id != input.SectionId)) throw new ValidationException("Chương không thuộc khoá học.");
        if (input.PackageId is { } pid && !await db.Set<ContentPackage>().AnyAsync(p => p.Id == pid, ct)) throw new ValidationException("Gói nội dung không tồn tại.");
        Lesson lesson;
        if (lessonId is { } lid) lesson = course.Lessons.FirstOrDefault(l => l.Id == lid) ?? throw new NotFoundException("bài giảng");
        else
        {
            lesson = new Lesson { CourseId = courseId, SortOrder = course.Lessons.Select(l => l.SortOrder).DefaultIfEmpty(0).Max() + 1 };
            course.Lessons.Add(lesson);
        }
        lesson.SectionId = input.SectionId; lesson.Title = input.Title.Trim(); lesson.Type = input.Type; lesson.DurationMinutes = Math.Max(0, input.DurationMinutes);
        lesson.IsRequired = input.IsRequired; lesson.IsPreview = input.IsPreview; lesson.Body = RichText.Clean(input.Body, sanitizer); lesson.MediaUrl = input.MediaUrl?.Trim();
        lesson.ExternalUrl = input.ExternalUrl?.Trim(); lesson.PackageId = input.PackageId; lesson.ExamId = input.ExamId; lesson.SessionId = input.SessionId;
        lesson.MinWatchPercent = input.MinWatchPercent;
        await db.SaveChangesAsync(ct);
        return lesson;
    }

    public async Task AttachLessonFileAsync(Guid courseId, Guid lessonId, Stream content, string fileName, long length, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) throw new ValidationException($"Định dạng {ext} không được hỗ trợ.");
        if (length > MaxUploadBytes) throw new ValidationException("File vượt quá 2 GB.");
        var course = await GetAsync(courseId, ct);
        var lesson = course.Lessons.FirstOrDefault(l => l.Id == lessonId) ?? throw new NotFoundException("bài giảng");
        var old = lesson.FileKey;
        var oldHls = lesson.HlsKey;
        var oldPreview = lesson.PreviewKey;
        lesson.FileKey = await storage.SaveAsync(content, $"{course.TenantId}/lessons/{courseId}", fileName, ct);
        lesson.FileName = Path.GetFileName(fileName);
        // Video tải lên → xếp hàng chuyển HLS (nếu có ffmpeg); trong lúc chờ/lỗi học viên vẫn xem được file gốc
        lesson.HlsKey = null; lesson.HlsError = null;
        lesson.HlsStatus = lesson.Type == LessonType.Video && HlsVideoExtensions.Contains(ext) && transcoder.IsAvailable ? HlsStatus.Pending : HlsStatus.None;
        // Tài liệu Office → xếp hàng tạo bản PDF để xem trực tiếp; trong lúc chờ/lỗi học viên tải file gốc
        lesson.PreviewKey = null; lesson.PreviewError = null;
        lesson.PreviewStatus = lesson.Type == LessonType.Document && OfficeExtensions.Contains(ext) && length <= MaxPreviewSourceBytes && documents.IsAvailable ? PreviewStatus.Pending : PreviewStatus.None;
        await db.SaveChangesAsync(ct);
        if (oldHls is not null) await storage.DeleteFolderAsync(oldHls, ct);
        if (oldPreview is not null) await storage.DeleteFolderAsync(Path.GetDirectoryName(oldPreview)!.Replace('\\', '/'), ct);
        // Không xoá file cũ nếu bản sao khoá học khác còn dùng
        if (old is not null && !await db.Set<Lesson>().AnyAsync(l => l.FileKey == old, ct)) await storage.DeleteAsync(old, ct);
    }

    /// <summary>Tạo lại bản PDF xem trước cho tài liệu Office (sau lỗi, hoặc khi vừa cài LibreOffice).</summary>
    public async Task RetryPreviewAsync(Guid courseId, Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await db.Set<Lesson>().FirstOrDefaultAsync(l => l.Id == lessonId && l.CourseId == courseId, ct) ?? throw new NotFoundException("bài giảng");
        if (lesson.FileKey is null || lesson.Type != LessonType.Document || !OfficeExtensions.Contains(Path.GetExtension(lesson.FileName ?? "").ToLowerInvariant()))
            throw new ValidationException("Bài này không có tài liệu Office để tạo bản xem trước.");
        if (!documents.IsAvailable) throw new ValidationException("Máy chủ chưa cài LibreOffice nên chưa xem trực tiếp được.");
        if (lesson.PreviewStatus == PreviewStatus.Processing) throw new ValidationException("Tài liệu đang được chuyển đổi.");
        lesson.PreviewStatus = PreviewStatus.Pending; lesson.PreviewError = null;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Chuyển mã lại video (sau lỗi, hoặc khi vừa cài ffmpeg).</summary>
    public async Task RetryHlsAsync(Guid courseId, Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await db.Set<Lesson>().FirstOrDefaultAsync(l => l.Id == lessonId && l.CourseId == courseId, ct) ?? throw new NotFoundException("bài giảng");
        if (lesson.FileKey is null || lesson.Type != LessonType.Video || !HlsVideoExtensions.Contains(Path.GetExtension(lesson.FileName ?? "").ToLowerInvariant()))
            throw new ValidationException("Bài này không có file video để chuyển mã.");
        if (!transcoder.IsAvailable) throw new ValidationException("Máy chủ chưa cài ffmpeg nên chưa chuyển HLS được.");
        if (lesson.HlsStatus == HlsStatus.Processing) throw new ValidationException("Video đang được chuyển mã.");
        lesson.HlsStatus = HlsStatus.Pending; lesson.HlsError = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLessonAsync(Guid courseId, Guid lessonId, CancellationToken ct = default)
    {
        var course = await GetAsync(courseId, ct);
        var lesson = course.Lessons.FirstOrDefault(l => l.Id == lessonId) ?? throw new NotFoundException("bài giảng");
        if (course.Status == CourseStatus.Published && await db.Set<LessonProgress>().AnyAsync(p => p.LessonId == lessonId && p.Status == EnrollmentStatus.Completed, ct))
            throw new ValidationException("Bài đã có học viên hoàn thành. Hãy đặt bài thành không bắt buộc thay vì xoá để giữ lịch sử.");
        var progress = await db.Set<LessonProgress>().Where(p => p.LessonId == lessonId).ToListAsync(ct);
        db.RemoveRange(progress);
        db.Remove(lesson);
        await db.SaveChangesAsync(ct);
        if (lesson.FileKey is { } key && !await db.Set<Lesson>().AnyAsync(l => l.FileKey == key, ct)) await storage.DeleteAsync(key, ct);
        if (lesson.HlsKey is { } hls) await storage.DeleteFolderAsync(hls, ct);
        if (lesson.PreviewKey is { } pv) await storage.DeleteFolderAsync(Path.GetDirectoryName(pv)!.Replace('\\', '/'), ct);
    }

    public async Task MoveLessonAsync(Guid courseId, Guid lessonId, int direction, CancellationToken ct = default)
    {
        var course = await GetAsync(courseId, ct);
        var lesson = course.Lessons.FirstOrDefault(l => l.Id == lessonId) ?? throw new NotFoundException("bài giảng");
        var inSection = course.Lessons.Where(l => l.SectionId == lesson.SectionId).OrderBy(l => l.SortOrder).ToList();
        Swap(inSection, l => l.Id == lessonId, direction, (l, o) => l.SortOrder = o, l => l.SortOrder);
        await db.SaveChangesAsync(ct);
    }

    private static void Swap<T>(List<T> ordered, Func<T, bool> match, int direction, Action<T, int> set, Func<T, int> get)
    {
        var idx = ordered.FindIndex(x => match(x));
        var other = idx + Math.Sign(direction);
        if (idx < 0 || other < 0 || other >= ordered.Count) return;
        // Chuẩn hoá thứ tự 1..n trước khi đổi chỗ để tránh trùng SortOrder
        for (var i = 0; i < ordered.Count; i++) set(ordered[i], i + 1);
        var a = get(ordered[idx]);
        set(ordered[idx], get(ordered[other]));
        set(ordered[other], a);
    }

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
}
