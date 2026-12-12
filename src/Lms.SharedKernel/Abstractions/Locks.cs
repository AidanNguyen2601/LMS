namespace Lms.SharedKernel.Abstractions;

/// <summary>
/// Khoá phân tán theo tên (dùng chung giữa các instance của ứng dụng). Giải phóng bằng <c>await using</c>.
/// Không lồng hai lần cùng một tên khoá (mỗi lần giữ là một kết nối riêng → tự chờ chính mình).
/// </summary>
public interface IDistributedLock
{
    /// <summary>Lấy khoá nếu đang rảnh; null = nơi khác đang giữ (bỏ qua lượt này).</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string key, CancellationToken ct = default);

    /// <summary>Chờ đến khi lấy được khoá (tối đa 30 giây).</summary>
    Task<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default);
}
