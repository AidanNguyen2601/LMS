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

    /// <summary>
    /// Địa chỉ mạng nội bộ / đặc biệt (loopback, 10/8, 172.16/12, 192.168/16, 169.254/16, 100.64/10, 0/8, multicast, ::1, fc00::/7, fe80::/10).
    /// Webhook mặc định không gửi tới các địa chỉ này (chống SSRF giữa các doanh nghiệp); bật Webhooks:AllowPrivateNetwork khi ERP nằm trong mạng nội bộ.
    /// </summary>
    public static bool IsPrivateAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length == 4)
            return b[0] == 10 || b[0] == 0 || b[0] >= 224
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
                   || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC;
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
