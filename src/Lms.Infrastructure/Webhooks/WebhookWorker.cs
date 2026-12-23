using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Webhooks;

/// <summary>Gửi webhook bằng HttpClient: không theo chuyển hướng, giới hạn 10 giây, nội dung JSON.</summary>
public sealed class HttpWebhookTransport(IHttpClientFactory http) : IWebhookTransport
{
    public async Task<(int? StatusCode, string? Error)> PostAsync(string url, IReadOnlyDictionary<string, string> headers, string body, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
            foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
            req.Headers.UserAgent.ParseAdd("LMS-Webhook/1.0");
            using var res = await http.CreateClient("webhook").SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            return ((int)res.StatusCode, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (null, ex is TaskCanceledException or OperationCanceledException ? "Hết thời gian chờ máy chủ nhận." : "Không kết nối được: " + ex.Message);
        }
    }
}

/// <summary>Cứ 15 giây tìm doanh nghiệp có lượt webhook đến hạn rồi gửi. Không làm gì nếu không có lượt nào.</summary>
public sealed class WebhookWorker(IServiceScopeFactory scopes, Lms.SharedKernel.Abstractions.IDistributedLock distributed, ILogger<WebhookWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Webhook: lỗi vòng gửi"); }
            try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var sendLock = await distributed.TryAcquireAsync("webhooks", ct);
        if (sendLock is null) return 0;
        List<Guid> tenantIds;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var now = DateTime.UtcNow;
            tenantIds = await db.Set<WebhookDelivery>().IgnoreQueryFilters()
                .Where(d => d.Status == WebhookDeliveryStatus.Pending && d.NextAttemptAt <= now).Select(d => d.TenantId).Distinct().ToListAsync(ct);
        }
        var total = 0;
        foreach (var tid in tenantIds)
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tid);
            total += await scope.ServiceProvider.GetRequiredService<WebhookService>().DeliverDueAsync(ct);
        }
        return total;
    }
}

/// <summary>HTTP handler cho webhook: chặn kết nối tới địa chỉ mạng nội bộ (kiểm tra IP thật sau khi phân giải DNS), không theo chuyển hướng.</summary>
public static class SafeWebhookHandler
{
    public static SocketsHttpHandler Create(bool allowPrivateNetwork) => new()
    {
        AllowAutoRedirect = false,
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await System.Net.Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var target = addresses.FirstOrDefault(a => allowPrivateNetwork || !WebhookRules.IsPrivateAddress(a))
                         ?? throw new HttpRequestException("Địa chỉ nhận thuộc mạng nội bộ — bị chặn (bật Webhooks:AllowPrivateNetwork nếu ERP nằm trong mạng nội bộ).");
            var socket = new System.Net.Sockets.Socket(target.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(target, ctx.DnsEndPoint.Port, ct); return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        },
    };
}
