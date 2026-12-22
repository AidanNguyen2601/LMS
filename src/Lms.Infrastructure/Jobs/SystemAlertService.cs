using System.Globalization;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Jobs;

/// <summary>
/// Cảnh báo hệ thống cho người có quyền cấu hình (chuông + email), chạy trong job nền của từng doanh nghiệp:
/// sự kiện hết lượt chạy lại, sự kiện kẹt, webhook tự tắt, gửi email lỗi, job nền lỗi. Gửi thêm tới Alerts:Email (đội vận hành) nếu cấu hình.
/// </summary>
public sealed class SystemAlertService(DbContext db, IClock clock, ITenantSettings settings, ITenantContext tenant, UserDirectory directory,
    INotificationService notifications, IncidentService incidents, IEmailSender email, IConfiguration config, ILogger<SystemAlertService> logger)
{
    public const string LastSentKey = "alerts.last_sent_at";
    public const string StuckSentKey = "alerts.stuck_sent_at";

    /// <summary>Trả về true nếu đã gửi cảnh báo.</summary>
    public async Task<bool> RunAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await incidents.PurgeAsync(ct);
        var lastSent = Parse(await settings.GetAsync(LastSentKey, ct));
        if (!SystemAlertRules.CanSend(lastSent, now)) return false;
        var since = lastSent ?? now - SystemAlertRules.FirstLookback;

        var dead = await db.Set<FailedEvent>().CountAsync(f => f.Status == FailedEventStatus.Dead && (f.UpdatedAt ?? f.CreatedAt) > since, ct);
        var stuckSent = Parse(await settings.GetAsync(StuckSentKey, ct));
        var stuckLimit = now - SystemAlertRules.StuckAfter;
        var stuck = SystemAlertRules.IncludeStuck(stuckSent, now)
            ? await db.Set<FailedEvent>().CountAsync(f => f.Status == FailedEventStatus.Pending && f.CreatedAt < stuckLimit, ct) : 0;
        var webhooks = await db.Set<WebhookEndpoint>().CountAsync(w => !w.IsActive && w.DisabledReason != null && w.UpdatedAt > since, ct);
        var recent = await db.Set<SystemIncident>().AsNoTracking().Where(i => i.LastSeenAt > since).OrderByDescending(i => i.LastSeenAt).ToListAsync(ct);
        var summary = recent.GroupBy(i => i.Kind).Select(g => new IncidentSummary(g.Key, g.Sum(i => i.Count), g.First().Message)).ToList();

        var text = SystemAlertRules.Compose(new AlertSnapshot(dead, stuck, webhooks, summary));
        if (text is null) return false;

        // Ghi mốc trước khi gửi: nếu gửi lỗi (VD SMTP hỏng) thì không lặp lại cảnh báo mỗi lượt job
        await settings.SetAsync(LastSentKey, now.ToString("O", CultureInfo.InvariantCulture), ct);
        if (stuck > 0) await settings.SetAsync(StuckSentKey, now.ToString("O", CultureInfo.InvariantCulture), ct);

        const string title = "Cảnh báo hệ thống";
        foreach (var uid in await directory.UsersWithPermissionAsync(Permissions.SettingsManage, ct))
            await notifications.NotifyAsync(uid, title, text, "/Admin/FailedEvents", true, ct);

        if (config["Alerts:Email"] is { Length: > 0 } ops && email.IsConfigured)
        {
            try
            {
                var code = await db.Set<Tenant>().Where(t => t.Id == tenant.TenantId).Select(t => t.Code).FirstOrDefaultAsync(ct);
                await email.SendAsync(ops, $"[LMS {code}] {title}", $"<p>{System.Net.WebUtility.HtmlEncode(text)}</p>", ct);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Không gửi được email cảnh báo cho đội vận hành"); }
        }
        logger.LogWarning("Cảnh báo hệ thống tenant {Tenant}: {Text}", tenant.TenantId, text);
        return true;
    }

    private static DateTime? Parse(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
}
