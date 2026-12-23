using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

/// <summary>
/// Ẩn danh hoá (module Tương tác): xoá thông báo, email trong hàng đợi, thiết bị nhận thông báo đẩy của người này; trong thông báo của người khác
/// (VD quản lý được báo "Nguyễn A chưa hoàn thành…") thay tên cũ bằng tên ẩn danh, xoá email đã gửi có nhắc tên/email cũ. Giữ điểm thưởng, huy hiệu.
/// </summary>
internal sealed class UserAnonymizedEngagementHandler(DbContext db) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        await db.Set<Notification>().Where(n => n.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<EmailMessage>().Where(m => m.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<DeviceToken>().Where(d => d.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<PushOptOut>().Where(p => p.UserId == e.UserId).ExecuteDeleteAsync(ct);

        var anon = AnonymizationRules.NameFor(e.UserId);
        if (AnonymizationRules.IsSearchable(e.FormerName) && e.FormerName is { } name)
        {
            await db.Set<Notification>().Where(n => n.Title.Contains(name) || n.Message.Contains(name))
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.Title, n => n.Title.Replace(name, anon)).SetProperty(n => n.Message, n => n.Message.Replace(name, anon)), ct);
            var encoded = System.Net.WebUtility.HtmlEncode(name);
            await db.Set<EmailMessage>().Where(m => m.Subject.Contains(name) || m.HtmlBody.Contains(name) || m.HtmlBody.Contains(encoded)).ExecuteDeleteAsync(ct);
        }
        if (AnonymizationRules.IsSearchable(e.FormerEmail) && e.FormerEmail is { } email)
        {
            await db.Set<Notification>().Where(n => n.Message.Contains(email)).ExecuteUpdateAsync(s => s.SetProperty(n => n.Message, n => n.Message.Replace(email, "")), ct);
            await db.Set<EmailMessage>().Where(m => m.HtmlBody.Contains(email)).ExecuteDeleteAsync(ct);
        }
    }
}
