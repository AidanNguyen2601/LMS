namespace Lms.SharedKernel.Abstractions;

/// <summary>Tenant của request hiện tại (hoặc tenant job nền đang xử lý).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Người dùng của request hiện tại. Job nền: IsAuthenticated = false.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? TenantId { get; }
    string? Email { get; }
    string? FullName { get; }
    bool IsAuthenticated { get; }
    bool IsPlatformAdmin { get; }
    IReadOnlySet<string> Permissions { get; }
    bool HasPermission(string permission);
}

public static class CurrentUserExtensions
{
    public static Guid RequireUserId(this ICurrentUser user) =>
        user.UserId ?? throw new Errors.ForbiddenException("Bạn cần đăng nhập.");
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string hash, string password, out bool needsRehash);
}

public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}

/// <summary>Lưu file (video, tài liệu, gói SCORM). Bản hiện tại lưu đĩa cục bộ; có thể thay bằng S3/Azure Blob.</summary>
public interface IFileStorage
{
    Task<string> SaveAsync(Stream content, string folder, string fileName, CancellationToken ct = default);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    Task DeleteFolderAsync(string folderKey, CancellationToken ct = default);
    /// <summary>Đường dẫn vật lý của một thư mục (dùng khi giải nén gói SCORM).</summary>
    string GetPhysicalPath(string key);
}

/// <summary>Cấu hình theo từng doanh nghiệp (bảng TenantSettings).</summary>
public interface ITenantSettings
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default);
    Task SetAsync(string key, string? value, CancellationToken ct = default);
}

/// <summary>Thông báo trong ứng dụng (chuông) và email.</summary>
public interface INotificationService
{
    Task NotifyAsync(Guid userId, string title, string message, string? link = null, bool sendEmail = false, CancellationToken ct = default);

    /// <summary>Như trên, email dùng mẫu tuỳ biến của doanh nghiệp (nếu có) cho loại email này.</summary>
    Task NotifyAsync(Guid userId, string title, string message, string? link, bool sendEmail, EmailTemplateData email, CancellationToken ct = default);
}

public interface IAppUrls
{
    string BaseUrl { get; }
    string Absolute(string relativePath);
}

/// <summary>Một cột của bảng báo cáo PDF. Weight: tỉ lệ độ rộng so với các cột khác.</summary>
public sealed record PdfColumn(string Header, double Weight = 1, bool AlignRight = false);

/// <summary>Một bảng trong báo cáo PDF (có tiêu đề mục). Ô là chuỗi đã định dạng sẵn (ngày theo giờ doanh nghiệp, %...).</summary>
public sealed record PdfTable(string? Heading, IReadOnlyList<PdfColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record PdfReport(string Title, string? Subtitle, IReadOnlyList<string> SummaryLines, IReadOnlyList<PdfTable> Tables, string AccentColor = "#0f6cbd");

/// <summary>In báo cáo dạng bảng ra PDF (A4 ngang, tiếng Việt, lặp tiêu đề cột mỗi trang, số trang).</summary>
public interface IReportPdfRenderer
{
    byte[] Render(PdfReport report);
}

/// <summary>Dữ liệu cho mẫu email tuỳ biến (xem EmailKinds). Values: giá trị các biến riêng của loại email.</summary>
public sealed record EmailTemplateData(string Kind, IReadOnlyDictionary<string, string?> Values);

/// <summary>Lọc HTML do người dùng soạn (trình soạn thảo): chỉ giữ thẻ/thuộc tính an toàn, bỏ script, sự kiện, javascript: URL.</summary>
public interface IHtmlSanitizer
{
    string Sanitize(string html);
}

/// <summary>Mã hoá dữ liệu bí mật lưu database (VD khoá 2FA). Bản cài: ASP.NET Data Protection (khoá trên volume).</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string? Unprotect(string protectedText);
}

public sealed record VideoTranscodeResult(bool Success, string? Error);

/// <summary>Chuyển video sang HLS (ffmpeg). Bản cài ở Infrastructure; IsAvailable = false khi máy chủ chưa có ffmpeg → video phát trực tiếp file gốc.</summary>
public interface IVideoTranscoder
{
    bool IsAvailable { get; }
    Task<VideoTranscodeResult> TranscodeToHlsAsync(string inputPath, string outputDirectory, CancellationToken ct = default);
}

public sealed record DocumentConvertResult(bool Success, string? Error);

/// <summary>Chuyển tài liệu Office sang PDF (LibreOffice). IsAvailable = false khi máy chủ chưa cài → học viên tải file gốc.</summary>
public interface IDocumentConverter
{
    bool IsAvailable { get; }
    Task<DocumentConvertResult> ConvertToPdfAsync(string inputPath, string outputPdfPath, CancellationToken ct = default);
}
