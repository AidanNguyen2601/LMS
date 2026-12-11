using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

public sealed record AudienceRule(AudienceKind Kind, Guid? RefId, bool IncludeSubDepartments);
public sealed record AudienceUser(Guid Id, Guid? DepartmentId, Guid? JobTitleId, bool IsActive);

/// <summary>Xác định danh sách nhân viên thuộc đối tượng giao đào tạo (hợp của các điều kiện).</summary>
public static class AudienceResolver
{
    public static HashSet<Guid> Resolve(IEnumerable<AudienceUser> users, IReadOnlyDictionary<Guid, Guid?> departmentParents, IEnumerable<AudienceRule> rules)
    {
        var active = users.Where(u => u.IsActive).ToList();
        var result = new HashSet<Guid>();
        foreach (var rule in rules)
        {
            IEnumerable<AudienceUser> matched = rule.Kind switch
            {
                AudienceKind.AllUsers => active,
                AudienceKind.User => active.Where(u => u.Id == rule.RefId),
                AudienceKind.JobTitle => active.Where(u => u.JobTitleId == rule.RefId),
                AudienceKind.Department => active.Where(u => u.DepartmentId is { } d && InDepartment(d, rule.RefId, rule.IncludeSubDepartments, departmentParents)),
                _ => [],
            };
            result.UnionWith(matched.Select(u => u.Id));
        }
        return result;
    }

    public static bool InDepartment(Guid departmentId, Guid? target, bool includeChildren, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        if (target is null) return false;
        if (departmentId == target) return true;
        if (!includeChildren) return false;
        Guid? cur = parents.GetValueOrDefault(departmentId);
        for (var i = 0; cur is not null && i < 50; i++)
        {
            if (cur == target) return true;
            cur = parents.GetValueOrDefault(cur.Value);
        }
        return false;
    }
}

public static class DueDateCalculator
{
    /// <summary>Hạn hoàn thành: ngày cố định, hoặc N ngày sau ngày giao (cuối ngày theo giờ UTC).</summary>
    public static DateTime? Compute(DueMode mode, DateTime? fixedDate, int? days, DateTime assignedAtUtc) => mode switch
    {
        DueMode.FixedDate => fixedDate,
        DueMode.DaysAfterAssigned when days is > 0 => assignedAtUtc.Date.AddDays(days.Value + 1).AddTicks(-1),
        _ => null,
    };
}

public sealed record ReminderPolicy(IReadOnlyList<int> DaysBefore, int OverdueEveryDays, bool EscalateToManager);
public sealed record TargetSnapshot(Guid TargetId, int Cycle, DateTime? DueAt, bool IsDone);
public sealed record ReminderDecision(ReminderKind Kind, string DedupKey);

/// <summary>
/// Quyết định gửi nhắc nhở nào ở thời điểm hiện tại. Mỗi nhắc nhở có khoá chống trùng (DedupKey) — job chạy nhiều lần vẫn chỉ gửi một lần.
/// - Sắp đến hạn: chỉ gửi mốc gần nhất đã tới (VD 7,3,1 ngày) để không dồn nhiều email.
/// - Quá hạn: gửi lại mỗi N ngày; báo quản lý một lần mỗi chu kỳ khi quá hạn từ 1 ngày.
/// </summary>
public static class ReminderPlanner
{
    public static List<ReminderDecision> Plan(TargetSnapshot t, ReminderPolicy policy, DateTime now)
    {
        var result = new List<ReminderDecision>();
        if (t.IsDone || t.DueAt is not { } due) return result;
        var prefix = $"{t.TargetId:N}:{t.Cycle}";
        if (now < due)
        {
            var daysLeft = (due - now).TotalDays;
            var milestone = policy.DaysBefore.Where(d => d > 0 && daysLeft <= d).DefaultIfEmpty(-1).Min();
            if (milestone > 0) result.Add(new ReminderDecision(ReminderKind.DueSoon, $"{prefix}:due:{milestone}"));
            return result;
        }
        var overdueDays = (now - due).TotalDays;
        var every = Math.Max(1, policy.OverdueEveryDays);
        var n = (int)Math.Floor(overdueDays / every);
        result.Add(new ReminderDecision(ReminderKind.Overdue, $"{prefix}:overdue:{n}"));
        if (policy.EscalateToManager && overdueDays >= 1) result.Add(new ReminderDecision(ReminderKind.ManagerEscalation, $"{prefix}:escalate"));
        return result;
    }
}

public static class RecurrencePolicy
{
    /// <summary>Số ngày trước hạn đào tạo lại thì mở chu kỳ mới (để học viên có thời gian học).</summary>
    public const int RenewWindowDays = 30;

    public static DateTime NextDue(DateTime completedAt, int months) => completedAt.AddMonths(months);

    public static bool ShouldRenew(DateTime? completedAt, int? months, DateTime now) =>
        completedAt is { } c && months is > 0 && now >= NextDue(c, months.Value).AddDays(-RenewWindowDays);
}

public enum ComplianceState { NotStarted, InProgress, CompletedOnTime, CompletedLate, Overdue, Exempt }

public static class ComplianceCalculator
{
    public static ComplianceState State(TargetStatus status, DateTime? dueAt, DateTime? completedAt, int progressPercent, DateTime now) => status switch
    {
        TargetStatus.Exempt => ComplianceState.Exempt,
        TargetStatus.Completed => dueAt is { } d && completedAt > d ? ComplianceState.CompletedLate : ComplianceState.CompletedOnTime,
        _ when dueAt is { } d && now > d => ComplianceState.Overdue,
        _ => progressPercent > 0 ? ComplianceState.InProgress : ComplianceState.NotStarted,
    };

    public static string Label(ComplianceState s) => s switch
    {
        ComplianceState.NotStarted => "Chưa học",
        ComplianceState.InProgress => "Đang học",
        ComplianceState.CompletedOnTime => "Hoàn thành đúng hạn",
        ComplianceState.CompletedLate => "Hoàn thành trễ hạn",
        ComplianceState.Overdue => "Quá hạn",
        ComplianceState.Exempt => "Miễn",
        _ => s.ToString(),
    };

    /// <summary>Tỷ lệ tuân thủ = đã hoàn thành / (tổng − được miễn).</summary>
    public static decimal Rate(IEnumerable<ComplianceState> states)
    {
        var list = states.Where(s => s != ComplianceState.Exempt).ToList();
        if (list.Count == 0) return 100;
        var done = list.Count(s => s is ComplianceState.CompletedOnTime or ComplianceState.CompletedLate);
        return Math.Round(done * 100m / list.Count, 1);
    }
}

public enum PeriodKind { Month = 1, Quarter = 2 }

public sealed record ReportPeriod(string Label, DateTime StartUtc, DateTime EndUtc);

/// <summary>Dữ liệu tối thiểu của một lượt giao để tính trạng thái tại một thời điểm trong quá khứ.</summary>
public sealed record HistoricalTarget(DateTime AssignedAt, DateTime? DueAt, DateTime? CompletedAt, bool Exempt);

public sealed record PeriodStat(ReportPeriod Period, int Total, int CompletedOnTime, int CompletedLate, int Overdue, int Pending, int Exempt, decimal Rate,
    int CompletedInPeriod, int BecameOverdueInPeriod);

/// <summary>
/// Báo cáo tuân thủ theo kỳ: tính lại trạng thái tại thời điểm cuối mỗi kỳ (tháng/quý) từ ngày giao, hạn, ngày hoàn thành.
/// Lượt giao chưa tồn tại ở thời điểm đó không tính. Giới hạn: đào tạo lại định kỳ chỉ còn chu kỳ hiện tại (chu kỳ cũ lưu ở bảng điểm).
/// </summary>
public static class ComplianceHistory
{
    /// <summary>N kỳ gần nhất (tính cả kỳ đang diễn ra), ranh giới kỳ theo giờ địa phương của doanh nghiệp.</summary>
    public static List<ReportPeriod> Periods(PeriodKind kind, int count, DateTime nowUtc, TimeZoneInfo tz)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz);
        var months = kind == PeriodKind.Quarter ? 3 : 1;
        var start = new DateTime(local.Year, kind == PeriodKind.Quarter ? (local.Month - 1) / 3 * 3 + 1 : local.Month, 1);
        var list = new List<ReportPeriod>();
        for (var i = 0; i < Math.Clamp(count, 1, 60); i++)
        {
            var s = start.AddMonths(-months * i);
            var e = s.AddMonths(months);
            var label = kind == PeriodKind.Quarter ? $"Q{(s.Month - 1) / 3 + 1}/{s.Year}" : $"{s:MM/yyyy}";
            list.Add(new ReportPeriod(label, ToUtc(s, tz), ToUtc(e, tz).AddTicks(-1)));
        }
        list.Reverse();
        return list;
    }

    private static DateTime ToUtc(DateTime local, TimeZoneInfo tz) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);

    /// <summary>Thống kê tại cuối kỳ. Kỳ đang diễn ra: tính tới thời điểm hiện tại.</summary>
    public static PeriodStat Compute(ReportPeriod period, IEnumerable<HistoricalTarget> targets, DateTime nowUtc)
    {
        var asOf = period.EndUtc < nowUtc ? period.EndUtc : nowUtc;
        int total = 0, onTime = 0, late = 0, overdue = 0, pending = 0, exempt = 0, completedIn = 0, overdueIn = 0;
        foreach (var t in targets)
        {
            if (t.AssignedAt > asOf) continue;
            total++;
            var done = t.CompletedAt is { } c && c <= asOf;
            if (t.CompletedAt is { } ci && ci >= period.StartUtc && ci <= asOf) completedIn++;
            if (t.Exempt && !done) { exempt++; continue; }
            if (done)
            {
                if (t.DueAt is { } d && t.CompletedAt > d) late++; else onTime++;
            }
            else if (t.DueAt is { } due && due < asOf)
            {
                overdue++;
                if (due >= period.StartUtc) overdueIn++;
            }
            else pending++;
        }
        var counted = total - exempt;
        var rate = counted == 0 ? 100 : Math.Round((onTime + late) * 100m / counted, 1);
        return new PeriodStat(period, total, onTime, late, overdue, pending, exempt, rate, completedIn, overdueIn);
    }
}
