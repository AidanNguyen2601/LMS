using Lms.Modules.Engagement.Domain;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

/// <summary>Tuỳ chọn nhận push theo loại thông báo của từng người. Chỉ ảnh hưởng push; chuông và email không đổi.</summary>
public sealed class PushPreferenceService(DbContext db)
{
    /// <summary>Các loại có thể tắt push (không gồm đặt lại mật khẩu — không gửi qua push).</summary>
    public static IEnumerable<EmailKind> Kinds => EmailKinds.All.Where(k => k.Code != EmailKinds.PasswordReset);

    public async Task<HashSet<string>> OptedOutAsync(Guid userId, CancellationToken ct = default) =>
        (await db.Set<PushOptOut>().Where(p => p.UserId == userId).Select(p => p.Kind).ToListAsync(ct)).ToHashSet();

    public Task<bool> IsOptedOutAsync(Guid userId, string kind, CancellationToken ct = default) =>
        db.Set<PushOptOut>().AnyAsync(p => p.UserId == userId && p.Kind == kind, ct);

    /// <summary>Đặt danh sách loại được nhận push; các loại không có trong danh sách bị tắt.</summary>
    public async Task SetEnabledAsync(Guid userId, IEnumerable<string> enabledKinds, CancellationToken ct = default)
    {
        var valid = Kinds.Select(k => k.Code).ToHashSet();
        var enabled = enabledKinds.ToHashSet();
        if (enabled.Any(k => !valid.Contains(k))) throw new ValidationException("Loại thông báo không hợp lệ.");
        var want = valid.Where(k => !enabled.Contains(k)).ToHashSet();
        var current = await db.Set<PushOptOut>().Where(p => p.UserId == userId).ToListAsync(ct);
        db.RemoveRange(current.Where(p => !want.Contains(p.Kind)));
        foreach (var k in want.Where(k => current.All(p => p.Kind != k))) db.Add(new PushOptOut { UserId = userId, Kind = k });
        await db.SaveChangesAsync(ct);
    }
}
