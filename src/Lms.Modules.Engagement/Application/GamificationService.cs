using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

public sealed record LeaderboardRow(int Rank, Guid UserId, string FullName, string? Department, int Points, int Badges);
public sealed record MyGamification(int Points, int? Rank, IReadOnlyList<(Badge Badge, DateTime AwardedAt)> Badges, int MonthPoints);

/// <summary>Điểm thưởng và huy hiệu. Điểm ghi theo sổ cái (PointTransaction) có khoá chống cộng trùng.</summary>
public sealed class GamificationService(DbContext db, IClock clock, ITenantSettings settings, UserDirectory directory, INotificationService notifications)
{
    public async Task<bool> IsEnabledAsync(CancellationToken ct = default) => await settings.GetIntAsync(SettingKeys.GamificationEnabled, 1, ct) == 1;

    public async Task AwardAsync(Guid userId, int points, PointReason reason, Guid refId, string? note = null, CancellationToken ct = default)
    {
        if (points == 0 || !await IsEnabledAsync(ct)) return;
        if (await db.Set<PointTransaction>().AnyAsync(p => p.UserId == userId && p.Reason == reason && p.RefId == refId, ct)) return;
        db.Add(new PointTransaction { UserId = userId, Points = points, Reason = reason, RefId = refId, Note = note });
        await db.SaveChangesAsync(ct);
        await EvaluateBadgesAsync(userId, ct);
    }

    public async Task EvaluateBadgesAsync(Guid userId, CancellationToken ct = default)
    {
        var tx = await db.Set<PointTransaction>().Where(p => p.UserId == userId).GroupBy(p => p.Reason)
            .Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(p => p.Points) }).ToListAsync(ct);
        var stats = new LearnerStats(
            tx.FirstOrDefault(t => t.Key == PointReason.CourseCompleted)?.Count ?? 0, tx.Sum(t => t.Sum),
            tx.FirstOrDefault(t => t.Key == PointReason.PerfectScore)?.Count ?? 0, tx.FirstOrDefault(t => t.Key == PointReason.PathCompleted)?.Count ?? 0);
        var badges = await db.Set<Badge>().Where(b => b.IsActive).ToListAsync(ct);
        var owned = (await db.Set<UserBadge>().Where(u => u.UserId == userId).Select(u => u.BadgeId).ToListAsync(ct)).ToHashSet();
        var newBadges = BadgeEvaluator.Eligible(badges, stats, owned);
        foreach (var id in newBadges) db.Add(new UserBadge { UserId = userId, BadgeId = id, AwardedAt = clock.UtcNow });
        await db.SaveChangesAsync(ct);
        foreach (var b in badges.Where(b => newBadges.Contains(b.Id)))
            await notifications.NotifyAsync(userId, "Bạn nhận được huy hiệu mới", $"Huy hiệu \"{b.Name}\": {b.Description}", "/Learn/Leaderboard", false, ct);
    }

    public async Task<List<LeaderboardRow>> LeaderboardAsync(bool thisMonth, Guid? departmentId, int top = 50, CancellationToken ct = default)
    {
        var q = db.Set<PointTransaction>().AsQueryable();
        if (thisMonth)
        {
            var now = clock.UtcNow;
            var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            q = q.Where(p => p.CreatedAt >= start);
        }
        var sums = await q.GroupBy(p => p.UserId).Select(g => new { UserId = g.Key, Points = g.Sum(p => p.Points) })
            .OrderByDescending(x => x.Points).Take(500).ToListAsync(ct);
        var users = (await directory.GetManyAsync(sums.Select(s => s.UserId), ct)).Where(u => u.IsActive).ToDictionary(u => u.Id);
        var badgeCounts = await db.Set<UserBadge>().GroupBy(b => b.UserId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
        return sums.Where(s => users.ContainsKey(s.UserId) && (departmentId is null || users[s.UserId].DepartmentId == departmentId))
            .Take(top).Select((s, i) => new LeaderboardRow(i + 1, s.UserId, users[s.UserId].FullName, users[s.UserId].DepartmentName, s.Points, badgeCounts.GetValueOrDefault(s.UserId)))
            .ToList();
    }

    public async Task<MyGamification> MineAsync(Guid userId, CancellationToken ct = default)
    {
        var points = await db.Set<PointTransaction>().Where(p => p.UserId == userId).SumAsync(p => p.Points, ct);
        var now = clock.UtcNow;
        var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var month = await db.Set<PointTransaction>().Where(p => p.UserId == userId && p.CreatedAt >= start).SumAsync(p => p.Points, ct);
        int? rank = null;
        if (points > 0)
        {
            var totals = await db.Set<PointTransaction>().GroupBy(p => p.UserId).Select(g => g.Sum(p => p.Points)).ToListAsync(ct);
            rank = totals.Count(s => s > points) + 1;
        }
        var badges = await (from ub in db.Set<UserBadge>() join b in db.Set<Badge>() on ub.BadgeId equals b.Id
                            where ub.UserId == userId orderby ub.AwardedAt descending select new { b, ub.AwardedAt }).ToListAsync(ct);
        return new MyGamification(points, rank, badges.Select(x => (x.b, x.AwardedAt)).ToList(), month);
    }

    public Task<List<Badge>> BadgesAsync(CancellationToken ct = default) => db.Set<Badge>().AsNoTracking().OrderBy(b => b.Rule).ThenBy(b => b.Threshold).ToListAsync(ct);

    public async Task SaveBadgeAsync(Guid? id, string name, string? description, string icon, string color, BadgeRule rule, int threshold, bool isActive, CancellationToken ct = default)
    {
        new Guard().NotEmpty(name, "Name", "Tên huy hiệu").Require(threshold >= 1, "Threshold", "Ngưỡng phải ≥ 1.")
            .Require(System.Text.RegularExpressions.Regex.IsMatch(icon ?? "", "^[a-z0-9-]{1,50}$"), "Icon", "Tên biểu tượng chỉ gồm chữ thường, số, gạch ngang.")
            .ThrowIfInvalid();
        var b = id is { } e ? await db.Set<Badge>().FirstOrDefaultAsync(x => x.Id == e, ct) ?? throw new NotFoundException("huy hiệu") : new Badge();
        b.Name = name.Trim(); b.Description = description; b.Icon = icon!; b.Color = color; b.Rule = rule; b.Threshold = threshold; b.IsActive = isActive;
        if (id is null) db.Add(b);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteBadgeAsync(Guid id, CancellationToken ct = default)
    {
        var b = await db.Set<Badge>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("huy hiệu");
        db.Remove(b);
        await db.SaveChangesAsync(ct);
    }

    public static IEnumerable<Badge> DefaultBadges() =>
    [
        new() { Name = "Khởi đầu", Description = "Hoàn thành khoá học đầu tiên", Icon = "flag", Color = "#2f9e44", Rule = BadgeRule.FirstCourse, Threshold = 1 },
        new() { Name = "Chăm chỉ", Description = "Hoàn thành 5 khoá học", Icon = "fire", Color = "#e8590c", Rule = BadgeRule.CoursesCompleted, Threshold = 5 },
        new() { Name = "Chuyên gia", Description = "Hoàn thành 20 khoá học", Icon = "mortarboard", Color = "#1971c2", Rule = BadgeRule.CoursesCompleted, Threshold = 20 },
        new() { Name = "Điểm tuyệt đối", Description = "Đạt 100% một bài thi", Icon = "bullseye", Color = "#c2255c", Rule = BadgeRule.PerfectExams, Threshold = 1 },
        new() { Name = "1000 điểm", Description = "Tích luỹ 1000 điểm", Icon = "trophy", Color = "#f59f00", Rule = BadgeRule.PointsReached, Threshold = 1000 },
        new() { Name = "Hoàn thành lộ trình", Description = "Hoàn thành một lộ trình đào tạo", Icon = "signpost-split", Color = "#7048e8", Rule = BadgeRule.PathsCompleted, Threshold = 1 },
    ];
}

internal sealed class GamificationHandlers(GamificationService game, ITenantSettings settings, INotificationService notifications)
    : IEventHandler<LessonCompleted>, IEventHandler<CourseCompleted>, IEventHandler<ExamPassed>, IEventHandler<LearningPathCompleted>
{
    public async Task HandleAsync(LessonCompleted e, CancellationToken ct) =>
        await game.AwardAsync(e.UserId, await settings.GetIntAsync(SettingKeys.PointsLesson, 10, ct), PointReason.LessonCompleted, e.LessonId, null, ct);

    public async Task HandleAsync(CourseCompleted e, CancellationToken ct)
    {
        await game.AwardAsync(e.UserId, await settings.GetIntAsync(SettingKeys.PointsCourse, 100, ct), PointReason.CourseCompleted, e.CompletionId, null, ct);
        await notifications.NotifyAsync(e.UserId, "Chúc mừng bạn đã hoàn thành khoá học", "Xem chứng chỉ và bảng điểm trong mục Học tập của tôi.", "/Learn/MyLearning?tab=transcript", false, ct);
    }

    public async Task HandleAsync(ExamPassed e, CancellationToken ct)
    {
        await game.AwardAsync(e.UserId, await settings.GetIntAsync(SettingKeys.PointsExamPass, 50, ct), PointReason.ExamPassed, e.ExamId, null, ct);
        if (e.Perfect) await game.AwardAsync(e.UserId, await settings.GetIntAsync(SettingKeys.PointsPerfectBonus, 50, ct), PointReason.PerfectScore, e.ExamId, null, ct);
    }

    public async Task HandleAsync(LearningPathCompleted e, CancellationToken ct) =>
        await game.AwardAsync(e.UserId, await settings.GetIntAsync(SettingKeys.PointsPath, 200, ct), PointReason.PathCompleted, e.PathEnrollmentId, null, ct);
}
