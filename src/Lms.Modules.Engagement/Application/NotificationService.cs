using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Engagement.Application;

/// <summary>Thông báo chuông trong ứng dụng + email (nếu đã cấu hình SMTP, qua hàng đợi gửi nền) theo mẫu của doanh nghiệp. Lỗi gửi email không làm hỏng nghiệp vụ.</summary>
public sealed class NotificationService(DbContext db, UserDirectory directory, IEmailSender email, EmailComposer composer, IPushQueue push, ITenantContext tenant,
    EmailQueueService queue, IncidentService incidents, IUiTranslator translator, ILogger<NotificationService> logger) : INotificationService
{
    public Task NotifyAsync(Guid userId, string title, string message, string? link = null, bool sendEmail = false, CancellationToken ct = default) =>
        NotifyAsync(userId, title, message, link, sendEmail, new EmailTemplateData(EmailKinds.General, new Dictionary<string, string?>()), ct);

    public async Task NotifyAsync(Guid userId, string title, string message, string? link, bool sendEmail, EmailTemplateData template, CancellationToken ct = default)
    {
        // Chuông lưu tiếng Việt gốc; trang Thông báo dịch lúc hiển thị theo ngôn ngữ người xem. Push và email dịch theo ngôn ngữ ưa thích của người nhận.
        var n = new Notification { UserId = userId, Title = title, Message = message, Link = link };
        db.Add(n);
        // Email: soạn sẵn theo mẫu + ngôn ngữ người nhận rồi xếp hàng cùng giao dịch với thông báo; worker nền gửi song song và tự gửi lại khi lỗi
        if (sendEmail && email.IsConfigured)
        {
            try
            {
                var user = await directory.GetAsync(userId, ct);
                if (user is { IsActive: true })
                {
                    var content = await composer.ComposeAsync(template.Kind, user.FullName, title, message, link, template.Values, ct, user.Language);
                    queue.Enqueue(user.Email, content.Subject, content.Html, userId, n.Id, template.Attachment);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Soạn email thông báo cho {UserId} thất bại", userId);
                try { await incidents.RecordAsync(IncidentKinds.EmailFailed, $"\"{title}\": {ex.GetType().Name} — {ex.Message}", ct); }
                catch (Exception rex) { logger.LogWarning(rex, "Không ghi được sự cố gửi email"); }
            }
        }
        await db.SaveChangesAsync(ct);
        // Push di động (nếu đã cấu hình FCM): gửi nền, không làm chậm nghiệp vụ
        if (push.Enabled && tenant.TenantId is { } tid && !await IsPushOptedOutAsync(userId, template.Kind, ct))
        {
            var lang = await directory.LanguageAsync(userId, ct);
            push.Enqueue(new PushMessage(tid, userId, translator.Text(title, lang), translator.Text(message, lang), link));
        }
    }

    private async Task<bool> IsPushOptedOutAsync(Guid userId, string kind, CancellationToken ct) =>
        kind != EmailKinds.General && await db.Set<PushOptOut>().AnyAsync(p => p.UserId == userId && p.Kind == kind, ct);

    public Task<List<Notification>> RecentAsync(Guid userId, int take = 30, CancellationToken ct = default) =>
        db.Set<Notification>().AsNoTracking().Where(n => n.UserId == userId).OrderByDescending(n => n.CreatedAt).Take(take).ToListAsync(ct);

    public Task<int> UnreadCountAsync(Guid userId, CancellationToken ct = default) =>
        db.Set<Notification>().CountAsync(n => n.UserId == userId && !n.IsRead, ct);

    public async Task MarkReadAsync(Guid userId, Guid? id, CancellationToken ct = default)
    {
        var list = await db.Set<Notification>().Where(n => n.UserId == userId && !n.IsRead && (id == null || n.Id == id)).ToListAsync(ct);
        list.ForEach(n => n.IsRead = true);
        await db.SaveChangesAsync(ct);
    }
}
