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
        var due = DueDateCalculator.Compute(DueMode.DaysAfterAssigned, null, 30, assigned);
        Assert.Equal(new DateTime(2026, 12, 1, 23, 59, 59, DateTimeKind.Utc), due!.Value.AddTicks(-(due.Value.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Null(DueDateCalculator.Compute(DueMode.None, null, 30, assigned));
    }

    [Fact]
    public void Recurrence_RenewsThirtyDaysBeforeExpiry()
    {
        var completed = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        Assert.False(RecurrencePolicy.ShouldRenew(completed, 12, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.True(RecurrencePolicy.ShouldRenew(completed, 12, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)));
        Assert.False(RecurrencePolicy.ShouldRenew(completed, null, DateTime.UtcNow.AddYears(5)));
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
