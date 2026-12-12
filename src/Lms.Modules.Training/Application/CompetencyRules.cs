namespace Lms.Modules.Training.Application;

/// <summary>Luật thuần của khung năng lực: cấp độ hiện tại, khoảng cách và chọn khoá gợi ý.</summary>
public static class CompetencyRules
{
    public sealed record CourseOption(Guid CourseId, int GrantsLevel);

    /// <summary>Cấp độ hiện tại = cao nhất giữa cấp được đánh giá và cấp của các khoá đã hoàn thành (còn hiệu lực).</summary>
    public static int Effective(int assessedLevel, IEnumerable<int> grantedByCompletedCourses) =>
        Math.Max(assessedLevel, grantedByCompletedCourses.DefaultIfEmpty(0).Max());

    public static int Gap(int required, int effective) => Math.Max(0, required - effective);

    /// <summary>
    /// Khoá nên học để lấp khoảng cách: chưa hoàn thành và nâng được cấp hiện tại.
    /// Ưu tiên khoá đạt đủ cấp yêu cầu mà thấp nhất (vừa sức), sau đó là khoá nâng được nhiều nhất nhưng chưa đủ.
    /// </summary>
    public static List<CourseOption> Suggest(IEnumerable<CourseOption> linked, int required, int effective, ISet<Guid> completedCourseIds)
    {
        if (Gap(required, effective) == 0) return [];
        var open = linked.Where(c => !completedCourseIds.Contains(c.CourseId) && c.GrantsLevel > effective).ToList();
        return [.. open.Where(c => c.GrantsLevel >= required).OrderBy(c => c.GrantsLevel),
                .. open.Where(c => c.GrantsLevel < required).OrderByDescending(c => c.GrantsLevel)];
    }

    public static string LevelName(int level) => level switch
    {
        0 => "Chưa có", 1 => "Cơ bản", 2 => "Sơ cấp", 3 => "Thành thạo", 4 => "Nâng cao", 5 => "Chuyên gia", _ => "—",
    };
}
