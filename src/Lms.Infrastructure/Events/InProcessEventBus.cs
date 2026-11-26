using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Events;

/// <summary>
/// Bus sự kiện trong tiến trình: gọi lần lượt các handler đã đăng ký, cùng scope (cùng DbContext).
/// Lỗi ở một handler được ghi log và không chặn handler khác. Khi cần độ tin cậy cao hơn: Outbox (docs/ROADMAP.md).
/// </summary>
public sealed class InProcessEventBus(IServiceProvider services, ILogger<InProcessEventBus> logger) : IEventBus
{
    public async Task PublishAsync<TEvent>(TEvent e, CancellationToken ct = default) where TEvent : IIntegrationEvent
    {
        foreach (var handler in services.GetServices<IEventHandler<TEvent>>())
        {
            try
            {
                await handler.HandleAsync(e, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Handler {Handler} xử lý {Event} lỗi", handler.GetType().Name, typeof(TEvent).Name);
            }
        }
    }
}
