using Lms.Modules.Training.Application;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Lms.UnitTests;

public class ReportCacheTests
{
    private sealed class Clock : Lms.SharedKernel.Abstractions.IClock { public DateTime UtcNow => DateTime.UtcNow; }

    [Fact]
    public async Task ConcurrentRequests_ComputeOnce_AndCacheUntilRefresh()
    {
        var cache = new ReportCache(new MemoryCache(new MemoryCacheOptions()), new Clock());
        var calls = 0;
        async Task<int> Compute() { Interlocked.Increment(ref calls); await Task.Delay(100); return calls; }
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => cache.GetAsync("k", false, Compute)));
        Assert.Equal(1, calls);                                   // 20 người cùng mở → tính 1 lần
        Assert.All(results, r => Assert.Equal(1, r.Value));
        Assert.Equal(1, (await cache.GetAsync("k", false, Compute)).Value);   // lấy bản lưu tạm
        Assert.Equal(2, (await cache.GetAsync("k", true, Compute)).Value);    // Làm mới: tính lại
    }

    [Fact]
    public async Task FailedComputation_IsNotCached()
    {
        var cache = new ReportCache(new MemoryCache(new MemoryCacheOptions()), new Clock());
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync<int>("x", false, () => throw new InvalidOperationException()));
        Assert.Equal(5, (await cache.GetAsync("x", false, () => Task.FromResult(5))).Value);
    }

    [Fact]
    public void Key_SeparatesTenantFilterAndScope_IgnoresOrder()
    {
        Guid t1 = Guid.NewGuid(), t2 = Guid.NewGuid(), a = Guid.NewGuid(), b = Guid.NewGuid();
        Assert.NotEqual(ReportCache.Key("c", t1, null), ReportCache.Key("c", t2, null));
        Assert.NotEqual(ReportCache.Key("c", t1, null, a), ReportCache.Key("c", t1, null, b));
        Assert.NotEqual(ReportCache.Key("c", t1, null), ReportCache.Key("c", t1, [a]));
        Assert.Equal(ReportCache.Key("c", t1, [a, b]), ReportCache.Key("c", t1, [b, a]));
    }
}
