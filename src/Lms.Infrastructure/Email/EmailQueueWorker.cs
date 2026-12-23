using Lms.Infrastructure.Context;
using Lms.Modules.Engagement.Application;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Email;

/// <summary>
/// Gửi email trong hàng đợi: cứ 3 giây tìm doanh nghiệp có email đến hạn, gửi song song (Email:Parallelism, mặc định 4).
/// Mỗi vòng mỗi doanh nghiệp tối đa 5 lô × 100 email để doanh nghiệp gửi hàng loạt không chặn doanh nghiệp khác.
/// Khoá phân tán: nhiều máy chủ thì chỉ một máy gửi tại một thời điểm. Mỗi giờ xoá email đã gửi/lỗi quá 30 ngày.
/// </summary>
public sealed class EmailQueueWorker(IServiceScopeFactory scopes, IDistributedLock distributed, IEmailSender sender, IConfiguration config, ILogger<EmailQueueWorker> logger) : BackgroundService
{
    public const int BatchSize = 100;
    public const int BatchesPerTenantPerRound = 5;
    private readonly int _parallelism = int.TryParse(config["Email:Parallelism"], out var p) && p > 0 ? Math.Min(p, 32) : 4;
    private DateTime _lastPurge = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            var more = false;
            try { more = await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Hàng đợi email: lỗi vòng gửi"); }
            if (more) continue;   // còn email đến hạn: chạy tiếp ngay
            try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Một vòng gửi; trả về true nếu còn email đến hạn chưa gửi trong vòng này.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        if (!sender.IsConfigured) return false;
        await using var sendLock = await distributed.TryAcquireAsync("email-queue", ct);
        if (sendLock is null) return false;
        List<Guid> tenantIds;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var now = DateTime.UtcNow;
            tenantIds = await EmailQueueService.TenantsWithDueAsync(db, now, ct);
            if (now - _lastPurge > TimeSpan.FromHours(1))
            {
                _lastPurge = now;
                var purged = await EmailQueueService.PurgeAsync(db, now, ct);
                if (purged > 0) logger.LogInformation("Hàng đợi email: đã xoá {Count} email cũ", purged);
            }
        }
        var more = false;
        foreach (var tid in tenantIds)
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tid);
            var queue = scope.ServiceProvider.GetRequiredService<EmailQueueService>();
            for (var i = 0; i < BatchesPerTenantPerRound; i++)
            {
                var r = await queue.SendDueAsync(BatchSize, _parallelism, ct);
                var handled = r.Sent + r.Retrying + r.Failed;
                if (handled > 0) logger.LogInformation("Hàng đợi email: doanh nghiệp {TenantId} gửi {Sent}, chờ gửi lại {Retrying}, lỗi {Failed}", tid, r.Sent, r.Retrying, r.Failed);
                if (handled < BatchSize) break;
                if (i == BatchesPerTenantPerRound - 1) more = true;
            }
        }
        return more;
    }
}
