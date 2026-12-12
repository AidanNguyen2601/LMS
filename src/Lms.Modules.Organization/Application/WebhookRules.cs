using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Lms.Modules.Organization.Application;

/// <summary>Luật thuần của webhook: danh mục sự kiện, ký, lịch thử lại, kiểm tra địa chỉ nhận.</summary>
public static class WebhookRules
{
    public const string UserCreated = "user.created", CourseCompleted = "course.completed", PathCompleted = "path.completed",
        ExamPassed = "exam.passed", CertificateIssued = "certificate.issued", Ping = "webhook.ping";

    public static readonly IReadOnlyList<(string Code, string Name)> Catalog =
    [
        (UserCreated, "Người dùng mới được tạo"),
        (CourseCompleted, "Hoàn thành khoá học"),
        (PathCompleted, "Hoàn thành lộ trình"),
        (ExamPassed, "Đạt bài thi"),
        (CertificateIssued, "Cấp chứng chỉ"),
    ];

    public const int MaxAttempts = 6;
    /// <summary>Tự tắt địa chỉ nhận sau chừng này lần gửi thất bại liên tiếp (đã hết lượt thử).</summary>
    public const int DisableAfterFailures = 20;

    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];

    /// <summary>Thời điểm thử lại sau lần thất bại thứ <paramref name="attempts"/>; null = hết lượt thử.</summary>
    public static DateTime? NextAttempt(int attempts, DateTime now) =>
        attempts >= MaxAttempts ? null : now + Backoff[Math.Clamp(attempts - 1, 0, Backoff.Length - 1)];

    /// <summary>Chữ ký: HMAC-SHA256 của "{timestamp}.{body}", dạng "sha256=hex". Bên nhận kiểm tra thêm timestamp để chống phát lại.</summary>
    public static string Sign(string secret, long timestamp, string body)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{body}"))).ToLowerInvariant();
    }

    public static string NewSecret() => "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static bool Matches(string events, string eventType) =>
        events.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(e => e == "*" || e == eventType);

    public static string NormalizeEvents(IEnumerable<string>? codes)
    {
        var valid = Catalog.Select(c => c.Code).ToHashSet();
        var picked = (codes ?? []).Where(valid.Contains).Distinct().ToList();
        return picked.Count == 0 || picked.Count == valid.Count ? "*" : string.Join(",", picked);
    }

    /// <summary>Địa chỉ phải là http/https hợp lệ, không có thông tin đăng nhập nhúng, không trỏ tới địa chỉ metadata đám mây (169.254.x.x) hoặc "metadata".</summary>
    public static string? ValidateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 500 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            return "Địa chỉ nhận phải bắt đầu bằng http:// hoặc https://.";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Địa chỉ nhận không được chứa tên đăng nhập/mật khẩu.";
        if (IsBlockedHost(u.Host)) return "Địa chỉ nhận không hợp lệ.";
        return null;
    }

    public static bool IsBlockedHost(string host)
    {
        if (host.Equals("metadata", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        return b.Length == 4 && b[0] == 169 && b[1] == 254;
    }
}
