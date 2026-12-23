using Lms.Infrastructure.Context;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Export;

/// <summary>Cứ 10 giây: tạo file cho yêu cầu xuất dữ liệu đang chờ (lần lượt từng yêu cầu, khoá phân tán) và xoá file đã quá 24 giờ.</summary>
public sealed class DataExportWorker(IServiceScopeFactory scopes, IDistributedLock distributed, IFileStorage storage, ILogger<DataExportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { while (await RunOnceAsync(stoppingToken)) { } }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Xuất dữ liệu: lỗi vòng chạy"); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Chạy một yêu cầu; trả về true nếu đã chạy (có thể còn yêu cầu khác).</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        await using var exportLock = await distributed.TryAcquireAsync("data-export", ct);
        if (exportLock is null) return false;
        (Guid Id, Guid TenantId)? next;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var now = DateTime.UtcNow;
            var expired = await DataExportService.ExpireAsync(db, storage, now, ct);
            if (expired > 0) logger.LogInformation("Xuất dữ liệu: đã xoá {Count} file hết hạn", expired);
            next = await DataExportService.NextAsync(db, now, ct);
        }
        if (next is not { } n) return false;
        using (var scope = scopes.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(n.TenantId);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await scope.ServiceProvider.GetRequiredService<DataExportService>().RunAsync(n.Id, ct);
            logger.LogInformation("Xuất dữ liệu {ExportId} của doanh nghiệp {TenantId} xong trong {Seconds:0.#} giây", n.Id, n.TenantId, sw.Elapsed.TotalSeconds);
        }
        return true;
    }
}
