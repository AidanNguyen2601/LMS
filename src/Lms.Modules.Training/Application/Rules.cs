using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

public sealed record AudienceRule(AudienceKind Kind, Guid? RefId, bool IncludeSubDepartments);
public sealed record AudienceUser(Guid Id, Guid? DepartmentId, Guid? JobTitleId, bool IsActive);

/// <summary>Xác định danh sách nhân viên thuộc đối tượng giao đào tạo (hợp của các điều kiện).</summary>
public static class AudienceResolver
{
    /// <summary>groupMembers: thành viên của nhóm người dùng (chỉ nhóm đang dùng); thiếu nhóm → không ai.</summary>
    public static HashSet<Guid> Resolve(IEnumerable<AudienceUser> users, IReadOnlyDictionary<Guid, Guid?> departmentParents, IEnumerable<AudienceRule> rules,
        IReadOnlyDictionary<Guid, HashSet<Guid>>? groupMembers = null)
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
                AudienceKind.Group => rule.RefId is { } g && groupMembers?.GetValueOrDefault(g) is { } members ? active.Where(u => members.Contains(u.Id)) : [],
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
    /// <summary>Hạn hoàn thành (UTC): ngày cố định, hoặc N ngày sau ngày giao — cuối ngày (23:59) theo giờ của doanh nghiệp.</summary>
    public static DateTime? Compute(DueMode mode, DateTime? fixedDate, int? days, DateTime assignedAtUtc, TimeZoneInfo tz) => mode switch
    {
        DueMode.FixedDate => fixedDate,
        DueMode.DaysAfterAssigned when days is > 0 => EndOfLocalDay(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(assignedAtUtc, DateTimeKind.Utc), tz).Date.AddDays(days.Value), tz),
        _ => null,
    };

    /// <summary>Cuối ngày địa phương (23:59:59.999999) đổi sang UTC; độ chính xác micro giây như PostgreSQL.</summary>
    public static DateTime EndOfLocalDay(DateTime localDate, TimeZoneInfo tz) =>
        DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate.Date.AddDays(1).AddTicks(-10), DateTimeKind.Unspecified), tz), DateTimeKind.Utc);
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

    /// <summary>Hạn chu kỳ mới: cuối ngày (23:59 giờ doanh nghiệp) của ngày hoàn thành lần trước cộng N tháng.</summary>
    public static DateTime NextDue(DateTime completedAt, int months, TimeZoneInfo tz) =>
        DueDateCalculator.EndOfLocalDay(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(completedAt, DateTimeKind.Utc), tz).Date.AddMonths(months), tz);

    public static bool ShouldRenew(DateTime? completedAt, int? months, DateTime now) =>
        completedAt is { } c && months is > 0 && now >= c.AddMonths(months.Value).AddDays(-RenewWindowDays);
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

public sealed record BudgetItemInput(Guid Id, int PlannedMonth, decimal Estimated, PlanItemStatus Status);
public sealed record BudgetExpenseInput(Guid? ItemId, DateOnly SpentOn, ExpenseCategory Category, decimal Amount);
public sealed record QuarterBudget(int Quarter, decimal Estimated, decimal Actual);

public sealed record BudgetSummary(decimal Budget, decimal Estimated, decimal Actual, decimal Unallocated, decimal Remaining, decimal UsedPercent,
    bool OverBudget, bool EstimateOverBudget, IReadOnlyList<QuarterBudget> ByQuarter, IReadOnlyDictionary<ExpenseCategory, decimal> ByCategory,
    IReadOnlyDictionary<Guid, decimal> ActualByItem, IReadOnlyList<Guid> OverrunItems, decimal UnassignedActual);

/// <summary>
/// Tổng hợp ngân sách kế hoạch đào tạo: dự toán (bỏ hạng mục huỷ), thực chi, còn lại, % sử dụng, theo quý/loại chi phí,
/// hạng mục vượt dự toán. Thuần C# — xem tests.
/// </summary>
public static class BudgetCalculator
{
    public static int QuarterOf(int month) => (Math.Clamp(month, 1, 12) - 1) / 3 + 1;

    public static BudgetSummary Summarize(decimal budget, IEnumerable<BudgetItemInput> items, IEnumerable<BudgetExpenseInput> expenses)
    {
        var active = items.Where(i => i.Status != PlanItemStatus.Cancelled).ToList();
        var all = items.ToDictionary(i => i.Id);
        var exp = expenses.ToList();
        var estimated = active.Sum(i => i.Estimated);
        var actual = exp.Sum(e => e.Amount);
        var byItem = exp.Where(e => e.ItemId is { } id && all.ContainsKey(id)).GroupBy(e => e.ItemId!.Value).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var byQuarter = Enumerable.Range(1, 4).Select(q => new QuarterBudget(q,
            active.Where(i => QuarterOf(i.PlannedMonth) == q).Sum(i => i.Estimated),
            exp.Where(e => QuarterOf(e.SpentOn.Month) == q).Sum(e => e.Amount))).ToList();
        var byCategory = exp.GroupBy(e => e.Category).OrderByDescending(g => g.Sum(e => e.Amount)).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var overrun = byItem.Where(kv => kv.Value > all[kv.Key].Estimated).Select(kv => kv.Key).ToList();
        return new BudgetSummary(budget, estimated, actual, budget - estimated, budget - actual,
            budget <= 0 ? (actual > 0 ? 100 : 0) : Math.Round(actual * 100m / budget, 1),
            actual > budget, estimated > budget, byQuarter, byCategory, byItem, overrun, actual - byItem.Values.Sum());
    }

    /// <summary>Chi phí bình quân trên mỗi học viên hoàn thành (null nếu chưa ai hoàn thành).</summary>
    public static decimal? CostPerCompletion(decimal actual, int completed) => completed <= 0 ? null : Math.Round(actual / completed, 0);
}

public sealed record QuestionStat(Guid QuestionId, string Text, EvaluationQuestionType Type, int Responses, decimal? Average, IReadOnlyList<int> Distribution, IReadOnlyList<string> Comments);
public sealed record LevelStat(int Requested, int Submitted, decimal ResponseRate, decimal? OverallAverage, IReadOnlyList<QuestionStat> Questions);

/// <summary>Thống kê phiếu đánh giá (cấp 1, 3) và mức đạt chỉ số kết quả (cấp 4). Thuần C# — xem tests.</summary>
public static class EvaluationStats
{
    public static LevelStat Summarize(IReadOnlyList<EvaluationQuestion> questions, int requested, IReadOnlyList<IReadOnlyList<EvaluationAnswer>> submissions)
    {
        var all = submissions.SelectMany(s => s).ToList();
        var stats = questions.OrderBy(q => q.SortOrder).Select(q =>
        {
            var answers = all.Where(a => a.QuestionId == q.Id).ToList();
            if (q.Type == EvaluationQuestionType.Rating)
            {
                var ratings = answers.Where(a => a.Rating is >= 1 and <= 5).Select(a => a.Rating!.Value).ToList();
                var dist = Enumerable.Range(1, 5).Select(v => ratings.Count(r => r == v)).ToList();
                return new QuestionStat(q.Id, q.Text, q.Type, ratings.Count, ratings.Count == 0 ? null : Math.Round((decimal)ratings.Average(), 2), dist, []);
            }
            var comments = answers.Where(a => !string.IsNullOrWhiteSpace(a.Text)).Select(a => a.Text!.Trim()).ToList();
            return new QuestionStat(q.Id, q.Text, q.Type, comments.Count, null, [], comments);
        }).ToList();
        var allRatings = stats.Where(s => s.Type == EvaluationQuestionType.Rating && s.Average is not null).ToList();
        decimal? overall = allRatings.Count == 0 ? null
            : Math.Round(allRatings.Sum(s => s.Average!.Value * s.Responses) / allRatings.Sum(s => s.Responses), 2);
        var rate = requested == 0 ? 0 : Math.Round(submissions.Count * 100m / requested, 1);
        return new LevelStat(requested, submissions.Count, rate, overall, stats);
    }

    /// <summary>
    /// % đạt mục tiêu của chỉ số = (thực tế − ban đầu) / (mục tiêu − ban đầu). Dùng được cả chỉ số cần tăng và cần giảm
    /// (VD số sự cố: ban đầu 10, mục tiêu 2, thực tế 4 → 75%). Null nếu chưa đo hoặc mục tiêu = ban đầu.
    /// </summary>
    public static decimal? MetricAchievement(decimal baseline, decimal target, decimal? actual) =>
        actual is not { } a || target == baseline ? null : Math.Round((a - baseline) * 100m / (target - baseline), 1);

    /// <summary>Kiểm tra câu trả lời trước khi lưu: câu bắt buộc phải trả lời, điểm từ 1 đến 5. Trả về danh sách lỗi.</summary>
    public static List<string> Validate(IReadOnlyList<EvaluationQuestion> questions, IReadOnlyDictionary<Guid, (int? Rating, string? Text)> answers)
    {
        var errors = new List<string>();
        foreach (var q in questions.OrderBy(q => q.SortOrder))
        {
            answers.TryGetValue(q.Id, out var a);
            if (q.Type == EvaluationQuestionType.Rating)
            {
                if (a.Rating is { } r && r is < 1 or > 5) errors.Add($"\"{q.Text}\": điểm phải từ 1 đến 5.");
                else if (q.IsRequired && a.Rating is null) errors.Add($"Chưa chấm điểm: \"{q.Text}\".");
            }
            else if (q.IsRequired && string.IsNullOrWhiteSpace(a.Text)) errors.Add($"Chưa trả lời: \"{q.Text}\".");
        }
        return errors;
    }
}

/// <summary>Một người tham dự theo báo cáo của Zoom/Teams (đã gộp các lần vào/ra thành tổng thời gian).</summary>
public sealed record ParticipantRecord(string? Email, string? Name, int DurationSeconds);
public sealed record AttendeeCandidate(Guid UserId, string FullName, string Email);
public sealed record AttendanceMatch(Guid UserId, string FullName, int Seconds, int Percent, bool Present);
public sealed record AttendanceEvaluation(IReadOnlyList<AttendanceMatch> Matches, IReadOnlyList<ParticipantRecord> Unmatched, int NoShow);

/// <summary>
/// Đối chiếu báo cáo tham dự của Zoom/Teams với danh sách học viên đã đăng ký lớp (thuần C#, xem tests).
/// Khớp theo email (không phân biệt hoa thường); cộng dồn nhiều lần vào/ra của cùng một người; có mặt khi đủ % thời lượng lớp.
/// </summary>
public static class AttendanceCalculator
{
    public static AttendanceEvaluation Evaluate(IEnumerable<ParticipantRecord> participants, IReadOnlyList<AttendeeCandidate> attendees,
        int sessionMinutes, int minPercent, IEnumerable<string?>? ignoreEmails = null)
    {
        var ignore = (ignoreEmails ?? []).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!.Trim().ToLowerInvariant()).ToHashSet();
        var byEmail = new Dictionary<string, int>();
        var anonymous = new List<ParticipantRecord>();
        foreach (var p in participants)
        {
            var key = p.Email?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key)) { anonymous.Add(p); continue; }
            byEmail[key] = byEmail.GetValueOrDefault(key) + Math.Max(0, p.DurationSeconds);
        }
        var total = Math.Max(1, sessionMinutes) * 60;
        var matches = new List<AttendanceMatch>();
        var matchedEmails = new HashSet<string>();
        foreach (var a in attendees)
        {
            var key = a.Email.Trim().ToLowerInvariant();
            if (!byEmail.TryGetValue(key, out var seconds)) continue;
            matchedEmails.Add(key);
            var percent = (int)Math.Min(100, Math.Round(seconds * 100.0 / total));
            matches.Add(new AttendanceMatch(a.UserId, a.FullName, seconds, percent, percent >= minPercent));
        }
        var unmatched = byEmail.Where(kv => !matchedEmails.Contains(kv.Key) && !ignore.Contains(kv.Key)).Select(kv => new ParticipantRecord(kv.Key, null, kv.Value)).Concat(anonymous).ToList();
        var noShow = attendees.Count(a => !matchedEmails.Contains(a.Email.Trim().ToLowerInvariant()));
        return new AttendanceEvaluation(matches.OrderBy(m => m.FullName).ToList(), unmatched, noShow);
    }

    /// <summary>Có nên tự lấy điểm danh lúc này: lớp Zoom/Teams đã kết thúc ≥ 15 phút, trong vòng 48 giờ, chưa nhập, và lần thử trước cách ≥ 20 phút.</summary>
    public static bool ShouldAutoImport(DateTime startUtc, int durationMinutes, DateTime? importedAt, DateTime? lastAttemptAt, DateTime nowUtc)
    {
        if (importedAt is not null) return false;
        var end = startUtc.AddMinutes(durationMinutes);
        if (nowUtc < end.AddMinutes(15) || nowUtc > end.AddHours(48)) return false;
        return lastAttemptAt is null || nowUtc - lastAttemptAt.Value >= TimeSpan.FromMinutes(20);
    }
}

/// <summary>
/// ROI đào tạo (Kirkpatrick/Phillips cấp 5): lợi ích quy đổi tiền từ các chỉ số kết quả so với chi phí đào tạo.
/// Cải thiện của chỉ số = mức thay đổi theo hướng mục tiêu (chỉ số cần giảm: giảm là tốt), nhân giá trị quy đổi mỗi đơn vị.
/// ROI % = (Lợi ích − Chi phí) ÷ Chi phí × 100; BCR = Lợi ích ÷ Chi phí.
/// </summary>
public static class RoiCalculator
{
    public sealed record MetricInput(decimal Baseline, decimal Target, decimal? Actual, decimal? ValuePerUnit);
    public sealed record Result(decimal Benefit, decimal Cost, decimal NetBenefit, decimal? RoiPercent, decimal? BenefitCostRatio, int ValuedMetrics, int MetricsMissingValue);

    /// <summary>Lợi ích của một chỉ số (null nếu chưa đo hoặc chưa quy đổi hoặc mục tiêu = ban đầu).</summary>
    public static decimal? MetricBenefit(MetricInput m)
    {
        if (m.Actual is not { } actual || m.ValuePerUnit is not { } v || m.Target == m.Baseline) return null;
        var direction = m.Target > m.Baseline ? 1 : -1;
        return Math.Round((actual - m.Baseline) * direction * v, 2);
    }

    public static Result Compute(IEnumerable<MetricInput> metrics, decimal cost)
    {
        var list = metrics.ToList();
        var benefits = list.Select(MetricBenefit).Where(b => b is not null).Select(b => b!.Value).ToList();
        var benefit = benefits.Sum();
        return new Result(benefit, cost, benefit - cost,
            cost > 0 ? Math.Round((benefit - cost) * 100m / cost, 1) : null,
            cost > 0 ? Math.Round(benefit / cost, 2) : null,
            benefits.Count, list.Count(m => m.ValuePerUnit is null || m.Actual is null));
    }
}
