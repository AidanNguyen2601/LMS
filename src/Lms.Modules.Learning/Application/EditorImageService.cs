using System.Text.RegularExpressions;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;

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
