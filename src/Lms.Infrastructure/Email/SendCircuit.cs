namespace Lms.Infrastructure.Email;

/// <summary>
/// Ngắt tạm việc gửi khi máy chủ email không kết nối được: sau <see cref="Threshold"/> lần lỗi kết nối liên tiếp thì
/// bỏ qua mọi lần gửi trong <see cref="OpenFor"/>, để job nền (nhắc hạn hàng nghìn người) không bị treo chờ từng email.
/// Logic thuần, an toàn đa luồng.
/// </summary>
public sealed class SendCircuit(int threshold = 3, TimeSpan? openFor = null)
{
    public int Threshold { get; } = threshold;
    public TimeSpan OpenFor { get; } = openFor ?? TimeSpan.FromMinutes(2);

    private readonly Lock _lock = new();
    private int _failures;
    private DateTime? _openUntil;

    /// <summary>Đang ngắt (không nên gửi) tại thời điểm <paramref name="now"/>.</summary>
    public bool IsOpen(DateTime now)
    {
        lock (_lock) return _openUntil is { } until && now < until;
    }

    /// <summary>Thời điểm mở lại (nếu đang ngắt).</summary>
    public DateTime? OpenUntil { get { lock (_lock) return _openUntil; } }

    public void Success()
    {
        lock (_lock) { _failures = 0; _openUntil = null; }
    }

    /// <summary>Ghi nhận một lần lỗi kết nối; trả về true nếu lần này làm mạch chuyển sang ngắt.</summary>
    public bool Failure(DateTime now)
    {
        lock (_lock)
        {
            _failures++;
            if (_failures < Threshold) return false;
            var wasOpen = _openUntil is { } u && now < u;
            _openUntil = now + OpenFor;
            _failures = 0;
            return !wasOpen;
        }
    }
}
