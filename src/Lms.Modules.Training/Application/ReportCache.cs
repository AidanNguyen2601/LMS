using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Lms.SharedKernel.Abstractions;
using Microsoft.Extensions.Caching.Memory;

namespace Lms.Modules.Training.Application;

/// <summary>Kết quả báo cáo kèm thời điểm tính (hiện "Số liệu lúc ..." trên trang).</summary>
public sealed record CachedReport<T>(T Value, DateTime GeneratedAt);

/// <summary>
/// Lưu tạm báo cáo nặng (tuân thủ toàn doanh nghiệp, bảng điều khiển) 2 phút và gộp yêu cầu trùng: nhiều người cùng mở một báo cáo
/// thì chỉ tính một lần (đo k6: 30 người cùng mở báo cáo 10.000 người → 95% request 43 giây khi tính riêng từng người).
/// Khoá luôn gồm doanh nghiệp + bộ lọc + phạm vi người xem. Job nền và nghiệp vụ cần số mới gọi thẳng service, không qua đây.
/// </summary>
public sealed class ReportCache(IMemoryCache cache, IClock clock)
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(2);
    private readonly ConcurrentDictionary<string, Lazy<Task<object>>> _inflight = new();

    /// <summary>
    /// Lấy bản lưu tạm hoặc tính mới (refresh = bỏ bản lưu tạm). compute chạy không huỷ giữa chừng (người khác có thể đang chờ cùng kết quả);
    /// người gọi chờ đến khi xong nên scope (DbContext) của người tính đầu tiên còn sống.
    /// </summary>
    public async Task<CachedReport<T>> GetAsync<T>(string key, bool refresh, Func<Task<T>> compute)
    {
        if (!refresh && cache.TryGetValue(key, out CachedReport<T>? hit) && hit is not null) return hit;
        Lazy<Task<object>>? mine = null;
        mine = new Lazy<Task<object>>(async () =>
        {
            try
            {
                var value = await compute();
                var result = new CachedReport<T>(value, clock.UtcNow);
                cache.Set(key, result, Ttl);
                return result;
            }
            finally { _inflight.TryRemove(new KeyValuePair<string, Lazy<Task<object>>>(key, mine!)); }
        });
        var lazy = _inflight.GetOrAdd(key, mine);
        return (CachedReport<T>)await lazy.Value;
    }

    /// <summary>Khoá lưu tạm: tên báo cáo + doanh nghiệp + các phần bộ lọc; danh sách người (phạm vi) được băm gọn, không phụ thuộc thứ tự.</summary>
    public static string Key(string report, Guid? tenantId, IReadOnlyCollection<Guid>? userIds, params object?[] parts)
    {
        var scope = userIds is null ? "all"
            : Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(",", userIds.Order())))).ToLowerInvariant()[..16];
        return $"report:{report}:{tenantId}:{string.Join("|", parts.Select(p => p?.ToString() ?? "-"))}:{scope}";
    }
}
