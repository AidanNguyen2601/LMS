using Lms.Modules.Assessment.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Api;

/// <summary>Phát file có kiểm tra quyền: tài liệu/video bài giảng, ảnh bìa, nội dung gói SCORM, chứng chỉ PDF.</summary>
public static class FileEndpoints
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    public static void Map(WebApplication app)
    {
        var files = app.MapGroup("").RequireAuthorization();

        // Logo doanh nghiệp: công khai (hiện ở trang đăng nhập theo tên miền riêng). URL có ?v= theo file nên cache lâu được.
        app.MapGet("/files/logo/{tenantId:guid}", async (Guid tenantId, DbContext db, IFileStorage storage, HttpContext http, CancellationToken ct) =>
        {
            var key = await db.Set<Lms.Modules.Organization.Domain.Tenant>().Where(t => t.Id == tenantId).Select(t => t.LogoKey).FirstOrDefaultAsync(ct);
            if (key is null) return Results.NotFound();
            var path = storage.GetPhysicalPath(key);
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.File(path, ContentType(path));
        }).AllowAnonymous();

        // Ảnh trong trình soạn thảo: người đăng nhập cùng doanh nghiệp xem được (nội dung bài giảng); tên file khớp mẫu cố định, không trỏ ra ngoài thư mục
        files.MapGet("/files/editor/{tenantId:guid}/{name}", (Guid tenantId, string name, ICurrentUser user, IFileStorage storage, HttpContext http) =>
        {
            if (!user.IsPlatformAdmin && user.TenantId != tenantId) return Results.NotFound();
            if (!Lms.Modules.Learning.Application.EditorImageService.IsValidName(name)) return Results.NotFound();
            var path = storage.GetPhysicalPath($"{Lms.Modules.Learning.Application.EditorImageService.Folder(tenantId)}/{name}");
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=86400";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(path, ContentType(path));
        });

        files.MapGet("/files/lesson/{lessonId:guid}", async (Guid lessonId, ICurrentUser user, DbContext db, IFileStorage storage, bool? download, CancellationToken ct) =>
        {
            var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId, ct);
            if (lesson?.FileKey is null) return Results.NotFound();
            if (!await CanAccessCourseAsync(db, user, lesson.CourseId, lesson.IsPreview, ct)) return Results.Forbid();
            var path = storage.GetPhysicalPath(lesson.FileKey);
            if (!File.Exists(path)) return Results.NotFound();
            return Results.File(path, ContentType(lesson.FileName ?? path), download == true ? lesson.FileName : null, enableRangeProcessing: true);
        });

        // Video HLS: chỉ cho phép đúng tên file index.m3u8 / seg_00000.ts (không thể trỏ ra ngoài thư mục); quyền như file bài giảng
        files.MapGet("/files/hls/{lessonId:guid}/{file}", async (Guid lessonId, string file, ICurrentUser user, DbContext db, IFileStorage storage, HttpContext http, CancellationToken ct) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(file, @"^(index\.m3u8|seg_\d{5}\.ts)$")) return Results.NotFound();
            var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId, ct);
            if (lesson is not { HlsStatus: HlsStatus.Ready, HlsKey: not null }) return Results.NotFound();
            if (!await CanAccessCourseAsync(db, user, lesson.CourseId, lesson.IsPreview, ct)) return Results.Forbid();
            var path = storage.GetPhysicalPath($"{lesson.HlsKey}/{file}");
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=600";
            return Results.File(path, file.EndsWith(".m3u8") ? "application/vnd.apple.mpegurl" : "video/mp2t", enableRangeProcessing: true);
        });
        // HLS nhiều mức chất lượng: thư mục mức v0..v9 (chỉ tên cố định, không trỏ ra ngoài)
        files.MapGet("/files/hls/{lessonId:guid}/{variant}/{file}", async (Guid lessonId, string variant, string file, ICurrentUser user, DbContext db, IFileStorage storage, HttpContext http, CancellationToken ct) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(variant, @"^v\d$") || !System.Text.RegularExpressions.Regex.IsMatch(file, @"^(index\.m3u8|seg_\d{5}\.ts)$")) return Results.NotFound();
            var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId, ct);
            if (lesson is not { HlsStatus: HlsStatus.Ready, HlsKey: not null }) return Results.NotFound();
            if (!await CanAccessCourseAsync(db, user, lesson.CourseId, lesson.IsPreview, ct)) return Results.Forbid();
            var path = storage.GetPhysicalPath($"{lesson.HlsKey}/{variant}/{file}");
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=600";
            return Results.File(path, file.EndsWith(".m3u8") ? "application/vnd.apple.mpegurl" : "video/mp2t", enableRangeProcessing: true);
        });

        // Bản PDF của tài liệu Office (tạo nền bằng LibreOffice): quyền như file bài giảng; chỉ phát khi đã sẵn sàng
        files.MapGet("/files/preview/{lessonId:guid}", async (Guid lessonId, ICurrentUser user, DbContext db, IFileStorage storage, HttpContext http, CancellationToken ct) =>
        {
            var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId, ct);
            if (lesson is not { PreviewStatus: PreviewStatus.Ready, PreviewKey: not null }) return Results.NotFound();
            if (!await CanAccessCourseAsync(db, user, lesson.CourseId, lesson.IsPreview, ct)) return Results.Forbid();
            var path = storage.GetPhysicalPath(lesson.PreviewKey);
            if (!File.Exists(path)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=600";
            return Results.File(path, "application/pdf", enableRangeProcessing: true);
        });

        files.MapGet("/files/thumbnail/{courseId:guid}", async (Guid courseId, DbContext db, IFileStorage storage, CancellationToken ct) =>
        {
            var key = await db.Set<Course>().Where(c => c.Id == courseId).Select(c => c.ThumbnailKey).FirstOrDefaultAsync(ct);
            if (key is null) return Results.NotFound();
            var path = storage.GetPhysicalPath(key);
            return File.Exists(path) ? Results.File(path, ContentType(path)) : Results.NotFound();
        });

        // Nội dung gói SCORM/xAPI: /content/{packageId}/đường/dẫn/file.html
        files.MapGet("/content/{packageId:guid}/{**path}", async (Guid packageId, string path, ICurrentUser user, DbContext db, PackageService packages,
            ContentAccessCache cache, CancellationToken ct) =>
        {
            var uid = user.RequireUserId();
            if (!cache.TryGet(uid, packageId, out var allowed))
            {
                allowed = user.HasPermission(Permissions.CoursesManage) || await db.Set<Lesson>().AnyAsync(l => l.PackageId == packageId
                    && db.Set<Enrollment>().Any(e => e.CourseId == l.CourseId && e.UserId == uid), ct);
                cache.Set(uid, packageId, allowed);
            }
            if (!allowed) return Results.Forbid();
            var package = await packages.GetAsync(packageId, ct);
            if (package is null) return Results.NotFound();
            var file = packages.ResolveFile(package, Uri.UnescapeDataString(path));
            return file is null ? Results.NotFound() : Results.File(file, ContentType(file), enableRangeProcessing: true);
        });

        // Ảnh camera khi thi: chỉ người quản lý đề thi/giám khảo xem, không cache
        files.MapGet("/files/proctor/{snapshotId:guid}", async (Guid snapshotId, ICurrentUser user, ProctoringService proctoring, HttpContext http, CancellationToken ct) =>
        {
            if (!user.HasPermission(Permissions.AssessmentsManage)) return Results.Forbid();
            var path = await proctoring.SnapshotPathAsync(snapshotId, ct);
            if (path is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.File(path, "image/jpeg");
        });

        files.MapGet("/certificates/{id:guid}/pdf", async (Guid id, ICurrentUser user, CertificateService certs, CancellationToken ct) =>
        {
            var cert = await certs.GetAsync(id, user.RequireUserId(), user.HasPermission(Permissions.ReportsView) || user.HasPermission(Permissions.TrainingManage), ct);
            var pdf = await certs.RenderPdfAsync(cert, ct);
            return Results.File(pdf, "application/pdf", $"{cert.Code}.pdf");
        });
    }

    internal static async Task<bool> CanAccessCourseAsync(DbContext db, ICurrentUser user, Guid courseId, bool isPreview, CancellationToken ct)
    {
        if (user.HasPermission(Permissions.CoursesManage)) return true;
        var uid = user.RequireUserId();
        if (await db.Set<Enrollment>().AnyAsync(e => e.CourseId == courseId && e.UserId == uid, ct)) return true;
        return isPreview && await db.Set<Course>().AnyAsync(c => c.Id == courseId && c.Status == CourseStatus.Published && c.Visibility == CourseVisibility.Catalog, ct);
    }

    private static string ContentType(string path) => ContentTypes.TryGetContentType(path, out var t) ? t : "application/octet-stream";
}
