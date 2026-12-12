using System.Security.Cryptography;
using System.Text;
using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

/// <summary>Luật thuần cho lớp học tập trung: xếp chỗ/danh sách chờ và mã điểm danh QR đổi theo phút.</summary>
public static class SessionRules
{
    /// <summary>Kết quả đăng ký: đủ chỗ → Confirmed (hoặc chờ duyệt nếu lớp cần quản lý duyệt); hết chỗ → Waitlist.</summary>
    public static AttendeeStatus OnRegister(int? capacity, int confirmedCount, bool requireApproval) =>
        requireApproval ? AttendeeStatus.PendingApproval
        : capacity is { } c && confirmedCount >= c ? AttendeeStatus.Waitlist : AttendeeStatus.Confirmed;

    /// <summary>Sau khi được duyệt: còn chỗ → Confirmed, hết chỗ → Waitlist.</summary>
    public static AttendeeStatus OnApproved(int? capacity, int confirmedCount) =>
        capacity is { } c && confirmedCount >= c ? AttendeeStatus.Waitlist : AttendeeStatus.Confirmed;

    public static int FreeSeats(int? capacity, int confirmedCount) => capacity is { } c ? Math.Max(0, c - confirmedCount) : int.MaxValue;

    public const int CodeWindowSeconds = 60;

    /// <summary>Mã điểm danh của một khoảng 60 giây (6 chữ số). Màn hình QR hiển thị mã hiện tại; chấp nhận mã của khoảng trước để bù thời gian quét.</summary>
    public static string CheckInCode(string secret, DateTime utc)
    {
        var slot = new DateTimeOffset(utc).ToUnixTimeSeconds() / CodeWindowSeconds;
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var mac = h.ComputeHash(BitConverter.GetBytes(slot));
        var n = (BitConverter.ToUInt32(mac, 0) & 0x7FFFFFFF) % 1_000_000;
        return n.ToString("D6");
    }

    public static bool IsValidCode(string secret, string? code, DateTime utc) =>
        !string.IsNullOrEmpty(code) && (code == CheckInCode(secret, utc) || code == CheckInCode(secret, utc.AddSeconds(-CodeWindowSeconds)));

    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Cho phép điểm danh từ 30 phút trước giờ bắt đầu đến 60 phút sau khi lớp kết thúc.</summary>
    public static bool InCheckInWindow(DateTime start, int durationMinutes, DateTime now) =>
        now >= start.AddMinutes(-30) && now <= start.AddMinutes(durationMinutes + 60);
}
