using System.Reflection;
using System.Text.Json;
using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Events;

/// <summary>
/// Chạy lại các handler sự kiện bị lỗi (lỗi tạm thời: mất mạng, database bận...), theo lịch lùi dần; quá số lần thì đánh dấu Dead để quản trị xem.
/// Đồng thời phát lại sự kiện kẹt trong outbox (ứng dụng tắt giữa lúc lưu nghiệp vụ và lúc phát sự kiện).
/// Handler chạy lại có thể lặp một phần tác dụng nếu lần trước đã làm dở (VD đã gửi thông báo rồi mới lỗi).
/// </summary>
public sealed class EventRetryService(IServiceScopeFactory scopes, Lms.SharedKernel.Abstractions.IDistributedLock locks, ILogger<EventRetryService> logger)
{
    public static readonly TimeSpan OutboxGrace = TimeSpan.FromMinutes(5);

    public static async Task RecordFailureAsync(IServiceScopeFactory scopes, IIntegrationEvent e, Type handler, Exception error, ILogger logger)
    {
        try
        {
            // Scope riêng: DbContext hiện tại có thể đang giữ thay đổi dở dang của handler lỗi
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(e.TenantId);
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var now = DateTime.UtcNow;
            db.Add(new FailedEvent
            {
                EventType = e.GetType().Name, Handler = handler.FullName!, Payload = JsonSerializer.Serialize(e, e.GetType()),
                Attempts = 1, NextAttemptAt = WebhookRules.NextAttempt(1, now)!.Value, LastError = Trim(error.Message),
            });
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { logger.LogError(ex, "Không lưu được sự kiện lỗi để chạy lại"); }
    }

    /// <summary>Chạy lại các sự kiện đến hạn của một doanh nghiệp. Trả về số sự kiện đã xử lý xong.</summary>
    public async Task<int> RunDueAsync(Guid tenantId, CancellationToken ct = default, DateTime? at = null)
    {
        // Job nền và nút "Chạy lại" trên giao diện không được chạy trùng một sự kiện
        await using var gate = await locks.AcquireAsync($"events:{tenantId}", ct);
        var now = at ?? DateTime.UtcNow;
        List<Guid> due;
        using (var scope = NewScope(tenantId))
            due = await scope.ServiceProvider.GetRequiredService<DbContext>().Set<FailedEvent>()
                .Where(f => f.Status == FailedEventStatus.Pending && f.NextAttemptAt <= now).OrderBy(f => f.NextAttemptAt).Take(50).Select(f => f.Id).ToListAsync(ct);

        await RecoverOutboxAsync(tenantId, now, ct);

        var done = 0;
        foreach (var id in due)
        {
            Exception? error = null;
            using (var scope = NewScope(tenantId))
            {
                var db = scope.ServiceProvider.GetRequiredService<DbContext>();
                var f = await db.Set<FailedEvent>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                if (f is null) continue;
                try { await InvokeAsync(scope.ServiceProvider, f, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { error = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex; }
            }
            // Cập nhật trạng thái ở scope sạch
            using var save = NewScope(tenantId);
            var sdb = save.ServiceProvider.GetRequiredService<DbContext>();
            var row = await sdb.Set<FailedEvent>().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (row is null) continue;
            if (error is null) { sdb.Remove(row); done++; }
            else
            {
                row.Attempts++;
                row.LastError = Trim(error.Message);
                if (WebhookRules.NextAttempt(row.Attempts, now) is { } next) row.NextAttemptAt = next;
                else row.Status = FailedEventStatus.Dead;
                logger.LogWarning(error, "Chạy lại sự kiện {Event} lần {Attempt} vẫn lỗi", row.EventType, row.Attempts);
            }
            await sdb.SaveChangesAsync(ct);
        }
        return done;
    }

    /// <summary>Sự kiện còn nằm trong outbox quá 5 phút = ứng dụng đã dừng trước khi phát xong → phát lại cho mọi handler.</summary>
    private async Task RecoverOutboxAsync(Guid tenantId, DateTime now, CancellationToken ct)
    {
        var limit = now - OutboxGrace;
        List<OutboxMessage> stuck;
        using (var scope = NewScope(tenantId))
            stuck = await scope.ServiceProvider.GetRequiredService<DbContext>().Set<OutboxMessage>().AsNoTracking()
                .Where(m => m.CreatedAt <= limit).OrderBy(m => m.CreatedAt).Take(100).ToListAsync(ct);
        foreach (var m in stuck)
        {
            using var scope = NewScope(tenantId);
            try
            {
                var type = EventType(m.EventType);
                var e = JsonSerializer.Deserialize(m.Payload, type) ?? throw new InvalidOperationException("Dữ liệu sự kiện rỗng.");
                var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
                await (Task)typeof(IEventBus).GetMethod(nameof(IEventBus.PublishAsync))!.MakeGenericMethod(type).Invoke(bus, [e, ct])!;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Không phát lại được sự kiện {Event} trong outbox", m.EventType);
                continue;
            }
            await scope.ServiceProvider.GetRequiredService<DbContext>().Set<OutboxMessage>().Where(x => x.Id == m.Id).ExecuteDeleteAsync(ct);
        }
    }

    private static Type EventType(string name) =>
        typeof(IIntegrationEvent).Assembly.GetTypes().FirstOrDefault(t => t.Name == name && typeof(IIntegrationEvent).IsAssignableFrom(t))
        ?? throw new InvalidOperationException($"Không còn loại sự kiện {name}.");

    private IServiceScope NewScope(Guid tenantId)
    {
        var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tenantId);
        return scope;
    }

    private static Task InvokeAsync(IServiceProvider services, FailedEvent f, CancellationToken ct)
    {
        var type = EventType(f.EventType);
        var handlerType = typeof(IEventHandler<>).MakeGenericType(type);
        var handler = services.GetServices(handlerType).FirstOrDefault(h => h!.GetType().FullName == f.Handler)
                      ?? throw new InvalidOperationException($"Không còn handler {f.Handler}.");
        var e = JsonSerializer.Deserialize(f.Payload, type) ?? throw new InvalidOperationException("Dữ liệu sự kiện rỗng.");
        return (Task)handlerType.GetMethod(nameof(IEventHandler<UserCreated>.HandleAsync))!.Invoke(handler, [e, ct])!;
    }

    private static string Trim(string s) => s.Length <= 1000 ? s : s[..1000];
}
