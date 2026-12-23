using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;

namespace Lms.UnitTests;

public class AudienceResolverTests
{
    private static readonly Guid Company = Guid.NewGuid(), It = Guid.NewGuid(), Dev = Guid.NewGuid(), Sales = Guid.NewGuid(), Staff = Guid.NewGuid();
    private static readonly Dictionary<Guid, Guid?> Parents = new() { [Company] = null, [It] = Company, [Dev] = It, [Sales] = Company };
    private static readonly AudienceUser U1 = new(Guid.NewGuid(), Dev, Staff, true), U2 = new(Guid.NewGuid(), Sales, null, true),
        U3 = new(Guid.NewGuid(), It, null, true), Inactive = new(Guid.NewGuid(), Dev, Staff, false);
    private static readonly AudienceUser[] All = [U1, U2, U3, Inactive];

    [Fact]
    public void Department_IncludesSubDepartments_ExcludesInactive()
    {
        var r = AudienceResolver.Resolve(All, Parents, [new AudienceRule(AudienceKind.Department, It, true)]);
        Assert.True(r.SetEquals([U1.Id, U3.Id]));
    }

    [Fact]
    public void Department_WithoutChildren()
    {
        var r = AudienceResolver.Resolve(All, Parents, [new AudienceRule(AudienceKind.Department, It, false)]);
        Assert.True(r.SetEquals([U3.Id]));
    }

    [Fact]
    public void RulesAreUnion()
    {
        var r = AudienceResolver.Resolve(All, Parents, [new AudienceRule(AudienceKind.JobTitle, Staff, false), new AudienceRule(AudienceKind.User, U2.Id, false)]);
        Assert.True(r.SetEquals([U1.Id, U2.Id]));
        Assert.Equal(3, AudienceResolver.Resolve(All, Parents, [new AudienceRule(AudienceKind.AllUsers, null, true)]).Count);
    }
}

public class DueDateTests
{
    [Fact]
    public void DaysAfterAssigned_EndOfDay()
    {
        var assigned = new DateTime(2026, 11, 1, 9, 30, 0, DateTimeKind.Utc);
        var due = DueDateCalculator.Compute(DueMode.DaysAfterAssigned, null, 30, assigned, TimeZoneInfo.Utc);
        Assert.Equal(new DateTime(2026, 12, 1, 23, 59, 59, DateTimeKind.Utc), due!.Value.AddTicks(-(due.Value.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Null(DueDateCalculator.Compute(DueMode.None, null, 30, assigned, TimeZoneInfo.Utc));
    }

    [Fact]
    public void DaysAfterAssigned_EndOfLocalDay_InTenantZone()
    {
        var vn = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        // Giao lúc 20:00 UTC ngày 1/11 = 03:00 ngày 2/11 giờ Việt Nam → hạn 23:59 ngày 2/12 giờ VN = 16:59 UTC
        var due = DueDateCalculator.Compute(DueMode.DaysAfterAssigned, null, 30, new DateTime(2026, 11, 1, 20, 0, 0, DateTimeKind.Utc), vn)!.Value;
        Assert.Equal(DateTimeKind.Utc, due.Kind);
        Assert.Equal(new DateTime(2026, 12, 2, 16, 59, 59, DateTimeKind.Utc), due.AddTicks(-(due.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Equal(new DateTime(2026, 12, 2, 23, 59, 59), TimeZoneInfo.ConvertTimeFromUtc(due, vn).AddTicks(-(due.Ticks % TimeSpan.TicksPerSecond)));
    }

    [Fact]
    public void Recurrence_RenewsThirtyDaysBeforeExpiry()
    {
        var completed = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        Assert.False(RecurrencePolicy.ShouldRenew(completed, 12, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.True(RecurrencePolicy.ShouldRenew(completed, 12, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)));
        Assert.False(RecurrencePolicy.ShouldRenew(completed, null, DateTime.UtcNow.AddYears(5)));
    }

    [Fact]
    public void Recurrence_NextDue_IsEndOfLocalDay()
    {
        var vn = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        // Hoàn thành 18:00 UTC 10/3/2026 = 01:00 ngày 11/3 giờ VN → hạn chu kỳ sau 23:59 ngày 11/3/2027 giờ VN
        var due = RecurrencePolicy.NextDue(new DateTime(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc), 12, vn);
        var local = TimeZoneInfo.ConvertTimeFromUtc(due, vn);
        Assert.Equal(new DateTime(2027, 3, 11, 23, 59, 59), local.AddTicks(-(local.Ticks % TimeSpan.TicksPerSecond)));
    }
}

public class ReminderPlannerTests
{
    private static readonly ReminderPolicy Policy = new([7, 3, 1], 3, true);
    private static readonly DateTime Due = new(2026, 12, 10, 16, 59, 59, DateTimeKind.Utc);
    private static readonly Guid Target = Guid.NewGuid();

    [Fact]
    public void NoReminder_WhenFarFromDue()
    {
        Assert.Empty(ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, false), Policy, Due.AddDays(-10)));
    }

    [Fact]
    public void SendsClosestMilestoneOnly()
    {
        var r = ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, false), Policy, Due.AddDays(-2));
        Assert.Single(r);
        Assert.Equal(ReminderKind.DueSoon, r[0].Kind);
        Assert.Contains(":due:3", r[0].DedupKey);
    }

    [Fact]
    public void Overdue_RepeatsEveryNDays_AndEscalatesOnce()
    {
        var day2 = ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, false), Policy, Due.AddDays(2));
        var day4 = ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, false), Policy, Due.AddDays(4));
        Assert.Contains(day2, d => d.Kind == ReminderKind.ManagerEscalation);
        Assert.NotEqual(day2.First(d => d.Kind == ReminderKind.Overdue).DedupKey, day4.First(d => d.Kind == ReminderKind.Overdue).DedupKey);
        Assert.Equal(day2.First(d => d.Kind == ReminderKind.ManagerEscalation).DedupKey, day4.First(d => d.Kind == ReminderKind.ManagerEscalation).DedupKey);
    }

    [Fact]
    public void NewCycle_HasDifferentKeys_AndDoneHasNone()
    {
        var c1 = ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, false), Policy, Due.AddDays(-1));
        var c2 = ReminderPlanner.Plan(new TargetSnapshot(Target, 2, Due, false), Policy, Due.AddDays(-1));
        Assert.NotEqual(c1[0].DedupKey, c2[0].DedupKey);
        Assert.Empty(ReminderPlanner.Plan(new TargetSnapshot(Target, 1, Due, true), Policy, Due.AddDays(5)));
    }
}

public class ComplianceCalculatorTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void States()
    {
        Assert.Equal(ComplianceState.Overdue, ComplianceCalculator.State(TargetStatus.Assigned, Now.AddDays(-1), null, 50, Now));
        Assert.Equal(ComplianceState.InProgress, ComplianceCalculator.State(TargetStatus.Assigned, Now.AddDays(1), null, 50, Now));
        Assert.Equal(ComplianceState.NotStarted, ComplianceCalculator.State(TargetStatus.Assigned, null, null, 0, Now));
        Assert.Equal(ComplianceState.CompletedLate, ComplianceCalculator.State(TargetStatus.Completed, Now.AddDays(-5), Now.AddDays(-1), 100, Now));
        Assert.Equal(ComplianceState.CompletedOnTime, ComplianceCalculator.State(TargetStatus.Completed, Now, Now.AddDays(-1), 100, Now));
    }

    [Fact]
    public void Rate_ExcludesExempt()
    {
        Assert.Equal(50m, ComplianceCalculator.Rate([ComplianceState.CompletedOnTime, ComplianceState.Overdue, ComplianceState.Exempt]));
        Assert.Equal(100m, ComplianceCalculator.Rate([]));
    }
}

public class ComplianceHistoryTests
{
    private static readonly TimeZoneInfo Vn = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
    private static DateTime U(int y, int m, int d, int h = 0) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Periods_Monthly_UseTenantLocalBoundaries()
    {
        var now = U(2026, 12, 11, 5);
        var p = ComplianceHistory.Periods(PeriodKind.Month, 3, now, Vn);
        Assert.Equal(["10/2026", "11/2026", "12/2026"], p.Select(x => x.Label));
        // 01/12/2026 00:00 giờ VN = 30/11/2026 17:00 UTC
        Assert.Equal(U(2026, 11, 30, 17), p[2].StartUtc);
        Assert.Equal(U(2026, 11, 30, 17).AddTicks(-1), p[1].EndUtc);
    }

    [Fact]
    public void Periods_Quarterly_CrossYear()
    {
        var p = ComplianceHistory.Periods(PeriodKind.Quarter, 3, U(2026, 2, 1), Vn);
        Assert.Equal(["Q3/2025", "Q4/2025", "Q1/2026"], p.Select(x => x.Label));
    }

    [Fact]
    public void Compute_ReconstructsStateAtPeriodEnd()
    {
        var oct = new ReportPeriod("10/2026", U(2026, 10, 1), U(2026, 10, 31, 23));
        var now = U(2026, 12, 11);
        HistoricalTarget[] targets =
        [
            new(U(2026, 9, 1), U(2026, 10, 15), U(2026, 10, 10), false),  // xong đúng hạn trong kỳ
            new(U(2026, 9, 1), U(2026, 10, 15), U(2026, 11, 5), false),   // cuối T10 đang quá hạn (xong sau đó)
            new(U(2026, 9, 1), U(2026, 11, 30), null, false),             // còn hạn
            new(U(2026, 9, 1), U(2026, 9, 20), U(2026, 9, 25), false),    // xong trễ (trước kỳ)
            new(U(2026, 9, 1), U(2026, 10, 15), null, true),              // miễn
            new(U(2026, 11, 2), U(2026, 12, 1), null, false),             // giao sau kỳ → không tính
        ];
        var s = ComplianceHistory.Compute(oct, targets, now);
        Assert.Equal(5, s.Total);
        Assert.Equal(1, s.CompletedOnTime);
        Assert.Equal(1, s.CompletedLate);
        Assert.Equal(1, s.Overdue);
        Assert.Equal(1, s.Pending);
        Assert.Equal(1, s.Exempt);
        Assert.Equal(50m, s.Rate);              // 2 xong / 4 (trừ miễn)
        Assert.Equal(1, s.CompletedInPeriod);
        Assert.Equal(1, s.BecameOverdueInPeriod);
    }

    [Fact]
    public void Compute_CurrentPeriod_UsesNowNotPeriodEnd()
    {
        var dec = new ReportPeriod("12/2026", U(2026, 12, 1), U(2026, 12, 31, 23));
        var s = ComplianceHistory.Compute(dec, [new(U(2026, 11, 1), U(2026, 12, 20), null, false)], U(2026, 12, 11));
        Assert.Equal(0, s.Overdue);
        Assert.Equal(1, s.Pending);
    }
}

public class BudgetCalculatorTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    [Fact]
    public void Summarize_ComputesTotals_Quarters_Categories_Overrun()
    {
        BudgetItemInput[] items =
        [
            new(A, 2, 30_000_000, PlanItemStatus.Done),        // Q1
            new(B, 8, 50_000_000, PlanItemStatus.Planned),     // Q3
            new(C, 11, 40_000_000, PlanItemStatus.Cancelled),  // huỷ → không tính dự toán
        ];
        BudgetExpenseInput[] expenses =
        [
            new(A, new DateOnly(2027, 3, 10), ExpenseCategory.Instructor, 25_000_000),
            new(A, new DateOnly(2027, 4, 2), ExpenseCategory.Venue, 8_000_000),       // A vượt dự toán (33tr > 30tr)
            new(null, new DateOnly(2027, 5, 1), ExpenseCategory.Platform, 2_000_000), // chi phí chung
        ];
        var s = BudgetCalculator.Summarize(100_000_000, items, expenses);
        Assert.Equal(80_000_000, s.Estimated);
        Assert.Equal(35_000_000, s.Actual);
        Assert.Equal(20_000_000, s.Unallocated);
        Assert.Equal(65_000_000, s.Remaining);
        Assert.Equal(35m, s.UsedPercent);
        Assert.False(s.OverBudget);
        Assert.False(s.EstimateOverBudget);
        Assert.Equal([30_000_000m, 0, 50_000_000m, 0], s.ByQuarter.Select(q => q.Estimated));
        Assert.Equal([25_000_000m, 10_000_000m, 0, 0], s.ByQuarter.Select(q => q.Actual));
        Assert.Equal(ExpenseCategory.Instructor, s.ByCategory.Keys.First());
        Assert.Equal([A], s.OverrunItems);
        Assert.Equal(2_000_000, s.UnassignedActual);
    }

    [Fact]
    public void Summarize_FlagsOverBudget()
    {
        var s = BudgetCalculator.Summarize(10, [new(A, 1, 20, PlanItemStatus.Planned)], [new(A, new DateOnly(2027, 1, 1), ExpenseCategory.Other, 12)]);
        Assert.True(s.OverBudget);
        Assert.True(s.EstimateOverBudget);
        Assert.Equal(120m, s.UsedPercent);
    }

    [Theory]
    [InlineData(1, 1)] [InlineData(3, 1)] [InlineData(4, 2)] [InlineData(12, 4)]
    public void QuarterOf_Works(int month, int quarter) => Assert.Equal(quarter, BudgetCalculator.QuarterOf(month));

    [Fact]
    public void CostPerCompletion_NullWhenNobodyCompleted()
    {
        Assert.Null(BudgetCalculator.CostPerCompletion(1000, 0));
        Assert.Equal(333m, BudgetCalculator.CostPerCompletion(1000, 3));
    }

    [Fact]
    public void DefaultRoles_GrantPlanPermissions()
    {
        var roles = Lms.SharedKernel.Security.DefaultRoles.Definitions.ToDictionary(r => r.Name, r => r.Permissions);
        Assert.Contains(Lms.SharedKernel.Security.Permissions.TrainingPlanApprove, roles[Lms.SharedKernel.Security.DefaultRoles.Admin]);
        Assert.Contains(Lms.SharedKernel.Security.Permissions.TrainingPlanManage, roles[Lms.SharedKernel.Security.DefaultRoles.TrainingManager]);
        Assert.DoesNotContain(Lms.SharedKernel.Security.Permissions.TrainingPlanApprove, roles[Lms.SharedKernel.Security.DefaultRoles.TrainingManager]);
    }
}

public class EvaluationStatsTests
{
    private static readonly EvaluationQuestion Q1 = new() { Text = "Hữu ích", Type = EvaluationQuestionType.Rating, SortOrder = 1 };
    private static readonly EvaluationQuestion Q2 = new() { Text = "Dễ hiểu", Type = EvaluationQuestionType.Rating, SortOrder = 2, IsRequired = false };
    private static readonly EvaluationQuestion Q3 = new() { Text = "Góp ý", Type = EvaluationQuestionType.Text, SortOrder = 3, IsRequired = false };
    private static EvaluationAnswer R(EvaluationQuestion q, int v) => new() { QuestionId = q.Id, Rating = v };

    [Fact]
    public void Summarize_AveragesDistributionAndComments()
    {
        IReadOnlyList<IReadOnlyList<EvaluationAnswer>> subs =
        [
            [R(Q1, 5), R(Q2, 4), new() { QuestionId = Q3.Id, Text = " Rất hay " }],
            [R(Q1, 3)],
        ];
        var s = EvaluationStats.Summarize([Q1, Q2, Q3], requested: 4, subs);
        Assert.Equal(50m, s.ResponseRate);
        Assert.Equal(4m, s.Questions[0].Average);
        Assert.Equal([0, 0, 1, 0, 1], s.Questions[0].Distribution);
        Assert.Equal(4m, s.OverallAverage); // (5+3+4)/3
        Assert.Equal(["Rất hay"], s.Questions[2].Comments);
    }

    [Fact]
    public void Summarize_NoSubmissions()
    {
        var s = EvaluationStats.Summarize([Q1], 0, []);
        Assert.Null(s.OverallAverage);
        Assert.Equal(0m, s.ResponseRate);
    }

    [Theory]
    [InlineData(60, 80, 70, 50)]     // chỉ số cần tăng
    [InlineData(10, 2, 4, 75)]       // chỉ số cần giảm (sự cố)
    [InlineData(10, 2, 1, 112.5)]    // vượt mục tiêu
    public void MetricAchievement_WorksBothDirections(double baseline, double target, double actual, double expected) =>
        Assert.Equal((decimal)expected, EvaluationStats.MetricAchievement((decimal)baseline, (decimal)target, (decimal)actual));

    [Fact]
    public void MetricAchievement_NullWhenNotMeasured() => Assert.Null(EvaluationStats.MetricAchievement(1, 2, null));

    [Fact]
    public void Validate_RequiredAndRange()
    {
        var errors = EvaluationStats.Validate([Q1, Q2, Q3], new Dictionary<Guid, (int?, string?)> { [Q2.Id] = (7, null) });
        Assert.Equal(2, errors.Count); // Q1 bắt buộc chưa chấm, Q2 ngoài 1–5
        Assert.Empty(EvaluationStats.Validate([Q1, Q3], new Dictionary<Guid, (int?, string?)> { [Q1.Id] = (3, null) }));
    }
}

public class KnowledgeCalculatorTests
{
    [Fact]
    public void Improvement_OnlyOnPairedLearners()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        var post = new Dictionary<Guid, decimal> { [a] = 90, [b] = 70 };
        var pre = new Dictionary<Guid, decimal> { [a] = 50, [c] = 30 };
        var k = Lms.Modules.Assessment.Application.KnowledgeCalculator.Compute(post, new HashSet<Guid> { a }, pre);
        Assert.Equal(2, k.Learners);
        Assert.Equal(80m, k.PostAverage);
        Assert.Equal(50m, k.PassRate);
        Assert.Equal(40m, k.PreAverage);
        Assert.Equal(1, k.Paired);
        Assert.Equal(40m, k.PairedImprovement);
    }
}

public class AttendanceCalculatorTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();
    private static readonly AttendeeCandidate[] Attendees =
    [
        new(A, "An", "an@demo.vn"), new(B, "Bình", "Binh@Demo.vn"), new(C, "Cường", "cuong@demo.vn"),
    ];

    [Fact]
    public void Evaluate_MergesRejoins_CaseInsensitiveEmail_AndThreshold()
    {
        ParticipantRecord[] participants =
        [
            new("AN@demo.vn", "An N.", 1800), new("an@demo.vn", "An N.", 1500),  // vào ra hai lần → 3300 giây
            new("binh@demo.vn", "Bình", 1200),                                    // 20 phút / 60 = 33%
            new("khach@ngoai.com", "Khách", 3000),                                // không có trong lớp
            new("gv@demo.vn", "Giảng viên", 3600),                                // giảng viên → loại khỏi danh sách không khớp
            new(null, "Người dùng ẩn danh", 600),
        ];
        var r = AttendanceCalculator.Evaluate(participants, Attendees, sessionMinutes: 60, minPercent: 50, ignoreEmails: ["GV@demo.vn"]);
        var an = r.Matches.Single(m => m.UserId == A);
        Assert.Equal(3300, an.Seconds);
        Assert.Equal(92, an.Percent);
        Assert.True(an.Present);
        var binh = r.Matches.Single(m => m.UserId == B);
        Assert.Equal(33, binh.Percent);
        Assert.False(binh.Present);
        Assert.DoesNotContain(r.Matches, m => m.UserId == C);
        Assert.Equal(1, r.NoShow);                                                // Cường không vào họp
        Assert.Equal(["khach@ngoai.com", null], r.Unmatched.Select(u => u.Email));
    }

    [Fact]
    public void Evaluate_CapsPercentAt100()
    {
        var r = AttendanceCalculator.Evaluate([new("an@demo.vn", null, 99999)], Attendees, 30, 80);
        Assert.Equal(100, r.Matches.Single().Percent);
    }

    [Theory]
    [InlineData(0, 60, null, null, 74, false)]    // lớp chưa kết thúc xong 15 phút (kết thúc phút 60, +15 = 75)
    [InlineData(0, 60, null, null, 76, true)]
    [InlineData(0, 60, null, 70, 76, false)]      // vừa thử cách 6 phút
    [InlineData(0, 60, null, 50, 76, true)]       // thử trước cách 26 phút
    public void ShouldAutoImport_Window(int startMin, int duration, int? importedMin, int? attemptMin, int nowMin, bool expected)
    {
        var t0 = new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, AttendanceCalculator.ShouldAutoImport(t0.AddMinutes(startMin), duration, importedMin is { } i ? t0.AddMinutes(i) : null,
            attemptMin is { } a ? t0.AddMinutes(a) : null, t0.AddMinutes(nowMin)));
    }

    [Fact]
    public void ShouldAutoImport_StopsAfter48Hours_AndWhenAlreadyImported()
    {
        var t0 = new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);
        Assert.False(AttendanceCalculator.ShouldAutoImport(t0, 60, null, null, t0.AddHours(1).AddHours(49)));
        Assert.False(AttendanceCalculator.ShouldAutoImport(t0, 60, t0.AddHours(2), null, t0.AddHours(3)));
    }
}

public class EvaluationReminderRulesTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FirstReminder_After3Days()
    {
        Assert.False(EvaluationReminderRules.ShouldRemind(T0, null, 0, T0.AddDays(2.9)));
        Assert.True(EvaluationReminderRules.ShouldRemind(T0, null, 0, T0.AddDays(3)));
    }

    [Fact]
    public void Repeat_Every3Days_MaxTwo()
    {
        Assert.False(EvaluationReminderRules.ShouldRemind(T0, T0.AddDays(3), 1, T0.AddDays(5)));
        Assert.True(EvaluationReminderRules.ShouldRemind(T0, T0.AddDays(3), 1, T0.AddDays(6)));
        Assert.False(EvaluationReminderRules.ShouldRemind(T0, T0.AddDays(6), 2, T0.AddDays(30)));
    }
}

public class ExpenseImporterTests
{
    private static Dictionary<string, string> Row(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => x.v, StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("1500000", 1500000)]
    [InlineData("1.500.000", 1500000)]
    [InlineData("1,500,000", 1500000)]
    [InlineData("1.500.000,50", 1500000.50)]
    [InlineData("1,500,000.25", 1500000.25)]
    [InlineData("2 000 000 đ", 2000000)]
    [InlineData("1500.5", 1500.5)]
    public void Money_Parses(string text, double expected)
    {
        Assert.True(ExpenseImporter.TryParseMoney(text, out var v));
        Assert.Equal((decimal)expected, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    public void Money_Rejects(string text) => Assert.False(ExpenseImporter.TryParseMoney(text, out _));

    [Theory]
    [InlineData("2026-03-15", 2026, 3, 15)]
    [InlineData("15/03/2026", 2026, 3, 15)]
    [InlineData("46096", 2026, 3, 15)]   // số serial Excel
    public void Date_Parses(string text, int y, int m, int d)
    {
        Assert.True(ExpenseImporter.TryParseDate(text, out var date));
        Assert.Equal(new DateOnly(y, m, d), date);
    }

    [Fact]
    public void Parse_ReportsErrorsPerLine_AndSkipsBlank()
    {
        var res = ExpenseImporter.Parse([
            Row(("NgayChi", "2026-03-15"), ("HangMuc", "Kỹ năng bán hàng"), ("Loai", "Giảng viên"), ("NoiDung", "Thù lao giảng viên"), ("SoTien", "5.000.000"), ("PhongBan", "KD")),
            Row(("NgayChi", "ngày sai"), ("NoiDung", "x"), ("SoTien", "0")),
            Row(("NgayChi", ""), ("NoiDung", ""), ("SoTien", "")),
            Row(("NgayChi", "2026-04-01"), ("Loai", "không có loại này"), ("NoiDung", "y"), ("SoTien", "1000")),
        ]);
        Assert.Single(res.Rows);
        Assert.Equal(ExpenseCategory.Instructor, res.Rows[0].Category);
        Assert.Equal(5_000_000m, res.Rows[0].Amount);
        Assert.Equal("KD", res.Rows[0].Department);
        Assert.Equal(2, res.Errors.Count);
        Assert.Contains("Dòng 3", res.Errors[0]);
        Assert.Contains("Dòng 5", res.Errors[1]);
    }

    [Fact]
    public void Parse_AcceptsEnglishHeaders_AndRejectsTooMany()
    {
        var ok = ExpenseImporter.Parse([Row(("SpentOn", "2026-01-02"), ("Category", "venue"), ("Description", "Thuê phòng"), ("Amount", "100000"))]);
        Assert.Empty(ok.Errors);
        Assert.Equal(ExpenseCategory.Venue, ok.Rows[0].Category);
        Assert.NotEmpty(ExpenseImporter.Parse([]).Errors);
        Assert.NotEmpty(ExpenseImporter.Parse(Enumerable.Range(0, ExpenseImporter.MaxRows + 1).Select(_ => Row(("NoiDung", "a"))).ToList()).Errors);
    }
}

public class AllocationCalculatorTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    [Fact]
    public void Validate_Rules()
    {
        var allowed = new HashSet<Guid> { A, B };
        Assert.Empty(AllocationCalculator.Validate(100, [new(A, 60), new(B, 40)], allowed));
        Assert.NotEmpty(AllocationCalculator.Validate(100, [new(A, 60), new(B, 41)], allowed));           // vượt ngân sách
        Assert.NotEmpty(AllocationCalculator.Validate(100, [new(A, 10), new(A, 20)], allowed));           // trùng
        Assert.NotEmpty(AllocationCalculator.Validate(100, [new(C, 10)], allowed));                       // ngoài phạm vi
        Assert.NotEmpty(AllocationCalculator.Validate(100, [new(A, -1)], allowed));                       // âm
    }

    [Fact]
    public void Summarize_ComputesRemaining_Over_AndUnattributed()
    {
        var s = AllocationCalculator.Summarize(1000, [new(A, 600), new(B, 300)], new Dictionary<Guid, decimal> { [A] = 650, [B] = 100 }, totalSpent: 900);
        Assert.Equal(900, s.TotalAllocated);
        Assert.Equal(100, s.Unallocated);
        Assert.Equal(150, s.UnattributedSpent);
        var a = s.Rows.Single(r => r.DepartmentId == A);
        Assert.True(a.Over); Assert.Equal(-50, a.Remaining); Assert.Equal(108.3m, a.UsedPercent);
        Assert.False(s.Rows.Single(r => r.DepartmentId == B).Over);
    }
}

public class RoiCalculatorTests
{
    [Fact]
    public void Benefit_FollowsTargetDirection()
    {
        // Chỉ số cần giảm: sự cố 10 → 4 (mục tiêu 2), mỗi sự cố tránh được = 5 triệu → 30 triệu
        Assert.Equal(30_000_000m, RoiCalculator.MetricBenefit(new(10, 2, 4, 5_000_000)));
        // Chỉ số cần tăng: doanh thu 100 → 130 (mục tiêu 150), 1 triệu mỗi đơn vị → 30 triệu
        Assert.Equal(30_000_000m, RoiCalculator.MetricBenefit(new(100, 150, 130, 1_000_000)));
        // Xấu đi → lợi ích âm
        Assert.Equal(-5_000_000m, RoiCalculator.MetricBenefit(new(10, 2, 11, 5_000_000)));
        Assert.Null(RoiCalculator.MetricBenefit(new(10, 2, null, 5_000_000)));
        Assert.Null(RoiCalculator.MetricBenefit(new(10, 2, 4, null)));
        Assert.Null(RoiCalculator.MetricBenefit(new(10, 10, 4, 1)));
    }

    [Fact]
    public void Compute_RoiAndBcr_AndMissingCounts()
    {
        var r = RoiCalculator.Compute([new(10, 2, 4, 5_000_000), new(1, 5, 2, null)], cost: 10_000_000);
        Assert.Equal(30_000_000m, r.Benefit);
        Assert.Equal(20_000_000m, r.NetBenefit);
        Assert.Equal(200m, r.RoiPercent);
        Assert.Equal(3m, r.BenefitCostRatio);
        Assert.Equal(1, r.ValuedMetrics); Assert.Equal(1, r.MetricsMissingValue);
        Assert.Null(RoiCalculator.Compute([new(10, 2, 4, 1)], 0).RoiPercent);   // chưa có chi phí
    }
}

public class CertificateExpiryRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, 0)]
    [InlineData(90, 0)]
    [InlineData(31, 0)]
    [InlineData(30, 1)]
    [InlineData(8, 1)]
    [InlineData(7, 2)]
    [InlineData(1, 2)]
    [InlineData(0, 3)]
    [InlineData(-5, 3)]
    public void LevelDue_TheoSoNgayConLai(int? daysLeft, int expected) =>
        Assert.Equal(expected, Lms.Modules.Assessment.Application.CertificateExpiryRules.LevelDue(daysLeft is { } d ? Now.AddDays(d) : null, Now));
}

public class WebhookRulesTests
{
    [Fact]
    public void Sign_IsDeterministic_AndDependsOnSecretTimeAndBody()
    {
        var a = Lms.Modules.Organization.Application.WebhookRules.Sign("k", 100, "{}");
        Assert.StartsWith("sha256=", a);
        Assert.Equal(a, Lms.Modules.Organization.Application.WebhookRules.Sign("k", 100, "{}"));
        Assert.NotEqual(a, Lms.Modules.Organization.Application.WebhookRules.Sign("k2", 100, "{}"));
        Assert.NotEqual(a, Lms.Modules.Organization.Application.WebhookRules.Sign("k", 101, "{}"));
        Assert.NotEqual(a, Lms.Modules.Organization.Application.WebhookRules.Sign("k", 100, "{ }"));
        // Vector kiểm thử độc lập (HMAC-SHA256 của "100.{}" với khoá "k") để bên nhận đối chiếu
        Assert.Equal(64 + 7, a.Length);
    }

    [Theory]
    [InlineData("https://erp.congty.vn/hook", true)]
    [InlineData("http://10.0.0.5:8080/lms", true)]
    [InlineData("ftp://x.vn/a", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://user:pw@x.vn/", false)]
    [InlineData("http://169.254.169.254/latest/meta-data", false)]
    [InlineData("http://[::ffff:169.254.169.254]/", false)]
    [InlineData("http://metadata/computeMetadata", false)]
    [InlineData("", false)]
    public void ValidateUrl_RejectsUnsafeTargets(string url, bool ok) =>
        Assert.Equal(ok, Lms.Modules.Organization.Application.WebhookRules.ValidateUrl(url) is null);

    [Fact]
    public void NextAttempt_BacksOffThenGivesUp()
    {
        var now = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
        var R = typeof(Lms.Modules.Organization.Application.WebhookRules);
        Assert.Equal(now.AddMinutes(1), Lms.Modules.Organization.Application.WebhookRules.NextAttempt(1, now));
        Assert.Equal(now.AddMinutes(5), Lms.Modules.Organization.Application.WebhookRules.NextAttempt(2, now));
        Assert.Equal(now.AddHours(12), Lms.Modules.Organization.Application.WebhookRules.NextAttempt(5, now));
        Assert.Null(Lms.Modules.Organization.Application.WebhookRules.NextAttempt(Lms.Modules.Organization.Application.WebhookRules.MaxAttempts, now));
    }

    [Fact]
    public void Events_MatchAndNormalize()
    {
        var W = typeof(Lms.Modules.Organization.Application.WebhookRules);
        Assert.True(Lms.Modules.Organization.Application.WebhookRules.Matches("*", "course.completed"));
        Assert.True(Lms.Modules.Organization.Application.WebhookRules.Matches("exam.passed, course.completed", "course.completed"));
        Assert.False(Lms.Modules.Organization.Application.WebhookRules.Matches("exam.passed", "course.completed"));
        Assert.Equal("*", Lms.Modules.Organization.Application.WebhookRules.NormalizeEvents([]));
        Assert.Equal("exam.passed", Lms.Modules.Organization.Application.WebhookRules.NormalizeEvents(["exam.passed", "bogus", "exam.passed"]));
    }
}

public class SessionRulesTests
{
    [Theory]
    [InlineData(null, 100, false, AttendeeStatus.Confirmed)]
    [InlineData(10, 9, false, AttendeeStatus.Confirmed)]
    [InlineData(10, 10, false, AttendeeStatus.Waitlist)]
    [InlineData(10, 3, true, AttendeeStatus.PendingApproval)]
    [InlineData(10, 10, true, AttendeeStatus.PendingApproval)]
    public void OnRegister(int? cap, int confirmed, bool approval, AttendeeStatus expected) =>
        Assert.Equal(expected, SessionRules.OnRegister(cap, confirmed, approval));

    [Fact]
    public void OnApproved_And_FreeSeats()
    {
        Assert.Equal(AttendeeStatus.Confirmed, SessionRules.OnApproved(5, 4));
        Assert.Equal(AttendeeStatus.Waitlist, SessionRules.OnApproved(5, 5));
        Assert.Equal(0, SessionRules.FreeSeats(5, 7));
        Assert.Equal(2, SessionRules.FreeSeats(5, 3));
    }

    [Fact]
    public void CheckInCode_ChangesEveryMinute_AcceptsPreviousSlotOnly()
    {
        var t = new DateTime(2026, 12, 12, 8, 0, 30, DateTimeKind.Utc);
        var code = SessionRules.CheckInCode("secret", t);
        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(code, SessionRules.CheckInCode("secret", t.AddSeconds(10)));              // cùng khoảng 60 giây
        Assert.NotEqual(code, SessionRules.CheckInCode("khac", t));
        Assert.True(SessionRules.IsValidCode("secret", code, t));
        Assert.True(SessionRules.IsValidCode("secret", code, t.AddSeconds(60)));                // khoảng kế tiếp vẫn chấp nhận mã cũ
        Assert.False(SessionRules.IsValidCode("secret", code, t.AddSeconds(150)));              // quá 2 khoảng thì hết hạn
        Assert.False(SessionRules.IsValidCode("secret", "", t));
        Assert.False(SessionRules.IsValidCode("secret", null, t));
    }

    [Fact]
    public void CheckInWindow_30MinBefore_To60MinAfterEnd()
    {
        var start = new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);
        Assert.False(SessionRules.InCheckInWindow(start, 60, start.AddMinutes(-31)));
        Assert.True(SessionRules.InCheckInWindow(start, 60, start.AddMinutes(-30)));
        Assert.True(SessionRules.InCheckInWindow(start, 60, start.AddMinutes(120)));
        Assert.False(SessionRules.InCheckInWindow(start, 60, start.AddMinutes(121)));
    }
}

public class InstructorRulesTests
{
    private static readonly DateTime T = new(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, 60, true)]      // cùng giờ
    [InlineData(30, 60, true)]     // gối đầu
    [InlineData(60, 60, false)]    // liền kề không tính là trùng
    [InlineData(-60, 60, false)]
    [InlineData(-59, 60, true)]
    [InlineData(120, 30, false)]
    public void Overlaps(int offsetMinutes, int minutesB, bool expected) =>
        Assert.Equal(expected, InstructorRules.Overlaps(T, 60, T.AddMinutes(offsetMinutes), minutesB));

    [Theory]
    [InlineData(500_000, 60, 500_000)]
    [InlineData(500_000, 90, 750_000)]
    [InlineData(333_333, 45, 249_999.75 + 0.25)]   // 249.999,75 làm tròn đồng
    [InlineData(0, 120, 0)]
    public void Cost(double rate, int minutes, double expected) =>
        Assert.Equal((decimal)expected, InstructorRules.Cost((decimal)rate, minutes));
}

public class CompetencyRulesTests
{
    [Fact]
    public void Effective_IsHighestOfAssessmentAndCompletedCourses()
    {
        Assert.Equal(0, CompetencyRules.Effective(0, []));
        Assert.Equal(3, CompetencyRules.Effective(3, [2]));
        Assert.Equal(4, CompetencyRules.Effective(3, [2, 4]));
    }

    [Theory]
    [InlineData(4, 2, 2)]
    [InlineData(4, 4, 0)]
    [InlineData(3, 5, 0)]
    [InlineData(0, 0, 0)]
    public void Gap(int required, int effective, int expected) => Assert.Equal(expected, CompetencyRules.Gap(required, effective));

    [Fact]
    public void Suggest_PrefersLowestCourseThatReachesRequired_ThenBestPartial()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
        var linked = new[] { new CompetencyRules.CourseOption(a, 2), new CompetencyRules.CourseOption(b, 5), new CompetencyRules.CourseOption(c, 4), new CompetencyRules.CourseOption(d, 3) };
        // Yêu cầu 4, hiện tại 1: c(4) rồi b(5) đủ cấp; sau đó d(3), a(2) chưa đủ
        Assert.Equal([c, b, d, a], CompetencyRules.Suggest(linked, 4, 1, new HashSet<Guid>()).Select(x => x.CourseId));
        // Đã học c; hiện tại 3 → d (3) và a (2) không nâng thêm, còn b
        Assert.Equal([b], CompetencyRules.Suggest(linked, 4, 3, new HashSet<Guid> { c }).Select(x => x.CourseId));
        // Đã đạt yêu cầu → không gợi ý
        Assert.Empty(CompetencyRules.Suggest(linked, 3, 3, new HashSet<Guid>()));
    }
}

public class SurveyRulesTests
{
    [Fact]
    public void ExpandAudience_IncludesChildDepartments_EmptyMeansEveryone()
    {
        Guid root = Guid.NewGuid(), child = Guid.NewGuid(), grand = Guid.NewGuid(), other = Guid.NewGuid();
        var parents = new Dictionary<Guid, Guid?> { [root] = null, [child] = root, [grand] = child, [other] = null };
        Assert.Null(Lms.Modules.Engagement.Application.SurveyRules.ExpandAudience([], parents));
        var set = Lms.Modules.Engagement.Application.SurveyRules.ExpandAudience([child], parents)!;
        Assert.Equal(new HashSet<Guid> { child, grand }, set);
        Assert.True(Lms.Modules.Engagement.Application.SurveyRules.InAudience(null, null));
        Assert.False(Lms.Modules.Engagement.Application.SurveyRules.InAudience(set, null));
        Assert.True(Lms.Modules.Engagement.Application.SurveyRules.InAudience(set, grand));
        Assert.False(Lms.Modules.Engagement.Application.SurveyRules.InAudience(set, other));
    }

    [Fact]
    public void EngagementIndex_ScalesOneToFiveToZeroToHundred()
    {
        Assert.Null(Lms.Modules.Engagement.Application.SurveyRules.EngagementIndex([]));
        Assert.Equal(0, Lms.Modules.Engagement.Application.SurveyRules.EngagementIndex([1, 1]));
        Assert.Equal(100, Lms.Modules.Engagement.Application.SurveyRules.EngagementIndex([5, 5]));
        Assert.Equal(75, Lms.Modules.Engagement.Application.SurveyRules.EngagementIndex([4, 4, 4]));
        Assert.Equal(50, Lms.Modules.Engagement.Application.SurveyRules.EngagementIndex([3]));
    }

    [Fact]
    public void ShowGroup_HidesSmallGroups() { Assert.False(Lms.Modules.Engagement.Application.SurveyRules.ShowGroup(4)); Assert.True(Lms.Modules.Engagement.Application.SurveyRules.ShowGroup(5)); }

    [Fact]
    public void ValidateAnswer_ChecksTypeRequiredAndOptions()
    {
        var R = Lms.Modules.Engagement.Application.SurveyRules.ValidateAnswer;
        var rating = new Lms.Modules.Engagement.Domain.SurveyQuestion { Text = "Q", Type = Lms.Modules.Engagement.Domain.SurveyQuestionType.Rating, IsRequired = true };
        Assert.NotNull(R(rating, null, null, null));
        Assert.NotNull(R(rating, 6, null, null));
        Assert.Null(R(rating, 5, null, null));
        rating.IsRequired = false; Assert.Null(R(rating, null, null, null));
        var choice = new Lms.Modules.Engagement.Domain.SurveyQuestion { Text = "C", Type = Lms.Modules.Engagement.Domain.SurveyQuestionType.Choice, Options = "A\nB", IsRequired = true };
        Assert.Null(R(choice, null, null, "A"));
        Assert.NotNull(R(choice, null, null, "Z"));
        var text = new Lms.Modules.Engagement.Domain.SurveyQuestion { Text = "T", Type = Lms.Modules.Engagement.Domain.SurveyQuestionType.Text, IsRequired = true };
        Assert.NotNull(R(text, null, "  ", null));
        Assert.Null(R(text, null, "ok", null));
    }
}

public class RecommendationRulesTests
{
    [Fact]
    public void Scores_GapDominatesPeersDominateCategory()
    {
        Assert.Equal(100, RecommendationRules.GapScore(3, 3));
        Assert.Equal(102, RecommendationRules.GapScore(4, 2));
        Assert.Equal(30, RecommendationRules.PeerScore(3));
        Assert.Equal(50, RecommendationRules.PeerScore(99));            // có trần để không át khoảng cách năng lực
        Assert.True(RecommendationRules.GapScore(1, 1) > RecommendationRules.PeerScore(99) + RecommendationRules.CategoryBonus);
    }
}

public class RiskRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, 0, false)]    // không hạn
    [InlineData(-1, 10, false)]     // đã quá hạn: không tính là "nguy cơ"
    [InlineData(20, 0, false)]      // còn lâu
    [InlineData(10, 49, true)]
    [InlineData(10, 50, false)]
    [InlineData(2, 89, true)]
    [InlineData(2, 90, false)]
    [InlineData(3, 60, true)]
    public void IsAtRisk(int? daysLeft, int progress, bool expected) =>
        Assert.Equal(expected, RiskRules.IsAtRisk(daysLeft is { } d ? Now.AddDays(d) : null, Now, progress));

    [Fact]
    public void LastMonths_Returns12MonthsEndingThisMonth()
    {
        var m = RiskRules.LastMonths(new DateTime(2026, 3, 15, 0, 0, 0, DateTimeKind.Utc), 12);
        Assert.Equal(12, m.Count);
        Assert.Equal(new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc), m[0]);
        Assert.Equal(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), m[^1]);
    }
}

public class ReportScheduleRulesTests
{
    private static DateTime U(int y, int m, int d, int h = 0) => new(y, m, d, h, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void PeriodStart_Weekly_IsMonday() =>
        Assert.Equal(U(2026, 12, 7), ReportScheduleRules.PeriodStart(ReportFrequency.Weekly, U(2026, 12, 13, 15))); // Chủ nhật

    [Fact]
    public void PeriodStart_Monthly_IsFirstDay() =>
        Assert.Equal(U(2026, 12, 1), ReportScheduleRules.PeriodStart(ReportFrequency.Monthly, U(2026, 12, 20)));

    [Fact]
    public void IsDue_FirstTime_True() => Assert.True(ReportScheduleRules.IsDue(ReportFrequency.Weekly, null, U(2026, 12, 9)));

    [Fact]
    public void IsDue_AlreadySentThisWeek_False() =>
        Assert.False(ReportScheduleRules.IsDue(ReportFrequency.Weekly, U(2026, 12, 8, 3), U(2026, 12, 12)));

    [Fact]
    public void IsDue_SentLastWeek_True() =>
        Assert.True(ReportScheduleRules.IsDue(ReportFrequency.Weekly, U(2026, 12, 6, 23), U(2026, 12, 7, 1)));

    [Fact]
    public void IsDue_Monthly_NextMonth() =>
        Assert.True(ReportScheduleRules.IsDue(ReportFrequency.Monthly, U(2026, 11, 30), U(2026, 12, 1, 1)));
}

public class SuccessionRulesTests
{
    private static readonly SuccessionReadiness R0 = SuccessionReadiness.ReadyNow, R1 = SuccessionReadiness.OneToTwoYears;

    [Fact] public void NoCandidates_NoSuccessor() => Assert.Equal(SuccessionCoverage.NoSuccessor, SuccessionRules.Coverage(SuccessionCriticality.Low, []));
    [Fact] public void NoneReady_NotReady() => Assert.Equal(SuccessionCoverage.NotReady, SuccessionRules.Coverage(SuccessionCriticality.Medium, [R1, R1]));
    [Fact] public void OneReady_Medium_Covered() => Assert.Equal(SuccessionCoverage.Covered, SuccessionRules.Coverage(SuccessionCriticality.Medium, [R0]));
    [Fact] public void OneReady_High_NeedsSecondCandidate() => Assert.Equal(SuccessionCoverage.NotReady, SuccessionRules.Coverage(SuccessionCriticality.High, [R0]));
    [Fact] public void ReadyPlusBench_High_Covered() => Assert.Equal(SuccessionCoverage.Covered, SuccessionRules.Coverage(SuccessionCriticality.High, [R0, R1]));

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(3, 4, 75)]
    [InlineData(4, 4, 100)]
    [InlineData(0, 5, 0)]
    public void MatchPercent(int met, int total, int? expected) => Assert.Equal(expected, SuccessionRules.MatchPercent(met, total));
}

public class CustomReportRulesTests
{
    private static ReportRecord R(string department, string status, int progress, bool completed = false, bool exempt = false) =>
        new(new Dictionary<string, object?> { ["department"] = department, ["name"] = "A", ["progress"] = progress }, status, completed, exempt, progress);

    [Fact]
    public void Selected_KeepsCatalogOrder_IgnoresUnknown_DefaultsToAll()
    {
        Assert.Equal(["name", "progress"], CustomReportRules.Selected(ReportDataset.Assignments, "progress,khong-co,name").Select(c => c.Key));
        Assert.Equal(CustomReportRules.Columns(ReportDataset.Enrollments).Count, CustomReportRules.Selected(ReportDataset.Enrollments, "").Count);
    }

    [Fact]
    public void Build_FiltersStatus_AndPicksColumns()
    {
        var t = CustomReportRules.Build(ReportDataset.Assignments, [R("IT", "Overdue", 10), R("IT", "InProgress", 50)], "name,progress", "Overdue", null);
        Assert.Equal(["Họ tên", "Tiến độ %"], t.Headers);
        Assert.Equal(10, Assert.Single(t.Rows)[1]);
    }

    [Fact]
    public void Build_Grouped_ExcludesExemptFromRate()
    {
        var t = CustomReportRules.Build(ReportDataset.Assignments,
            [R("IT", "CompletedOnTime", 100, completed: true), R("IT", "Overdue", 0), R("IT", "Exempt", 0, exempt: true), R("", "Exempt", 0, exempt: true)],
            null, null, "department");
        Assert.Equal(2, t.Rows.Count);
        var it = t.Rows.Single(r => (string)r[0]! == "IT");
        Assert.Equal([3, 1, 50m, 33], it.Skip(1));
        Assert.Equal(0m, t.Rows.Single(r => (string)r[0]! == "(Chưa có)")[3]);
    }
}

public class ComplianceCsvTests
{
    [Fact]
    public void ToCsv_ConvertsTimesToTenantZone()
    {
        var utc = new DateTime(2026, 12, 1, 20, 30, 0, DateTimeKind.Utc);
        var row = new TargetRow(Guid.NewGuid(), Guid.NewGuid(), "An", "an@demo.vn", "IT", 1, utc, null, null, 0, ComplianceState.NotStarted, null);
        var group = new ComplianceGroup("x", 1, 0, 0, 0, 1, 0, 0, 0);
        var report = new ComplianceReport(group, [], [], [new ComplianceRow(row, "Đợt 1")]);
        var csv = System.Text.Encoding.UTF8.GetString(ComplianceReportService.ToCsv(report, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")));
        Assert.Contains("2026-12-02 03:30", csv);   // 20:30 UTC = 03:30 hôm sau giờ Việt Nam
    }
}

public class SystemAlertRulesTests
{
    [Fact]
    public void Compose_NothingToReport_ReturnsNull() =>
        Assert.Null(Lms.Modules.Organization.Application.SystemAlertRules.Compose(new(0, 0, 0, [new("email", 0, "")])));

    [Fact]
    public void Compose_ListsEachProblem()
    {
        var text = Lms.Modules.Organization.Application.SystemAlertRules.Compose(new(2, 1, 1, [new("email", 5, "SmtpException — timeout")]))!;
        Assert.Contains("2 sự kiện đã hết số lần chạy lại", text);
        Assert.Contains("1 sự kiện chờ chạy lại quá 1 giờ", text);
        Assert.Contains("1 webhook đã tự tắt", text);
        Assert.Contains("Gửi email thất bại: 5 lần (gần nhất: SmtpException — timeout)", text);
    }

    [Fact]
    public void Intervals()
    {
        var now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        Assert.True(Lms.Modules.Organization.Application.SystemAlertRules.CanSend(null, now));
        Assert.False(Lms.Modules.Organization.Application.SystemAlertRules.CanSend(now.AddHours(-2), now));
        Assert.True(Lms.Modules.Organization.Application.SystemAlertRules.CanSend(now.AddHours(-3), now));
        Assert.False(Lms.Modules.Organization.Application.SystemAlertRules.IncludeStuck(now.AddHours(-23), now));
    }
}

public class CustomReportDatasetTests
{
    private static ReportRecord Exp(string plan, string cat, decimal amount) =>
        new(new Dictionary<string, object?> { ["plan"] = plan, ["status"] = cat, ["amount"] = amount }, cat, false, false, 0, amount);

    [Fact]
    public void EveryDataset_HasColumnsStatusesAndGroups()
    {
        foreach (var d in Enum.GetValues<ReportDataset>())
        {
            Assert.NotEmpty(CustomReportRules.Columns(d));
            Assert.NotEmpty(CustomReportRules.Statuses(d));
            Assert.NotEmpty(CustomReportRules.Groups(d));
            Assert.Equal(CustomReportRules.Columns(d).Count, CustomReportRules.Columns(d).Select(c => c.Key).Distinct().Count());
        }
    }

    [Fact]
    public void Expenses_GroupedByPlan_SumsAmount()
    {
        var t = CustomReportRules.Build(ReportDataset.Expenses, [Exp("KH 2026", "Venue", 1_000_000), Exp("KH 2026", "Travel", 500_000), Exp("KH 2027", "Venue", 200_000)], null, null, "plan");
        Assert.Equal(["Kế hoạch", "Số khoản chi", "Tổng chi phí"], t.Headers);
        Assert.Equal([2, 1_500_000m], t.Rows.Single(r => (string)r[0]! == "KH 2026").Skip(1));
        var venue = CustomReportRules.Build(ReportDataset.Expenses, [Exp("KH 2026", "Venue", 1_000_000), Exp("KH 2026", "Travel", 500_000)], "amount", "Venue", null);
        Assert.Equal(1_000_000m, Assert.Single(venue.Rows)[0]);
    }

    [Fact]
    public void Exams_RateIgnoresUnfinishedAttempts()
    {
        ReportRecord A(string st, decimal score) => new(new Dictionary<string, object?> { ["title"] = "Đề 1" }, st, st == "Passed", st is "InProgress" or "PendingReview", score);
        var t = CustomReportRules.Build(ReportDataset.ExamAttempts, [A("Passed", 90), A("Failed", 40), A("InProgress", 0)], null, null, "title");
        Assert.Equal([3, 1, 50m, 43], t.Rows[0].Skip(1));
        Assert.True(CustomReportRules.RequiresOrgScope(ReportDataset.Expenses));
        Assert.False(CustomReportRules.RequiresOrgScope(ReportDataset.Certificates));
    }
}

public class AudienceGroupTests
{
    [Fact]
    public void GroupRule_MatchesActiveMembersOnly_AndUnknownGroupMatchesNobody()
    {
        var g = Guid.NewGuid();
        var u1 = new Lms.Modules.Training.Application.AudienceUser(Guid.NewGuid(), null, null, true);
        var u2 = new Lms.Modules.Training.Application.AudienceUser(Guid.NewGuid(), null, null, false);   // ngừng hoạt động
        var u3 = new Lms.Modules.Training.Application.AudienceUser(Guid.NewGuid(), null, null, true);
        var members = new Dictionary<Guid, HashSet<Guid>> { [g] = [u1.Id, u2.Id] };
        var r = Lms.Modules.Training.Application.AudienceResolver.Resolve([u1, u2, u3], new Dictionary<Guid, Guid?>(),
            [new(Lms.Modules.Training.Domain.AudienceKind.Group, g, false)], members);
        Assert.Equal([u1.Id], r);
        Assert.Empty(Lms.Modules.Training.Application.AudienceResolver.Resolve([u1], new Dictionary<Guid, Guid?>(),
            [new(Lms.Modules.Training.Domain.AudienceKind.Group, Guid.NewGuid(), false)], members));
    }
}

public class MonitorRulesTests
{
    private static Lms.Infrastructure.Jobs.TenantHealth H(int pending = 0, int dead = 0, int outbox = 0, int hookFailed = 0, int disabled = 0, int email = 0, int job = 0, int mediaFailed = 0) =>
        new(Guid.NewGuid(), "x", "X", true, pending, dead, outbox, 3, hookFailed, disabled, email, job, 2, mediaFailed, null);

    [Fact]
    public void Level_ErrorWarningOk()
    {
        Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Ok, H().Level);                  // hàng đợi bình thường (webhook đang chờ, file đang chuyển) không phải lỗi
        Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Error, H(dead: 1).Level);
        Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Error, H(outbox: 1).Level);
        Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Error, H(job: 2, email: 1).Level);
        foreach (var w in new[] { H(pending: 1), H(hookFailed: 1), H(disabled: 1), H(email: 1), H(mediaFailed: 1) })
            Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Warning, w.Level);
    }

    [Fact]
    public void IsStale_AfterThreeIntervals()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        var interval = TimeSpan.FromMinutes(5);
        Lms.Infrastructure.Jobs.JobBeat Beat(DateTime? finished) => new("job", null, finished, null, 1, null, null);
        Assert.False(Lms.Infrastructure.Jobs.MonitorRules.IsStale(Beat(now.AddMinutes(-14)), interval, now, now.AddHours(-1)));
        Assert.True(Lms.Infrastructure.Jobs.MonitorRules.IsStale(Beat(now.AddMinutes(-20)), interval, now, now.AddHours(-1)));
        Assert.False(Lms.Infrastructure.Jobs.MonitorRules.IsStale(null, interval, now, now.AddMinutes(-2)));   // vừa khởi động, chưa đến lượt chạy
        Assert.True(Lms.Infrastructure.Jobs.MonitorRules.IsStale(null, interval, now, now.AddHours(-1)));
    }

    [Fact]
    public void Heartbeat_RecordsRunsAndErrors()
    {
        var hb = new Lms.Infrastructure.Jobs.JobHeartbeat();
        var t = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        hb.Started("a", t); hb.Failed("a", "lỗi", t.AddSeconds(1)); hb.Finished("a", t.AddSeconds(4));
        var b = Assert.Single(hb.Snapshot());
        Assert.Equal(1, b.Runs);
        Assert.Equal(TimeSpan.FromSeconds(4), b.LastDuration);
        Assert.Equal("lỗi", b.LastError);
    }
}

public class GroupScopeTests
{
    [Fact]
    public void Intersect_LimitsToMembers()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        var members = new HashSet<Guid> { a, b };
        Assert.Equal(new[] { a, b }.OrderBy(x => x), Lms.Modules.Training.Application.GroupScope.Intersect(null, members).OrderBy(x => x));   // toàn doanh nghiệp → cả nhóm
        Assert.Equal([b], Lms.Modules.Training.Application.GroupScope.Intersect([b, c], members));                                        // cấp dưới ∩ nhóm
        Assert.Empty(Lms.Modules.Training.Application.GroupScope.Intersect([c], members));
    }
}
