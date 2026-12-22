using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

/// <summary>Múi giờ của doanh nghiệp cho báo cáo chạy ở job nền (không có TenantTime của Web).</summary>
public static class TenantZones
{
    public static async Task<TimeZoneInfo> FindAsync(DbContext db, Guid? tenantId, CancellationToken ct = default)
    {
        var id = await db.Set<Tenant>().Where(t => t.Id == tenantId).Select(t => t.TimeZoneId).FirstOrDefaultAsync(ct);
        try { return TimeZoneInfo.FindSystemTimeZoneById(id ?? "Asia/Ho_Chi_Minh"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }

    public static DateTime? ToLocal(DateTime? utc, TimeZoneInfo tz) =>
        utc is { } u ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), tz) : null;
}
