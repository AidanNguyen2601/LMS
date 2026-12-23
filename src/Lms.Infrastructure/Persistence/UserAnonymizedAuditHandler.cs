using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Infrastructure.Persistence;

/// <summary>
/// Ẩn danh hoá (nhật ký kiểm toán): giữ dòng nhật ký (ai làm gì, lúc nào) của tài khoản này nhưng xoá chi tiết thay đổi (chứa họ tên, email, điện thoại cũ);
/// ghi một dòng "Anonymize" không chứa dữ liệu cá nhân.
/// </summary>
internal sealed class UserAnonymizedAuditHandler(LmsDbContext db, ICurrentUser user, IClock clock) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        var id = e.UserId.ToString();
        await db.Set<AuditLog>().Where(a => a.TenantId == e.TenantId && a.EntityType == "User" && a.EntityId == id && a.Action != "Anonymize")
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Changes, (string?)null), ct);
        if (!await db.Set<AuditLog>().AnyAsync(a => a.TenantId == e.TenantId && a.EntityType == "User" && a.EntityId == id && a.Action == "Anonymize", ct))
        {
            db.Add(new AuditLog { TenantId = e.TenantId, UserId = user.UserId, Action = "Anonymize", EntityType = "User", EntityId = id, At = clock.UtcNow });
            await db.SaveChangesAsync(ct);
        }
    }
}
