using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

/// <summary>Luật dự báo rủi ro quá hạn (thuần): sắp đến hạn mà tiến độ còn thấp.</summary>
public static class RiskRules
{
    public const int WatchDays = 14;

    /// <summary>Có nguy cơ quá hạn: trong 14 ngày tới còn dưới 50%; trong 3 ngày tới còn dưới 90%. Đã quá hạn không tính (đã là "quá hạn").</summary>
    public static bool IsAtRisk(DateTime? dueAt, DateTime now, int progressPercent)
    {
        if (dueAt is not { } due || due <= now) return false;
        var days = (due - now).TotalDays;
        return (days <= 3 && progressPercent < 90) || (days <= WatchDays && progressPercent < 50);
    }

    /// <summary>Tháng cuối cùng của dãy 12 tháng kết thúc ở <paramref name="now"/> (đầu tháng, UTC) — để dựng trục xu hướng.</summary>
    public static List<DateTime> LastMonths(DateTime now, int count) =>
        Enumerable.Range(0, count).Select(i => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-(count - 1 - i))).ToList();
}

public sealed record MonthPoint(DateTime Month, int Completions);
public sealed record AtRiskRow(Guid UserId, string FullName, string? Department, string AssignmentTitle, DateTime DueAt, int ProgressPercent);
public sealed record DepartmentRisk(string Department, int AtRisk, int Overdue);
public sealed record DashboardData(
    int ActiveUsers, decimal ComplianceRate, int Overdue, int AtRisk, int CompletionsLast30, int CompletionsPrev30, int CyclesExpiring30,
    List<MonthPoint> Trend, List<ComplianceGroup> Departments, List<DepartmentRisk> DepartmentRisks, List<AtRiskRow> AtRiskRows);

/// <summary>Bảng điều khiển cho lãnh đạo/bộ phận đào tạo: chỉ số chính, xu hướng 12 tháng, so sánh phòng ban, dự báo rủi ro quá hạn.</summary>
public sealed class DashboardService(DbContext db, IClock clock, ComplianceReportService compliance, UserDirectory directory,
    ReportCache cache, ITenantContext tenant)
{
    /// <summary>Bảng điều khiển lưu tạm 2 phút, gộp yêu cầu trùng. refresh = tính lại ngay.</summary>
    public Task<CachedReport<DashboardData>> BuildCachedAsync(bool refresh = false) =>
        cache.GetAsync(ReportCache.Key("dashboard", tenant.TenantId, null), refresh, () => BuildAsync(CancellationToken.None));

    public async Task<DashboardData> BuildAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var report = await compliance.BuildAsync(new ComplianceFilter(null, null), ct);
        var users = await directory.GetAllAsync(true, ct);
        var months = RiskRules.LastMonths(now, 12);
        var from = months[0];
        var done = await db.Set<CourseCompletion>().AsNoTracking().Where(c => c.CompletedAt >= from).Select(c => c.CompletedAt).ToListAsync(ct);
        var trend = months.Select(m => new MonthPoint(m, done.Count(d => d.Year == m.Year && d.Month == m.Month))).ToList();
        var last30 = await db.Set<CourseCompletion>().CountAsync(c => c.CompletedAt > now.AddDays(-30), ct);
        var prev30 = await db.Set<CourseCompletion>().CountAsync(c => c.CompletedAt > now.AddDays(-60) && c.CompletedAt <= now.AddDays(-30), ct);
        var expiring = await db.Set<CourseCompletion>().CountAsync(c => c.ExpiresAt != null && c.ExpiresAt > now && c.ExpiresAt <= now.AddDays(30), ct);

        var atRisk = report.Rows.Where(r => r.Target.State != ComplianceState.Overdue && RiskRules.IsAtRisk(r.Target.DueAt, now, r.Target.ProgressPercent)).ToList();
        var deptRisks = report.Rows.GroupBy(r => r.Target.Department ?? "(Chưa có phòng ban)")
            .Select(g => new DepartmentRisk(g.Key, g.Count(r => r.Target.State != ComplianceState.Overdue && RiskRules.IsAtRisk(r.Target.DueAt, now, r.Target.ProgressPercent)), g.Count(r => r.Target.State == ComplianceState.Overdue)))
            .Where(d => d.AtRisk + d.Overdue > 0).OrderByDescending(d => d.AtRisk + d.Overdue).ToList();
        return new DashboardData(users.Count, report.Totals.Rate, report.Totals.Overdue, atRisk.Count, last30, prev30, expiring, trend, report.ByDepartment.ToList(), deptRisks,
            atRisk.OrderBy(r => r.Target.DueAt).Take(30).Select(r => new AtRiskRow(r.Target.UserId, r.Target.FullName, r.Target.Department, r.AssignmentTitle, r.Target.DueAt!.Value, r.Target.ProgressPercent)).ToList());
    }
}
