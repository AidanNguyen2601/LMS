using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

/// <summary>Quy tắc ẩn danh hoá (thuần C#, có unit test).</summary>
public static class AnonymizationRules
{
    public const string DisplayName = "Người dùng đã ẩn danh";

    /// <summary>Tên thay thế: "Người dùng đã ẩn danh 1a2b3c" (6 ký tự cuối của Id để các dòng báo cáo vẫn phân biệt được).</summary>
    public static string NameFor(Guid id) => $"{DisplayName} {id:N}"[..(DisplayName.Length + 7)];

    /// <summary>Email thay thế: tên miền .invalid không bao giờ nhận thư; không trùng giữa người dùng.</summary>
    public static string EmailFor(Guid id) => $"an-danh-{id:N}@an-danh.invalid";

    /// <summary>Tên/email cũ đủ dài để tìm thay trong dữ liệu của người khác (tránh thay nhầm chuỗi quá ngắn như "An").</summary>
    public static bool IsSearchable(string? s) => s is { Length: >= 6 };

    /// <summary>Lý do không được ẩn danh hoá (null = được).</summary>
    public static string? BlockReason(UserStatus status, bool isPlatformAdmin, bool alreadyAnonymized, bool isSelf) =>
        alreadyAnonymized ? "Tài khoản đã được ẩn danh hoá."
        : isSelf ? "Không thể tự ẩn danh hoá tài khoản của mình."
        : isPlatformAdmin ? "Không ẩn danh hoá tài khoản quản trị nền tảng."
        : status != UserStatus.Inactive ? "Chỉ ẩn danh hoá được người dùng đã ngưng hoạt động (nghỉ việc)."
        : null;

}

/// <summary>
/// Ẩn danh hoá người dùng đã nghỉ việc (Nghị định 13/2023 về bảo vệ dữ liệu cá nhân): thay họ tên, email; xoá điện thoại, mã nhân viên,
/// liên kết SSO/SCIM, mật khẩu, 2FA. Giữ phòng ban, chức danh, kết quả học/thi/chứng chỉ để báo cáo và kiểm toán.
/// Các module khác xoá/thay dữ liệu cá nhân của mình qua sự kiện <see cref="UserAnonymized"/>. Không hoàn tác được.
/// </summary>
public sealed class UserAnonymizer(DbContext db, IEventBus events, ITenantContext tenant, ICurrentUser currentUser, ITenantSettings settings, IClock clock)
{
    public async Task AnonymizeAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Set<User>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("người dùng");
        if (AnonymizationRules.BlockReason(user.Status, user.IsPlatformAdmin, user.AnonymizedAt is not null, currentUser.UserId == userId) is { } reason)
            throw new ValidationException(reason);
        await ApplyAsync(userId, ct);
    }

    /// <summary>Tự ẩn danh hoá người dùng đã ngưng hoạt động quá số tháng cấu hình (job nền gọi theo từng doanh nghiệp).</summary>
    public async Task<int> AnonymizeDueAsync(CancellationToken ct = default)
    {
        var months = await settings.GetIntAsync(SettingKeys.AnonymizeAfterMonths, 0, ct);
        if (months <= 0) return 0;
        var now = clock.UtcNow;
        var cutoff = now.AddMonths(-months);
        var due = await db.Set<User>().AsNoTracking()
            .Where(u => u.AnonymizedAt == null && !u.IsPlatformAdmin && u.Status == UserStatus.Inactive
                        && (u.DeactivatedAt ?? u.UpdatedAt ?? u.CreatedAt) <= cutoff)
            .Select(u => u.Id).Take(500).ToListAsync(ct);
        foreach (var id in due) await ApplyAsync(id, ct);
        return due.Count;
    }

    private async Task ApplyAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var former = await db.Set<User>().AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.FullName, u.Email }).FirstAsync(ct);
        var name = AnonymizationRules.NameFor(userId);
        var email = AnonymizationRules.EmailFor(userId);
        // ExecuteUpdate (không qua theo dõi thay đổi) để nhật ký kiểm toán không lưu lại họ tên/email cũ
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Set<User>().Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.FullName, name).SetProperty(u => u.Email, email).SetProperty(u => u.NormalizedEmail, TextUtil.NormalizeEmail(email))
            .SetProperty(u => u.Phone, (string?)null).SetProperty(u => u.EmployeeCode, (string?)null)
            .SetProperty(u => u.ExternalProvider, (string?)null).SetProperty(u => u.ExternalSubject, (string?)null).SetProperty(u => u.ScimExternalId, (string?)null)
            .SetProperty(u => u.PasswordHash, (string?)null).SetProperty(u => u.TwoFactorEnabled, false).SetProperty(u => u.TwoFactorSecret, (string?)null)
            .SetProperty(u => u.TwoFactorRecoveryCodes, (string?)null).SetProperty(u => u.PreferredLanguage, (string?)null)
            .SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString("N")).SetProperty(u => u.AnonymizedAt, now), ct);
        await db.Set<UserSession>().Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);   // IP, thiết bị
        var e = new UserAnonymized(tenant.TenantId!.Value, userId, former.FullName, former.Email);
        events.Stage(e);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.PublishAsync(e, ct);
    }
}
