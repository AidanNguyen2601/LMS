using System.Net;
using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Engagement.Application;

/// <summary>Thông báo chuông trong ứng dụng + email (nếu đã cấu hình SMTP). Lỗi gửi email không làm hỏng nghiệp vụ.</summary>
public sealed class NotificationService(DbContext db, UserDirectory directory, IEmailSender email, IAppUrls urls, ITenantContext tenant,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task NotifyAsync(Guid userId, string title, string message, string? link = null, bool sendEmail = false, CancellationToken ct = default)
    {
        var n = new Notification { UserId = userId, Title = title, Message = message, Link = link };
        db.Add(n);
        await db.SaveChangesAsync(ct);
        if (!sendEmail || !email.IsConfigured) return;
        try
        {
            var user = await directory.GetAsync(userId, ct);
            if (user is null || !user.IsActive) return;
            var org = await db.Set<Tenant>().Where(t => t.Id == tenant.TenantId).Select(t => new { t.Name, t.PrimaryColor }).FirstOrDefaultAsync(ct);
            await email.SendAsync(user.Email, $"[{org?.Name ?? "LMS"}] {title}", BuildHtml(org?.Name ?? "LMS", org?.PrimaryColor ?? "#0f6cbd", user.FullName, title, message,
                link is null ? null : urls.Absolute(link)), ct);
            n.EmailSent = true;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Gửi email thông báo cho {UserId} thất bại", userId);
        }
    }

    public static string BuildHtml(string orgName, string color, string fullName, string title, string message, string? url)
    {
        Func<string?, string?> e = WebUtility.HtmlEncode;
        var button = url is null ? "" :
            $"<p style=\"margin:24px 0\"><a href=\"{e(url)}\" style=\"background:{e(color)};color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none\">Mở trên hệ thống</a></p>";
        return $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;max-width:560px;margin:auto;color:#1f2933">
              <div style="border-top:4px solid {e(color)};padding:20px 0 4px"><strong>{e(orgName)}</strong> · Đào tạo trực tuyến</div>
              <h2 style="font-size:18px">{e(title)}</h2>
              <p>Chào {e(fullName)},</p>
              <p>{e(message)}</p>
              {button}
              <p style="color:#6b7785;font-size:12px">Email tự động từ hệ thống đào tạo, vui lòng không trả lời.</p>
            </div>
            """;
    }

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
