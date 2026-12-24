using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

/// <summary>GroupId: chỉ thành viên của nhóm người dùng (giao với UserIds nếu có).</summary>
public sealed record ComplianceFilter(Guid? AssignmentId, Guid? DepartmentId, IReadOnlyCollection<Guid>? UserIds = null, bool MandatoryOnly = true, Guid? GroupId = null);

public sealed record ComplianceGroup(string Name, int Total, int CompletedOnTime, int CompletedLate, int InProgress, int NotStarted, int Overdue, int Exempt, decimal Rate);

public sealed record ComplianceRow(TargetRow Target, string AssignmentTitle);

public sealed record ComplianceReport(ComplianceGroup Totals, IReadOnlyList<ComplianceGroup> ByDepartment, IReadOnlyList<ComplianceGroup> ByAssignment, IReadOnlyList<ComplianceRow> Rows);

public sealed record CourseStat(Guid CourseId, string Code, string Title, int Enrolled, int InProgress, int Completed, decimal CompletionRate, int AvgProgress);

/// <summary>Báo cáo tuân thủ đào tạo theo phòng ban/đợt giao, báo cáo nhóm cho quản lý, thống kê khoá học.</summary>
public sealed class ComplianceReportService(DbContext db, AssignmentService assignments, UserDirectory directory, IClock clock,
    ReportCache cache, ITenantContext tenant)
{
    /// <summary>Báo cáo tuân thủ lưu tạm 2 phút, gộp yêu cầu trùng (trang báo cáo, file xuất, API). refresh = tính lại ngay.</summary>
    public Task<CachedReport<ComplianceReport>> BuildCachedAsync(ComplianceFilter filter, bool refresh = false) =>
        cache.GetAsync(ReportCache.Key("compliance", tenant.TenantId, filter.UserIds, filter.AssignmentId, filter.DepartmentId, filter.GroupId, filter.MandatoryOnly),
            refresh, () => BuildAsync(filter, CancellationToken.None));

    public async Task<ComplianceReport> BuildAsync(ComplianceFilter filter, CancellationToken ct = default)
    {
        var aq = db.Set<TrainingAssignment>().AsNoTracking().Where(a => a.Status != AssignmentStatus.Archived);
        if (filter.MandatoryOnly) aq = aq.Where(a => a.IsMandatory);
        if (filter.AssignmentId is { } aid) aq = aq.Where(a => a.Id == aid);
        var assignmentList = await aq.ToDictionaryAsync(a => a.Id, ct);
        var ids = assignmentList.Keys.ToList();
        var tq = db.Set<AssignmentTarget>().AsNoTracking().Where(t => ids.Contains(t.AssignmentId));
        if (await ScopeUsersAsync(filter, ct) is { } uids) { var list = uids.ToList(); tq = tq.Where(t => list.Contains(t.UserId)); }
        var targets = await tq.ToListAsync(ct);
        var rows = await assignments.BuildRowsAsync(targets, ct);
        var targetAssignment = targets.ToDictionary(t => t.Id, t => t.AssignmentId);

        if (filter.DepartmentId is { } dep)
        {
            var parents = await directory.GetDepartmentParentsAsync(ct);
            var users = (await directory.GetManyAsync(rows.Select(r => r.UserId), ct)).ToDictionary(u => u.Id);
            rows = rows.Where(r => users.GetValueOrDefault(r.UserId)?.DepartmentId is { } d && AudienceResolver.InDepartment(d, dep, true, parents)).ToList();
        }
        var result = rows.Select(r => new ComplianceRow(r, assignmentList[targetAssignment[r.TargetId]].Title)).ToList();
        return new ComplianceReport(
            Group("Toàn doanh nghiệp", rows),
            rows.GroupBy(r => r.Department ?? "(Chưa có phòng ban)").Select(g => Group(g.Key, g)).OrderBy(g => g.Rate).ToList(),
            result.GroupBy(r => r.AssignmentTitle).Select(g => Group(g.Key, g.Select(x => x.Target))).OrderBy(g => g.Rate).ToList(),
            result);
    }

    /// <summary>Người trong phạm vi: UserIds (VD nhân viên cấp dưới) giao với thành viên nhóm; null = không giới hạn.</summary>
    private async Task<IReadOnlyCollection<Guid>?> ScopeUsersAsync(ComplianceFilter filter, CancellationToken ct) =>
        await GroupScope.ApplyAsync(directory, filter.UserIds, filter.GroupId, ct);

    /// <summary>Tuân thủ theo kỳ (tháng/quý) — trạng thái tại cuối mỗi kỳ, cùng bộ lọc với báo cáo tuân thủ.</summary>
    public async Task<List<PeriodStat>> HistoryAsync(ComplianceFilter filter, PeriodKind kind, int count, TimeZoneInfo tz, CancellationToken ct = default)
    {
        var aq = db.Set<TrainingAssignment>().AsNoTracking().Where(a => a.Status != AssignmentStatus.Archived);
        if (filter.MandatoryOnly) aq = aq.Where(a => a.IsMandatory);
        if (filter.AssignmentId is { } aid) aq = aq.Where(a => a.Id == aid);
        var ids = await aq.Select(a => a.Id).ToListAsync(ct);
        var tq = db.Set<AssignmentTarget>().AsNoTracking().Where(t => ids.Contains(t.AssignmentId));
        if (await ScopeUsersAsync(filter, ct) is { } uids) { var list = uids.ToList(); tq = tq.Where(t => list.Contains(t.UserId)); }
        var targets = await tq.Select(t => new { t.UserId, t.AssignedAt, t.DueAt, t.CompletedAt, t.Status }).ToListAsync(ct);
        if (filter.DepartmentId is { } dep)
        {
            var parents = await directory.GetDepartmentParentsAsync(ct);
            var users = (await directory.GetManyAsync(targets.Select(t => t.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
            targets = targets.Where(t => users.GetValueOrDefault(t.UserId)?.DepartmentId is { } d && AudienceResolver.InDepartment(d, dep, true, parents)).ToList();
        }
        var history = targets.Select(t => new HistoricalTarget(t.AssignedAt, t.DueAt, t.Status == TargetStatus.Completed ? t.CompletedAt : null, t.Status == TargetStatus.Exempt)).ToList();
        var now = clock.UtcNow;
        return ComplianceHistory.Periods(kind, count, now, tz).Select(p => ComplianceHistory.Compute(p, history, now)).ToList();
    }

    public async Task<ComplianceReport> TeamAsync(Guid managerId, CancellationToken ct = default)
    {
        var reports = await directory.GetReportIdsAsync(managerId, ct);
        return await BuildAsync(new ComplianceFilter(null, null, reports, MandatoryOnly: false), ct);
    }

    /// <summary>Xuất CSV; thời gian đổi từ UTC sang múi giờ của doanh nghiệp.</summary>
    /// <summary>translate: dịch tiêu đề cột/trạng thái theo ngôn ngữ người xem hoặc người nhận (null = tiếng Việt).</summary>
    public static byte[] ToCsv(ComplianceReport report, TimeZoneInfo tz, Func<string, string?>? translate = null) => Csv.Write(
        ["Đợt giao", "Họ tên", "Email", "Phòng ban", "Chu kỳ", "Ngày giao", "Hạn", "Hoàn thành lúc", "Tiến độ %", "Trạng thái", "Lý do miễn"],
        report.Rows.Select(r => new object?[]
        {
            r.AssignmentTitle, r.Target.FullName, r.Target.Email, r.Target.Department, r.Target.Cycle, TenantZones.ToLocal(r.Target.AssignedAt, tz),
            TenantZones.ToLocal(r.Target.DueAt, tz), TenantZones.ToLocal(r.Target.CompletedAt, tz), r.Target.ProgressPercent,
            ComplianceCalculator.Label(r.Target.State), r.Target.ExemptReason,
        }), translate);

    private static ComplianceGroup Group(string name, IEnumerable<TargetRow> rows)
    {
        var list = rows.ToList();
        int C(ComplianceState s) => list.Count(r => r.State == s);
        return new ComplianceGroup(name, list.Count, C(ComplianceState.CompletedOnTime), C(ComplianceState.CompletedLate), C(ComplianceState.InProgress),
            C(ComplianceState.NotStarted), C(ComplianceState.Overdue), C(ComplianceState.Exempt), ComplianceCalculator.Rate(list.Select(r => r.State)));
    }

    public async Task<List<CourseStat>> CourseStatsAsync(CancellationToken ct = default)
    {
        var courses = await db.Set<Course>().AsNoTracking().Where(c => c.Status != CourseStatus.Draft).Select(c => new { c.Id, c.Code, c.Title }).ToListAsync(ct);
        var stats = await db.Set<Enrollment>().GroupBy(e => e.CourseId).Select(g => new
        {
            g.Key, Total = g.Count(), InProgress = g.Count(e => e.Status == EnrollmentStatus.InProgress),
            Done = g.Count(e => e.Status == EnrollmentStatus.Completed), Avg = g.Average(e => (double)e.ProgressPercent),
        }).ToDictionaryAsync(x => x.Key, ct);
        return courses.Select(c =>
        {
            var s = stats.GetValueOrDefault(c.Id);
            var total = s?.Total ?? 0;
            return new CourseStat(c.Id, c.Code, c.Title, total, s?.InProgress ?? 0, s?.Done ?? 0, total == 0 ? 0 : Math.Round((s!.Done * 100m) / total, 1), (int)Math.Round(s?.Avg ?? 0));
        }).OrderByDescending(c => c.Enrolled).ToList();
    }
}

/// <summary>Giới hạn phạm vi người theo nhóm người dùng (dùng chung cho báo cáo tuân thủ, theo kỳ, tự dựng).</summary>
public static class GroupScope
{
    /// <summary>Không lọc nhóm → giữ nguyên userIds. Có nhóm → thành viên nhóm (giao với userIds nếu có; nhóm ngưng dùng → không ai).</summary>
    public static async Task<IReadOnlyCollection<Guid>?> ApplyAsync(Lms.Modules.Organization.Application.UserDirectory directory, IReadOnlyCollection<Guid>? userIds, Guid? groupId, CancellationToken ct)
    {
        if (groupId is not { } g) return userIds;
        var members = (await directory.GroupMembersAsync([g], ct)).GetValueOrDefault(g) ?? [];
        return Intersect(userIds, members);
    }

    public static IReadOnlyCollection<Guid> Intersect(IReadOnlyCollection<Guid>? userIds, IReadOnlySet<Guid> members) =>
        userIds is null ? members.ToList() : userIds.Where(members.Contains).ToList();
}
