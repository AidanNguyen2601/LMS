using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

/// <summary>Cấp 2 Kirkpatrick — kiến thức: điểm thi cuối khoá, tỷ lệ đạt, so sánh với kiểm tra đầu vào (cùng học viên).</summary>
public sealed record KnowledgeStat(int Learners, decimal? PostAverage, decimal? PassRate, int PreLearners, decimal? PreAverage, int Paired, decimal? PairedImprovement);

public static class KnowledgeCalculator
{
    /// <summary>
    /// post: điểm cao nhất (%) mỗi học viên ở bài thi cuối khoá; passed: học viên đã đạt; pre: điểm lần đầu ở bài kiểm tra đầu vào.
    /// Mức tiến bộ chỉ tính trên học viên có cả hai điểm (so sánh công bằng).
    /// </summary>
    public static KnowledgeStat Compute(IReadOnlyDictionary<Guid, decimal> post, IReadOnlySet<Guid> passed, IReadOnlyDictionary<Guid, decimal> pre)
    {
        decimal? Avg(IEnumerable<decimal> v) { var l = v.ToList(); return l.Count == 0 ? null : Math.Round(l.Average(), 1); }
        var paired = post.Keys.Where(pre.ContainsKey).ToList();
        return new KnowledgeStat(post.Count, Avg(post.Values), post.Count == 0 ? null : Math.Round(post.Keys.Count(passed.Contains) * 100m / post.Count, 1),
            pre.Count, Avg(pre.Values), paired.Count, Avg(paired.Select(u => post[u] - pre[u])));
    }
}

public sealed class KnowledgeStatsService(DbContext db)
{
    public async Task<KnowledgeStat> ForCourseAsync(Guid courseId, Guid? preTestExamId, CancellationToken ct = default)
    {
        var examIds = await db.Set<Lesson>().Where(l => l.CourseId == courseId && l.Type == LessonType.Exam && l.ExamId != null).Select(l => l.ExamId!.Value).ToListAsync(ct);
        var finished = new[] { AttemptStatus.Graded, AttemptStatus.Submitted };
        var postAttempts = await db.Set<ExamAttempt>().AsNoTracking().Where(a => examIds.Contains(a.ExamId) && finished.Contains(a.Status))
            .Select(a => new { a.UserId, a.ScorePercent, a.Passed }).ToListAsync(ct);
        var post = postAttempts.GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.Max(a => a.ScorePercent));
        var passed = postAttempts.Where(a => a.Passed).Select(a => a.UserId).ToHashSet();
        var pre = new Dictionary<Guid, decimal>();
        if (preTestExamId is { } pt)
            pre = (await db.Set<ExamAttempt>().AsNoTracking().Where(a => a.ExamId == pt && finished.Contains(a.Status))
                    .Select(a => new { a.UserId, a.AttemptNo, a.ScorePercent }).ToListAsync(ct))
                .GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.AttemptNo).First().ScorePercent);
        return KnowledgeCalculator.Compute(post, passed, pre);
    }
}
