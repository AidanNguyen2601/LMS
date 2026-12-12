using System.Text.Json;
using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Events;

/// <summary>
/// Bus sự kiện trong tiến trình: gọi lần lượt các handler đã đăng ký, cùng scope (cùng DbContext).
/// Lỗi ở một handler được ghi log và không chặn handler khác. Handler lỗi được lưu lại (org.failed_events) để job nền chạy lại — xem EventRetryService.
/// Trong lúc xử lý, doanh nghiệp hiện tại được đặt theo sự kiện (TenantId) — cần cho request chưa đăng nhập như lần đăng nhập SSO đầu tiên
/// (nếu không, bộ lọc theo doanh nghiệp rỗng và handler không thấy dữ liệu). Xong thì trả lại như cũ.
/// </summary>
public sealed class InProcessEventBus(IServiceProvider services, IServiceScopeFactory scopes, ILogger<InProcessEventBus> logger) : IEventBus
{
    private readonly Dictionary<object, OutboxMessage> _staged = new(ReferenceEqualityComparer.Instance);

    public void Stage<TEvent>(TEvent e) where TEvent : IIntegrationEvent
    {
        if (e.TenantId == Guid.Empty) throw new InvalidOperationException($"Sự kiện {e.GetType().Name} thiếu TenantId.");
        var row = new OutboxMessage { TenantId = e.TenantId, EventType = e.GetType().Name, Payload = JsonSerializer.Serialize(e, e.GetType()) };
        services.GetRequiredService<DbContext>().Add(row);
        _staged[e] = row;
    }

    public async Task PublishAsync<TEvent>(TEvent e, CancellationToken ct = default) where TEvent : IIntegrationEvent
    {
        var context = services.GetService<RequestContext>();
        var previous = context?.TenantId;
        if (context is not null && previous != e.TenantId) context.SetTenant(e.TenantId);
        try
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
                    await EventRetryService.RecordFailureAsync(scopes, e, handler.GetType(), ex, logger);
                }
            }
            // Phát xong (handler lỗi đã được lưu riêng để chạy lại) → xoá khỏi outbox
            if (_staged.Remove(e, out var row))
            {
                var db = services.GetRequiredService<DbContext>();
                await db.Set<OutboxMessage>().IgnoreQueryFilters().Where(x => x.Id == row.Id).ExecuteDeleteAsync(CancellationToken.None);
                db.Entry(row).State = EntityState.Detached;
            }
        }
        finally
        {
            if (context is not null && context.TenantId != previous) context.SetTenant(previous);
        }
    }
}
