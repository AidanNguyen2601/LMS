using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed class TenantSettingsService(DbContext db) : ITenantSettings
{
    private Dictionary<string, string?>? _cache;

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        _cache ??= await db.Set<TenantSetting>().AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        return _cache.TryGetValue(key, out var v) ? v : SettingKeys.Defaults.GetValueOrDefault(key);
    }

    public async Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default) =>
        int.TryParse(await GetAsync(key, ct), out var n) ? n : defaultValue;

    public async Task SetAsync(string key, string? value, CancellationToken ct = default)
    {
        var s = await db.Set<TenantSetting>().FirstOrDefaultAsync(x => x.Key == key, ct);
        if (s is null) db.Add(s = new TenantSetting { Key = key });
        s.Value = value;
        await db.SaveChangesAsync(ct);
        _cache = null;
    }
}
