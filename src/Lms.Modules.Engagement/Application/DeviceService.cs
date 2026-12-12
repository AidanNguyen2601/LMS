using Lms.Modules.Engagement.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

/// <summary>Đăng ký/gỡ thiết bị nhận thông báo đẩy. Token chuyển sang người dùng mới khi đăng nhập lại trên cùng máy; mỗi người tối đa 10 thiết bị (cũ nhất bị thay).</summary>
public sealed class DeviceService(DbContext db, IClock clock)
{
    public const int MaxDevicesPerUser = 10;

    public async Task RegisterAsync(Guid userId, string token, DevicePlatform platform, string? name, CancellationToken ct = default)
    {
        token = (token ?? "").Trim();
        if (token.Length is < 20 or > 500) throw new ValidationException("Token thiết bị không hợp lệ.");
        if (!Enum.IsDefined(platform)) throw new ValidationException("Nền tảng không hợp lệ (Android, Ios, Web).");
        var now = clock.UtcNow;
        var existing = await db.Set<DeviceToken>().FirstOrDefaultAsync(d => d.Token == token, ct);
        if (existing is null)
        {
            var mine = await db.Set<DeviceToken>().Where(d => d.UserId == userId).OrderBy(d => d.LastSeenAt).ToListAsync(ct);
            if (mine.Count >= MaxDevicesPerUser) db.RemoveRange(mine.Take(mine.Count - MaxDevicesPerUser + 1));
            db.Add(existing = new DeviceToken { Token = token });
        }
        existing.UserId = userId; existing.Platform = platform; existing.DeviceName = name?.Trim() is { Length: > 0 } n ? (n.Length > 200 ? n[..200] : n) : existing.DeviceName;
        existing.LastSeenAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Gỡ thiết bị (khi đăng xuất). Chỉ gỡ được token của chính mình.</summary>
    public async Task<bool> UnregisterAsync(Guid userId, string token, CancellationToken ct = default)
    {
        var d = await db.Set<DeviceToken>().FirstOrDefaultAsync(x => x.Token == token && x.UserId == userId, ct);
        if (d is null) return false;
        db.Remove(d);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public Task<List<PushDevice>> DevicesAsync(Guid userId, CancellationToken ct = default) =>
        db.Set<DeviceToken>().AsNoTracking().Where(d => d.UserId == userId).OrderByDescending(d => d.LastSeenAt)
            .Select(d => new PushDevice(d.Token, d.Platform.ToString())).ToListAsync(ct);

    public async Task RemoveTokensAsync(IEnumerable<string> tokens, CancellationToken ct = default)
    {
        var list = tokens.ToList();
        if (list.Count == 0) return;
        db.RemoveRange(await db.Set<DeviceToken>().Where(d => list.Contains(d.Token)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
