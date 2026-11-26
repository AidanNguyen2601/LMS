using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Paging;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Góc học viên: tìm khoá học, xem đề cương, khoá học của tôi, bảng điểm.</summary>
public sealed class LearnerService(DbContext db)
{
    public async Task<PagedResult<CatalogItem>> BrowseAsync(Guid userId, string? q, Guid? categoryId, int page, CancellationToken ct = default)
    {
        var enrolledIds = db.Set<Enrollment>().Where(e => e.UserId == userId).Select(e => e.CourseId);
        var query = db.Set<Course>().AsNoTracking()
            .Where(c => c.Status == CourseStatus.Published && (c.Visibility == CourseVisibility.Catalog || enrolledIds.Contains(c.Id)));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var p = $"%{q.Trim()}%";
            query = query.Where(c => EF.Functions.ILike(c.Title, p) || EF.Functions.ILike(c.Code, p) || (c.Tags != null && EF.Functions.ILike(c.Tags, p)));
        }
        if (categoryId is { } cat) query = query.Where(c => c.CategoryId == cat);
        var enrollments = db.Set<Enrollment>().Where(e => e.UserId == userId);
        var paged = await query.OrderByDescending(c => c.PublishedAt)
            .Select(c => new
            {
                c.Id, c.Code, c.Title, c.Summary, Cat = c.Category != null ? c.Category.Name : null, c.Level, c.EstimatedMinutes,
                Lessons = c.Lessons.Count, c.ThumbnailKey, Enr = enrollments.FirstOrDefault(e => e.CourseId == c.Id),
            })
            .ToPagedAsync(page, 12, ct);
        var items = paged.Items.Select(x => new CatalogItem(x.Id, x.Code, x.Title, x.Summary, x.Cat, x.Level, x.EstimatedMinutes, x.Lessons,
            x.ThumbnailKey, x.Enr?.Status, x.Enr?.ProgressPercent ?? 0, x.Enr?.DueAt)).ToList();
        return new PagedResult<CatalogItem>(items, paged.Total, paged.Page, paged.PageSize);
    }

    public async Task<CourseDetail?> GetCourseDetailAsync(Guid userId, Guid courseId, bool canManage, CancellationToken ct = default)
    {
        var course = await db.Set<Course>().AsNoTracking().Include(c => c.Sections).Include(c => c.Lessons).Include(c => c.Category)
            .FirstOrDefaultAsync(c => c.Id == courseId, ct);
        if (course is null) return null;
        var enrollment = await db.Set<Enrollment>().AsNoTracking().FirstOrDefaultAsync(e => e.CourseId == courseId && e.UserId == userId, ct);
        var progress = enrollment is null ? [] : await db.Set<LessonProgress>().AsNoTracking().Where(p => p.EnrollmentId == enrollment.Id).ToListAsync(ct);
        return BuildDetail(course, enrollment, progress, canManage);
    }

    internal static CourseDetail BuildDetail(Course course, Enrollment? enrollment, IReadOnlyList<LessonProgress> progress, bool canManage)
    {
        var sections = course.Sections.OrderBy(s => s.SortOrder).ToList();
        var ordered = sections.SelectMany(s => course.Lessons.Where(l => l.SectionId == s.Id).OrderBy(l => l.SortOrder)).ToList();
        var completed = progress.Where(p => p.Status == EnrollmentStatus.Completed).Select(p => p.LessonId).ToHashSet();
        var refs = ordered.Select(l => new LessonRef(l.Id, l.IsRequired)).ToList();
        var byLesson = progress.ToDictionary(p => p.LessonId);
        var outline = sections.Select(s => new OutlineSection(s.Id, s.Title, ordered.Where(l => l.SectionId == s.Id).Select(l =>
        {
            byLesson.TryGetValue(l.Id, out var p);
            var unlocked = canManage || (enrollment is not null && ProgressCalculator.IsUnlocked(refs, completed, l.Id, course.SequentialLessons)) || l.IsPreview;
            return new OutlineLesson(l.Id, l.Title, l.Type, l.DurationMinutes, l.IsRequired, l.IsPreview, p?.Status ?? EnrollmentStatus.NotStarted, p?.ProgressPercent ?? 0, unlocked);
        }).ToList())).ToList();
        var published = course.Status == CourseStatus.Published;
        var canView = canManage || enrollment is not null || (published && course.Visibility == CourseVisibility.Catalog);
        var canEnroll = enrollment is null && published && course.Visibility == CourseVisibility.Catalog && course.SelfEnrollAllowed;
        // Lesson.SectionId của bài không thuộc chương nào (dữ liệu lỗi) không hiển thị
        course.Lessons = ordered;
        return new CourseDetail(course, course.Category?.Name, outline, enrollment, canEnroll, canView, ordered.Count, ordered.Sum(l => l.DurationMinutes));
    }

    public async Task<List<MyCourseItem>> MyCoursesAsync(Guid userId, CancellationToken ct = default) =>
        await db.Set<Enrollment>().AsNoTracking().Where(e => e.UserId == userId && e.Course!.Status != CourseStatus.Archived)
            .OrderBy(e => e.Status == EnrollmentStatus.Completed).ThenBy(e => e.DueAt == null).ThenBy(e => e.DueAt).ThenByDescending(e => e.LastAccessedAt)
            .Select(e => new MyCourseItem(e.Id, e.CourseId, e.Course!.Title, e.Course.ThumbnailKey, e.Status, e.ProgressPercent, e.Source, e.DueAt,
                e.CompletedAt, e.LastAccessedAt, e.LastLessonId))
            .ToListAsync(ct);

    public async Task<List<MyPathItem>> MyPathsAsync(Guid userId, CancellationToken ct = default) =>
        await db.Set<PathEnrollment>().AsNoTracking().Where(p => p.UserId == userId)
            .Select(p => new MyPathItem(p.Id, p.PathId, p.Path!.Title, p.Status, p.ProgressPercent, p.DueAt, p.Path.Items.Count))
            .ToListAsync(ct);

    public async Task<List<TranscriptItem>> TranscriptAsync(Guid userId, CancellationToken ct = default)
    {
        var completions = await db.Set<CourseCompletion>().AsNoTracking().Where(c => c.UserId == userId).OrderByDescending(c => c.CompletedAt).ToListAsync(ct);
        var courseIds = completions.Select(c => c.CourseId).Distinct().ToList();
        var titles = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        return completions.Select(c => new TranscriptItem(c.CourseId, titles.GetValueOrDefault(c.CourseId, "(đã xoá)"), c.CompletedAt, c.Score, c.ExpiresAt, c.CertificateId, c.Cycle)).ToList();
    }

    public Task<List<LearningPath>> PathCatalogAsync(CancellationToken ct = default) =>
        db.Set<LearningPath>().AsNoTracking().Include(p => p.Items).Where(p => p.Status == PathStatus.Published && p.Visibility == CourseVisibility.Catalog)
            .OrderBy(p => p.Title).ToListAsync(ct);

    public async Task<(LearningPath Path, List<(Course Course, bool IsRequired, Enrollment? Enrollment)> Courses, PathEnrollment? Mine)?> PathDetailAsync(Guid userId, Guid pathId, CancellationToken ct = default)
    {
        var path = await db.Set<LearningPath>().AsNoTracking().Include(p => p.Items).ThenInclude(i => i.Course).FirstOrDefaultAsync(p => p.Id == pathId, ct);
        if (path is null) return null;
        var courseIds = path.Items.Select(i => i.CourseId).ToList();
        var enr = await db.Set<Enrollment>().AsNoTracking().Where(e => e.UserId == userId && courseIds.Contains(e.CourseId)).ToDictionaryAsync(e => e.CourseId, ct);
        var mine = await db.Set<PathEnrollment>().AsNoTracking().FirstOrDefaultAsync(p => p.PathId == pathId && p.UserId == userId, ct);
        var list = path.Items.OrderBy(i => i.SortOrder).Where(i => i.Course is not null)
            .Select(i => (i.Course!, i.IsRequired, enr.GetValueOrDefault(i.CourseId))).ToList();
        return (path, list, mine);
    }
}
