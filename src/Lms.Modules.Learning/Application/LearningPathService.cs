using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Lộ trình học: chuỗi khoá học (VD: Hội nhập nhân viên mới, Lộ trình trưởng nhóm).</summary>
public sealed class LearningPathService(DbContext db, IClock clock, IEventBus events)
{
    public Task<List<LearningPath>> ListAsync(CancellationToken ct = default) =>
        db.Set<LearningPath>().AsNoTracking().Include(p => p.Items).Where(p => p.Status != PathStatus.Archived).OrderBy(p => p.Title).ToListAsync(ct);

    public async Task<LearningPath> GetAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Set<LearningPath>().Include(x => x.Items).ThenInclude(i => i.Course).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("lộ trình");
        p.Items = p.Items.OrderBy(i => i.SortOrder).ToList();
        return p;
    }

    public async Task<LearningPath> SaveAsync(Guid? id, string title, string? description, bool sequential, bool certificate, CourseVisibility visibility, PathStatus status, CancellationToken ct = default)
    {
        new Guard().NotEmpty(title, "Title", "Tên lộ trình").MaxLength(title, 300, "Title", "Tên lộ trình").ThrowIfInvalid();
        var p = id is { } e ? await GetAsync(e, ct) : new LearningPath();
        if (status == PathStatus.Published && p.Items.Count == 0) throw new ValidationException("Lộ trình cần ít nhất một khoá học trước khi xuất bản.");
        p.Title = title.Trim(); p.Description = description; p.IsSequential = sequential; p.CertificateEnabled = certificate; p.Visibility = visibility; p.Status = status;
        if (id is null) db.Add(p);
        await db.SaveChangesAsync(ct);
        return p;
    }

    public async Task AddCourseAsync(Guid pathId, Guid courseId, bool required, CancellationToken ct = default)
    {
        var p = await GetAsync(pathId, ct);
        if (p.Items.Any(i => i.CourseId == courseId)) throw new ValidationException("Khoá học đã có trong lộ trình.");
        p.Items.Add(new LearningPathItem { PathId = pathId, CourseId = courseId, IsRequired = required, SortOrder = p.Items.Select(i => i.SortOrder).DefaultIfEmpty(0).Max() + 1 });
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveCourseAsync(Guid pathId, Guid itemId, CancellationToken ct = default)
    {
        var p = await GetAsync(pathId, ct);
        var item = p.Items.FirstOrDefault(i => i.Id == itemId) ?? throw new NotFoundException("khoá học trong lộ trình");
        db.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveCourseAsync(Guid pathId, Guid itemId, int direction, CancellationToken ct = default)
    {
        var p = await GetAsync(pathId, ct);
        var items = p.Items;
        var idx = items.FindIndex(i => i.Id == itemId);
        var other = idx + Math.Sign(direction);
        if (idx < 0 || other < 0 || other >= items.Count) return;
        for (var i = 0; i < items.Count; i++) items[i].SortOrder = i + 1;
        (items[idx].SortOrder, items[other].SortOrder) = (items[other].SortOrder, items[idx].SortOrder);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Tính lại tiến độ các lộ trình có chứa khoá học vừa hoàn thành.</summary>
    public async Task RecalculateForUserAsync(Guid userId, Guid courseId, CancellationToken ct = default)
    {
        var pathIds = await db.Set<LearningPathItem>().Where(i => i.CourseId == courseId).Select(i => i.PathId).Distinct().ToListAsync(ct);
        var enrollments = await db.Set<PathEnrollment>().Where(pe => pe.UserId == userId && pathIds.Contains(pe.PathId) && pe.Status != EnrollmentStatus.Completed).ToListAsync(ct);
        if (enrollments.Count == 0) return;
        var completedCourses = (await db.Set<Enrollment>().Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Completed).Select(e => e.CourseId).ToListAsync(ct)).ToHashSet();
        var now = clock.UtcNow;
        var finished = new List<PathEnrollment>();
        foreach (var pe in enrollments)
        {
            var items = await db.Set<LearningPathItem>().Where(i => i.PathId == pe.PathId).Select(i => new { i.CourseId, i.IsRequired }).ToListAsync(ct);
            var list = items.Select(i => (i.CourseId, i.IsRequired)).ToList();
            pe.ProgressPercent = ProgressCalculator.PathPercent(list, completedCourses);
            if (pe.Status == EnrollmentStatus.NotStarted) pe.Status = EnrollmentStatus.InProgress;
            if (ProgressCalculator.IsCourseComplete(list.Select(i => new LessonRef(i.CourseId, i.IsRequired)).ToList(), completedCourses))
            {
                pe.Status = EnrollmentStatus.Completed;
                pe.CompletedAt = now;
                pe.ProgressPercent = 100;
                finished.Add(pe);
            }
        }
        var completedPaths = finished.Select(pe => new LearningPathCompleted(pe.TenantId, pe.UserId, pe.PathId, pe.Id, now)).ToList();
        foreach (var e in completedPaths) events.Stage(e);
        await db.SaveChangesAsync(ct);
        foreach (var e in completedPaths) await events.PublishAsync(e, ct);
    }
}
