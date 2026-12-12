using System.Text.RegularExpressions;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>
/// Ảnh chèn trong trình soạn thảo (bài đọc, mô tả khoá học): PNG/JPEG/GIF/WebP ≤ 5 MB, kiểm tra theo nội dung file (không tin phần mở rộng),
/// lưu theo doanh nghiệp. Không nhận SVG (có thể chứa script).
/// </summary>
public static partial class EditorImageService
{
    public const long MaxBytes = 5 * 1024 * 1024;

    [GeneratedRegex(@"^[0-9a-f]{32}_img\.(png|jpg|gif|webp)$")]
    private static partial Regex NamePattern();

    /// <summary>Tên file hợp lệ trong URL /files/editor/{tenantId}/{name} (chống đường dẫn lạ).</summary>
    public static bool IsValidName(string name) => NamePattern().IsMatch(name);

    public static string Folder(Guid tenantId) => $"{tenantId}/editor";

    /// <summary>Lưu ảnh, trả về URL tương đối để chèn vào nội dung.</summary>
    public static async Task<string> SaveAsync(Stream content, long length, Guid tenantId, IFileStorage storage, CancellationToken ct = default)
    {
        if (length <= 0) throw new ValidationException("Chọn file ảnh.");
        if (length > MaxBytes) throw new ValidationException("Ảnh tối đa 5 MB.");
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        if (ms.Length > MaxBytes) throw new ValidationException("Ảnh tối đa 5 MB.");
        var ext = ImageSniffer.Detect(ms.GetBuffer().AsSpan(0, (int)ms.Length)) ?? throw new ValidationException("Chỉ nhận ảnh PNG, JPG, GIF hoặc WebP.");
        ms.Position = 0;
        var key = await storage.SaveAsync(ms, Folder(tenantId), "img" + ext, ct);
        return $"/files/editor/{tenantId}/{Path.GetFileName(key)}";
    }
}

/// <summary>
/// Dọn ảnh trình soạn thảo không còn được nội dung nào dùng (người soạn đổi ý, xoá ảnh khỏi bài giảng, xoá khoá học...).
/// Chỉ xoá ảnh cũ hơn MinAge để không xoá nhầm ảnh vừa tải lên khi bài giảng chưa kịp lưu.
/// </summary>
public static partial class EditorImageCleanup
{
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(7);

    [GeneratedRegex(@"[0-9a-f]{32}_img\.(png|jpg|gif|webp)")]
    private static partial Regex NameInText();

    /// <summary>Tên file ảnh có mặt trong các đoạn nội dung (HTML).</summary>
    public static HashSet<string> ReferencedNames(IEnumerable<string?> contents) =>
        contents.Where(c => !string.IsNullOrEmpty(c)).SelectMany(c => NameInText().Matches(c!).Select(m => m.Value)).ToHashSet();

    /// <summary>Ảnh quá tuổi và không được tham chiếu.</summary>
    public static List<string> FindUnused(IEnumerable<(string Name, DateTime LastWriteUtc)> files, ISet<string> referenced, DateTime nowUtc) =>
        files.Where(f => EditorImageService.IsValidName(f.Name) && nowUtc - f.LastWriteUtc >= MinAge && !referenced.Contains(f.Name)).Select(f => f.Name).ToList();

    public static async Task<int> RunAsync(Microsoft.EntityFrameworkCore.DbContext db, IFileStorage storage, Guid tenantId, DateTime nowUtc, CancellationToken ct = default)
    {
        var dir = storage.GetPhysicalPath(EditorImageService.Folder(tenantId));
        if (!Directory.Exists(dir)) return 0;
        var files = new DirectoryInfo(dir).EnumerateFiles().Select(f => (f.Name, f.LastWriteTimeUtc)).ToList();
        if (!files.Any(f => nowUtc - f.LastWriteTimeUtc >= MinAge)) return 0;   // chưa có ảnh nào đủ tuổi → khỏi truy vấn
        var contents = await db.Set<Domain.Course>().Where(c => c.Description != null && c.Description.Contains("_img.")).Select(c => c.Description)
            .Concat(db.Set<Domain.Lesson>().Where(l => l.Body != null && l.Body.Contains("_img.")).Select(l => l.Body)).ToListAsync(ct);
        var unused = FindUnused(files, ReferencedNames(contents), nowUtc);
        foreach (var name in unused) await storage.DeleteAsync($"{EditorImageService.Folder(tenantId)}/{name}", ct);
        return unused.Count;
    }
}
