using System.Threading.Channels;
using Lms.Infrastructure.Context;
using Lms.Modules.Engagement.Application;
using Lms.SharedKernel.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Push;

/// <summary>Hàng đợi push trong bộ nhớ: đầy thì bỏ tin cũ nhất. Chỉ bật khi đã cấu hình FCM.</summary>
public sealed class PushQueue(IPushSender sender) : IPushQueue
{
    private readonly Channel<PushMessage> _channel = Channel.CreateBounded<PushMessage>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    public bool Enabled => sender.IsConfigured;
    public void Enqueue(PushMessage message) => _channel.Writer.TryWrite(message);
    public ChannelReader<PushMessage> Reader => _channel.Reader;
}

/// <summary>Lấy từng tin trong hàng đợi, tìm thiết bị của người nhận, gửi qua FCM và xoá token hết hiệu lực. Lỗi một tin không ảnh hưởng tin khác.</summary>
public sealed class PushWorker(PushQueue queue, IPushSender sender, IServiceScopeFactory scopes, ILogger<PushWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!sender.IsConfigured) return;
        try
        {
            await foreach (var m in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try { await ProcessAsync(m, stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Gửi push cho {User} lỗi", m.UserId); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Gửi một tin. Trả về số thiết bị đã gửi.</summary>
    public async Task<int> ProcessAsync(PushMessage m, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(m.TenantId);
        var devices = scope.ServiceProvider.GetRequiredService<DeviceService>();
        var list = await devices.DevicesAsync(m.UserId, ct);
        if (list.Count == 0) return 0;
        var result = await sender.SendAsync(list, m.Title, m.Body, m.Link, ct);
        if (result.InvalidTokens.Count > 0) await devices.RemoveTokensAsync(result.InvalidTokens, ct);
        return result.Sent;
    }
}
