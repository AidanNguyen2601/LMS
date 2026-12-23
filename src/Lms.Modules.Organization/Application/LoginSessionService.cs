using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed record SessionView(Guid Id, string Device, string? IpAddress, DateTime CreatedAt, DateTime LastSeenAt, bool Current);

/// <summary>Trạng thái phiên cho middleware (lưu tạm trong bộ nhớ vài chục giây).</summary>
public sealed record SessionState(Guid Id, Guid UserId, Guid TenantId, DateTime LastSeenAt, DateTime? RevokedAt, int IdleMinutes);

/// <summary>Quy tắc phiên đăng nhập (thuần C#, có unit test).</summary>
public static class LoginSessionRules
{
    /// <summary>Cookie đăng nhập hết hạn sau 10 giờ không dùng (trượt) — phiên cũ hơn coi như đã kết thúc.</summary>
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromHours(10);
    /// <summary>Ghi "lần hoạt động cuối" tối đa mỗi phút một lần.</summary>
    public static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(1);

    public static bool IsIdle(DateTime lastSeen, int idleMinutes, DateTime now) => idleMinutes > 0 && now - lastSeen > TimeSpan.FromMinutes(idleMinutes);

    public static bool IsActive(DateTime lastSeen, DateTime? revokedAt, int idleMinutes, DateTime now) =>
        revokedAt is null && now - lastSeen <= CookieLifetime && !IsIdle(lastSeen, idleMinutes, now);

    /// <summary>Tên thiết bị dễ đọc từ User-Agent: "Chrome · Windows", "Safari · iPhone"...</summary>
    public static string DeviceLabel(string? userAgent)
    {
        var ua = userAgent ?? "";
        string Has(params (string Key, string Name)[] map) => map.FirstOrDefault(m => ua.Contains(m.Key, StringComparison.OrdinalIgnoreCase)).Name ?? "";
        var browser = Has(("Edg/", "Edge"), ("OPR/", "Opera"), ("CriOS", "Chrome"), ("Chrome/", "Chrome"), ("FxiOS", "Firefox"), ("Firefox/", "Firefox"), ("Safari/", "Safari"));
        var os = Has(("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("Windows", "Windows"), ("Mac OS X", "macOS"), ("Linux", "Linux"));
        return (browser, os) switch
        {
            ("", "") => "Thiết bị không xác định",
            (var b, "") => b,
            ("", var o) => o,
            var (b, o) => $"{b} · {o}",
        };
    }
}

/// <summary>Phiên đăng nhập web: tạo khi đăng nhập, xem/đăng xuất từ xa, tự kết thúc khi không hoạt động.</summary>
public sealed class LoginSessionService(DbContext db, IClock clock, ITenantSettings settings)
{
    public async Task<Guid> StartAsync(Guid tenantId, Guid userId, string? ip, string? userAgent, CancellationToken ct = default)
    {
        var s = new UserSession
        {
            TenantId = tenantId, UserId = userId, IpAddress = ip?.Length > 64 ? ip[..64] : ip,
            UserAgent = userAgent?.Length > 400 ? userAgent[..400] : userAgent, LastSeenAt = clock.UtcNow,
        };
        db.Add(s);
        await db.SaveChangesAsync(ct);
        return s.Id;
    }

    /// <summary>Trạng thái phiên (đọc theo Id kèm doanh nghiệp từ cookie — middleware chạy trước khi đặt doanh nghiệp).</summary>
    public async Task<SessionState?> GetStateAsync(Guid sessionId, Guid tenantId, CancellationToken ct = default)
    {
        var s = await db.Set<UserSession>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == sessionId && x.TenantId == tenantId).Select(x => new { x.Id, x.UserId, x.TenantId, x.LastSeenAt, x.RevokedAt }).FirstOrDefaultAsync(ct);
        if (s is null) return null;
        var idle = await db.Set<TenantSetting>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Key == SettingKeys.IdleTimeoutMinutes).Select(x => x.Value).FirstOrDefaultAsync(ct);
        return new(s.Id, s.UserId, s.TenantId, s.LastSeenAt, s.RevokedAt, int.TryParse(idle, out var m) && m > 0 ? m : 0);
    }

    public Task TouchAsync(Guid sessionId, Guid tenantId, DateTime now, CancellationToken ct = default) =>
        db.Set<UserSession>().IgnoreQueryFilters().Where(x => x.Id == sessionId && x.TenantId == tenantId && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), ct);

    /// <summary>Kết thúc phiên (đăng xuất, hết thời gian không hoạt động) — dùng cho phiên của chính request hiện tại.</summary>
    public Task EndAsync(Guid sessionId, Guid tenantId, string reason, CancellationToken ct = default) =>
        db.Set<UserSession>().IgnoreQueryFilters().Where(x => x.Id == sessionId && x.TenantId == tenantId && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.UtcNow).SetProperty(x => x.RevokedReason, reason), ct);

    /// <summary>Thiết bị đang đăng nhập của người dùng (doanh nghiệp hiện tại).</summary>
    public async Task<List<SessionView>> ActiveAsync(Guid userId, Guid? currentId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var idle = await settings.GetIntAsync(SettingKeys.IdleTimeoutMinutes, 0, ct);
        var since = now - LoginSessionRules.CookieLifetime;
        var rows = await db.Set<UserSession>().AsNoTracking().Where(x => x.UserId == userId && x.RevokedAt == null && x.LastSeenAt > since)
            .OrderByDescending(x => x.LastSeenAt).ToListAsync(ct);
        return rows.Where(x => LoginSessionRules.IsActive(x.LastSeenAt, x.RevokedAt, idle, now))
            .Select(x => new SessionView(x.Id, LoginSessionRules.DeviceLabel(x.UserAgent), x.IpAddress, x.CreatedAt, x.LastSeenAt, x.Id == currentId)).ToList();
    }

    /// <summary>Người dùng đăng xuất một thiết bị của mình.</summary>
    public async Task RevokeAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var n = await db.Set<UserSession>().Where(x => x.Id == sessionId && x.UserId == userId && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.UtcNow).SetProperty(x => x.RevokedReason, "remote"), ct);
        if (n == 0) throw new NotFoundException("phiên đăng nhập");
    }

    /// <summary>Đăng xuất mọi thiết bị khác (giữ phiên hiện tại); trả về số phiên đã đăng xuất.</summary>
    public Task<int> RevokeOthersAsync(Guid userId, Guid? keepId, CancellationToken ct = default) =>
        db.Set<UserSession>().Where(x => x.UserId == userId && x.RevokedAt == null && x.Id != keepId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.UtcNow).SetProperty(x => x.RevokedReason, "remote"), ct);

    /// <summary>Quản trị đăng xuất mọi phiên của một người: thu hồi phiên và đổi SecurityStamp (cookie cũ, kể cả chưa có mã phiên, đều mất hiệu lực).</summary>
    public async Task<int> RevokeAllAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("người dùng");
        user.RotateSecurityStamp();
        await db.SaveChangesAsync(ct);
        return await db.Set<UserSession>().Where(x => x.UserId == userId && x.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.UtcNow).SetProperty(x => x.RevokedReason, "admin"), ct);
    }

    /// <summary>Xoá phiên đã kết thúc/hết hạn quá 30 ngày (job nền, doanh nghiệp hiện tại).</summary>
    public Task<int> PurgeAsync(CancellationToken ct = default)
    {
        var cutoff = clock.UtcNow.AddDays(-30);
        return db.Set<UserSession>().Where(x => x.LastSeenAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
