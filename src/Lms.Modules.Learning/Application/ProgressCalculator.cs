namespace Lms.Modules.Learning.Application;

public sealed record LessonRef(Guid Id, bool IsRequired);

/// <summary>Tính % tiến độ và điều kiện hoàn thành khoá học. Thuần C#, không cần database (xem tests).</summary>
public static class ProgressCalculator
{
    /// <summary>Bài tính tiến độ: các bài bắt buộc; nếu khoá không có bài bắt buộc nào thì tính tất cả.</summary>
    private static IReadOnlyList<LessonRef> Counted(IReadOnlyList<LessonRef> lessons)
    {
        var required = lessons.Where(l => l.IsRequired).ToList();
        return required.Count > 0 ? required : lessons;
    }

    public static int Percent(IReadOnlyList<LessonRef> lessons, IReadOnlySet<Guid> completed)
    {
        var counted = Counted(lessons);
        if (counted.Count == 0) return 0;
        var done = counted.Count(l => completed.Contains(l.Id));
        return (int)Math.Floor(done * 100.0 / counted.Count);
    }

    public static bool IsCourseComplete(IReadOnlyList<LessonRef> lessons, IReadOnlySet<Guid> completed)
    {
        var counted = Counted(lessons);
        return counted.Count > 0 && counted.All(l => completed.Contains(l.Id));
    }

    /// <summary>Học tuần tự: bài được mở khi mọi bài bắt buộc đứng trước đã hoàn thành. Danh sách phải đúng thứ tự hiển thị.</summary>
    public static bool IsUnlocked(IReadOnlyList<LessonRef> orderedLessons, IReadOnlySet<Guid> completed, Guid lessonId, bool sequential)
    {
        if (!sequential) return true;
        foreach (var l in orderedLessons)
        {
            if (l.Id == lessonId) return true;
            if (l.IsRequired && !completed.Contains(l.Id)) return false;
        }
        return false;
    }

    /// <summary>% video đã xem dựa trên vị trí xa nhất đã xem tới.</summary>
    public static int VideoPercent(int maxPositionSeconds, int durationSeconds) =>
        durationSeconds <= 0 ? 0 : Math.Clamp((int)Math.Floor(maxPositionSeconds * 100.0 / durationSeconds), 0, 100);

    /// <summary>Chống tua: vị trí xa nhất chỉ tăng tối đa bằng thời gian thực đã trôi qua (+ dung sai).</summary>
    public static int AdvanceMaxPosition(int currentMax, int reportedPosition, int secondsSinceLastReport, int toleranceSeconds = 15)
    {
        var allowed = currentMax + Math.Max(0, secondsSinceLastReport) + toleranceSeconds;
        return Math.Max(currentMax, Math.Min(reportedPosition, allowed));
    }

    /// <summary>% tiến độ lộ trình theo số khoá bắt buộc đã hoàn thành.</summary>
    public static int PathPercent(IReadOnlyList<(Guid CourseId, bool IsRequired)> items, IReadOnlySet<Guid> completedCourses) =>
        Percent(items.Select(i => new LessonRef(i.CourseId, i.IsRequired)).ToList(), completedCourses);

    /// <summary>
    /// Lộ trình tuần tự: khoá học bị khoá khi còn khoá bắt buộc đứng trước chưa hoàn thành. Trả về Id khoá đang chặn (khoá đầu tiên chưa xong),
    /// null nếu không bị chặn hoặc khoá học không thuộc lộ trình. Danh sách phải đúng thứ tự trong lộ trình.
    /// </summary>
    public static Guid? PathBlocker(IReadOnlyList<(Guid CourseId, bool IsRequired)> orderedItems, IReadOnlySet<Guid> completedCourses, Guid courseId)
    {
        if (orderedItems.All(i => i.CourseId != courseId)) return null;
        foreach (var (id, required) in orderedItems)
        {
            if (id == courseId) return null;
            if (required && !completedCourses.Contains(id)) return id;
        }
        return null;
    }
}
