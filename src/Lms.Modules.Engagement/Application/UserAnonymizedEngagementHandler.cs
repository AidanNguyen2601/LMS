using Lms.Modules.Engagement.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

/// <summary>Ẩn danh hoá (module Tương tác): xoá thông báo, email trong hàng đợi, thiết bị nhận thông báo đẩy của người này. Giữ điểm thưởng, huy hiệu.</summary>
internal sealed class UserAnonymizedEngagementHandler(DbContext db) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        await db.Set<Notification>().Where(n => n.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<EmailMessage>().Where(m => m.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<DeviceToken>().Where(d => d.UserId == e.UserId).ExecuteDeleteAsync(ct);
        await db.Set<PushOptOut>().Where(p => p.UserId == e.UserId).ExecuteDeleteAsync(ct);
    }
}
