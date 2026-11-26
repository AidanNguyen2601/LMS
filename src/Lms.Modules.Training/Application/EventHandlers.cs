using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Training.Application;

internal sealed class CourseCompletedTargetHandler(DbContext db) : IEventHandler<CourseCompleted>
{
    public async Task HandleAsync(CourseCompleted e, CancellationToken ct)
    {
        var targets = await db.Set<AssignmentTarget>().Where(t => t.EnrollmentId == e.EnrollmentId && t.Status == TargetStatus.Assigned).ToListAsync(ct);
        foreach (var t in targets) { t.Status = TargetStatus.Completed; t.CompletedAt = e.CompletedAt; }
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class PathCompletedTargetHandler(DbContext db) : IEventHandler<LearningPathCompleted>
{
    public async Task HandleAsync(LearningPathCompleted e, CancellationToken ct)
    {
        var targets = await db.Set<AssignmentTarget>().Where(t => t.PathEnrollmentId == e.PathEnrollmentId && t.Status == TargetStatus.Assigned).ToListAsync(ct);
        foreach (var t in targets) { t.Status = TargetStatus.Completed; t.CompletedAt = e.CompletedAt; }
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Nhân viên mới → giao ngay các đợt đào tạo tự động (VD: hội nhập, an toàn lao động).</summary>
internal sealed class UserCreatedAssignHandler(DbContext db, AssignmentService assignments, ILogger<UserCreatedAssignHandler> logger) : IEventHandler<UserCreated>
{
    // Handler là scoped: nhập hàng loạt nhiều người trong một request chỉ đồng bộ mỗi đợt một lần
    private readonly HashSet<Guid> _synced = [];

    public async Task HandleAsync(UserCreated e, CancellationToken ct)
    {
        var ids = await db.Set<TrainingAssignment>().Where(a => a.Status == AssignmentStatus.Active && a.AutoAssignNewUsers).Select(a => a.Id).ToListAsync(ct);
        foreach (var id in ids.Where(_synced.Add))
        {
            try { await assignments.SyncAsync(id, ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Tự giao đợt {Id} cho người dùng mới lỗi", id); }
        }
    }
}
