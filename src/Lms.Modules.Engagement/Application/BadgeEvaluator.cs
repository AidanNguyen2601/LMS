using Lms.Modules.Engagement.Domain;

namespace Lms.Modules.Engagement.Application;

public sealed record LearnerStats(int CoursesCompleted, int Points, int PerfectExams, int PathsCompleted);

/// <summary>Xét huy hiệu đủ điều kiện mà học viên chưa có. Thuần C#.</summary>
public static class BadgeEvaluator
{
    public static List<Guid> Eligible(IEnumerable<Badge> badges, LearnerStats stats, IReadOnlySet<Guid> owned) =>
        badges.Where(b => b.IsActive && !owned.Contains(b.Id) && Meets(b, stats)).Select(b => b.Id).ToList();

    public static bool Meets(Badge b, LearnerStats s) => b.Rule switch
    {
        BadgeRule.FirstCourse => s.CoursesCompleted >= 1,
        BadgeRule.CoursesCompleted => s.CoursesCompleted >= b.Threshold,
        BadgeRule.PointsReached => s.Points >= b.Threshold,
        BadgeRule.PerfectExams => s.PerfectExams >= b.Threshold,
        BadgeRule.PathsCompleted => s.PathsCompleted >= b.Threshold,
        _ => false,
    };

    public static string RuleLabel(BadgeRule r, int threshold) => r switch
    {
        BadgeRule.FirstCourse => "Hoàn thành khoá học đầu tiên",
        BadgeRule.CoursesCompleted => $"Hoàn thành {threshold} khoá học",
        BadgeRule.PointsReached => $"Đạt {threshold} điểm",
        BadgeRule.PerfectExams => $"{threshold} bài thi điểm tuyệt đối",
        BadgeRule.PathsCompleted => $"Hoàn thành {threshold} lộ trình",
        _ => r.ToString(),
    };
}
