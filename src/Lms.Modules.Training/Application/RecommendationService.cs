using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed record Recommendation(Guid CourseId, string Title, string? Summary, int Score, List<string> Reasons);

/// <summary>Luật chấm điểm gợi ý khoá học (thuần, có test): khoảng cách năng lực &gt; đồng nghiệp cùng chức danh &gt; cùng danh mục đã học.</summary>
public static class RecommendationRules
{
    public const int GapBase = 100, PeerPerPerson = 10, PeerCap = 50, CategoryBonus = 20;

    public static int PeerScore(int peers) => Math.Min(PeerCap, peers * PeerPerPerson);
    public static int GapScore(int grantsLevel, int effective) => GapBase + Math.Max(0, grantsLevel - effective);
}

/// <summary>Gợi ý khoá học theo luật (không dùng AI): lấp khoảng cách năng lực, khoá đồng nghiệp cùng chức danh hay học, khoá cùng danh mục với khoá đã hoàn thành.</summary>
public sealed class RecommendationService(DbContext db, IClock clock, UserDirectory directory, CompetencyService competencies)
{
    public async Task<List<Recommendation>> ForUserAsync(Guid userId, int take = 8, CancellationToken ct = default)
    {
        var user = await directory.GetAsync(userId, ct);
        if (user is null) return [];
        var now = clock.UtcNow;
        var enrolled = (await db.Set<Enrollment>().AsNoTracking().Where(e => e.UserId == userId).Select(e => e.CourseId).ToListAsync(ct)).ToHashSet();
        var completed = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => c.UserId == userId).Select(c => c.CourseId).ToListAsync(ct)).ToHashSet();
        var candidates = await db.Set<Course>().AsNoTracking()
            .Where(c => c.Status == CourseStatus.Published && c.Visibility == CourseVisibility.Catalog && c.SelfEnrollAllowed && !c.IsTemplate).ToListAsync(ct);
        candidates = candidates.Where(c => !enrolled.Contains(c.Id) && !completed.Contains(c.Id)).ToList();
        if (candidates.Count == 0) return [];

        var scores = candidates.ToDictionary(c => c.Id, _ => (Score: 0, Reasons: new List<string>()));
        void Add(Guid id, int score, string reason) { if (scores.TryGetValue(id, out var cur)) { cur.Reasons.Add(reason); scores[id] = (cur.Score + score, cur.Reasons); } }

        // 1) Khoảng cách năng lực so với yêu cầu của chức danh
        foreach (var item in (await competencies.ProfileAsync(userId, ct)).Items.Where(i => i.Gap > 0))
            foreach (var s in item.Suggestions) Add(s.CourseId, RecommendationRules.GapScore(s.GrantsLevel, item.Effective), $"Giúp đạt năng lực \"{item.Competency.Name}\" (cấp {s.GrantsLevel})");

        // 2) Đồng nghiệp cùng chức danh đã hoàn thành
        if (user.JobTitleId is { } jt)
        {
            var peerIds = await db.Set<Lms.Modules.Organization.Domain.User>().AsNoTracking().Where(u => u.JobTitleId == jt && u.Id != userId).Select(u => u.Id).ToListAsync(ct);
            if (peerIds.Count > 0)
            {
                var ids = candidates.Select(c => c.Id).ToList();
                var counts = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => peerIds.Contains(c.UserId) && ids.Contains(c.CourseId)).Select(c => new { c.CourseId, c.UserId }).Distinct().ToListAsync(ct))
                    .GroupBy(c => c.CourseId).ToDictionary(g => g.Key, g => g.Count());
                foreach (var (courseId, n) in counts) Add(courseId, RecommendationRules.PeerScore(n), $"{n} đồng nghiệp cùng chức danh đã hoàn thành");
            }
        }

        // 3) Cùng danh mục với các khoá đã hoàn thành
        var doneCats = (await db.Set<Course>().AsNoTracking().Where(c => completed.Contains(c.Id) && c.CategoryId != null).Select(c => c.CategoryId!.Value).ToListAsync(ct)).ToHashSet();
        foreach (var c in candidates.Where(c => c.CategoryId is { } cat && doneCats.Contains(cat))) Add(c.Id, RecommendationRules.CategoryBonus, "Cùng chủ đề với khoá bạn đã học");

        return candidates.Where(c => scores[c.Id].Score > 0)
            .Select(c => new Recommendation(c.Id, c.Title, c.Summary, scores[c.Id].Score, scores[c.Id].Reasons))
            .OrderByDescending(r => r.Score).ThenBy(r => r.Title).Take(take).ToList();
    }
}
