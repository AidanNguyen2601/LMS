using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Paging;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Ghi danh khoá học / lộ trình. Module Đào tạo gọi EnrollManyAsync khi giao khoá học bắt buộc.</summary>
public sealed class EnrollmentService(DbContext db, IClock clock, UserDirectory directory, IDistributedLock locks)
{
    public async Task<Enrollment> EnrollSelfAsync(Guid userId, Guid courseId, CancellationToken ct = default) => await EnrollSelfAsync(userId, courseId, null, ct);

    public async Task<Enrollment> EnrollSelfAsync(Guid userId, Guid courseId, Guid? intakeId, CancellationToken ct = default)
    {
        var course = await db.Set<Course>().FirstOrDefaultAsync(c => c.Id == courseId, ct) ?? throw new NotFoundException("khoá học");
        if (course.Status != CourseStatus.Published) throw new ValidationException("Khoá học chưa mở.");
        if (course.Visibility != CourseVisibility.Catalog || !course.SelfEnrollAllowed || course.IsTemplate) throw new ForbiddenException("Khoá học không cho phép tự đăng ký.");
        // Khoá có đợt khai giảng: chỉ đăng ký được qua đợt đang mở (người đã ghi danh thì giữ nguyên)
        await using var seatLock = await locks.AcquireAsync($"course-enroll:{courseId}", ct);   // tránh vượt sĩ số đợt
        var intakes = await db.Set<CourseIntake>().AsNoTracking().Where(i => i.CourseId == courseId).ToListAsync(ct);
        CourseIntake? intake = null;
        if (intakes.Count > 0 && !await db.Set<Enrollment>().AnyAsync(e => e.CourseId == courseId && e.UserId == userId, ct))
        {
            var ids = intakes.Select(i => i.Id).ToList();
            var counts = await db.Set<Enrollment>().Where(e => e.IntakeId != null && ids.Contains(e.IntakeId.Value)).GroupBy(e => e.IntakeId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var now = clock.UtcNow;
            var open = intakes.Where(i => IntakeRules.State(now, i.OpenAt, i.CloseAt, i.Capacity, counts.GetValueOrDefault(i.Id)) == IntakeState.Open).ToList();
            if (intakeId is { } want) intake = open.FirstOrDefault(i => i.Id == want) ?? throw new ValidationException("Đợt khai giảng này không còn nhận đăng ký.");
            else if (open.Count == 1) intake = open[0];
            else if (open.Count == 0) throw new ValidationException("Khoá học hiện chưa có đợt khai giảng nào đang nhận đăng ký.");
            else throw new ValidationException("Vui lòng chọn một đợt khai giảng.");
        }
        var map = await EnrollManyAsync(courseId, [userId], EnrollmentSource.Self, intake?.EndAt, ct);
        var enrollment = await db.Set<Enrollment>().FirstAsync(e => e.Id == map[userId], ct);
        if (intake is not null) { enrollment.IntakeId = intake.Id; await db.SaveChangesAsync(ct); }
        return enrollment;
    }

    /// <summary>Ghi danh nhiều người (bỏ qua người đã ghi danh, nhưng cập nhật hạn nếu được giao). Trả về userId → enrollmentId.</summary>
    public Task<Dictionary<Guid, Guid>> EnrollManyAsync(Guid courseId, IEnumerable<Guid> userIds, EnrollmentSource source, DateTime? dueAt, CancellationToken ct = default) =>
        EnrollManyAsync(courseId, userIds, source, dueAt, viaPath: false, ct);

    /// <summary>viaPath = ghi danh do tham gia lộ trình (ghi danh trực tiếp sau đó sẽ bỏ khoá tuần tự của lộ trình).</summary>
    public async Task<Dictionary<Guid, Guid>> EnrollManyAsync(Guid courseId, IEnumerable<Guid> userIds, EnrollmentSource source, DateTime? dueAt, bool viaPath, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        if (!await db.Set<Course>().AnyAsync(c => c.Id == courseId, ct)) throw new NotFoundException("khoá học");
        var existing = await db.Set<Enrollment>().Where(e => e.CourseId == courseId && ids.Contains(e.UserId)).ToListAsync(ct);
        var now = clock.UtcNow;
        foreach (var e in existing.Where(_ => !viaPath)) e.ViaPathOnly = false;
        foreach (var e in existing)
        {
            if (source == EnrollmentSource.Assigned && e.Status != EnrollmentStatus.Completed)
            {
                e.Source = EnrollmentSource.Assigned;
                if (dueAt is not null && (e.DueAt is null || dueAt < e.DueAt)) e.DueAt = dueAt;
            }
        }
        foreach (var uid in ids.Where(u => existing.All(e => e.UserId != u)))
        {
            var e = new Enrollment { UserId = uid, CourseId = courseId, Source = source, Status = EnrollmentStatus.NotStarted, EnrolledAt = now, DueAt = dueAt, ViaPathOnly = viaPath };
            db.Add(e);
            existing.Add(e);
        }
        await db.SaveChangesAsync(ct);
        return existing.ToDictionary(e => e.UserId, e => e.Id);
    }

    public async Task UnenrollAsync(Guid enrollmentId, CancellationToken ct = default)
    {
        var e = await db.Set<Enrollment>().FirstOrDefaultAsync(x => x.Id == enrollmentId, ct) ?? throw new NotFoundException("ghi danh");
        if (e.Status == EnrollmentStatus.Completed) throw new ValidationException("Không huỷ được ghi danh đã hoàn thành (cần giữ lịch sử đào tạo).");
        db.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Đào tạo lại định kỳ: mở chu kỳ mới, xoá tiến độ bài học (lịch sử hoàn thành vẫn giữ ở CourseCompletion).</summary>
    public async Task ResetForNewCycleAsync(Guid enrollmentId, DateTime? dueAt, CancellationToken ct = default)
    {
        var e = await db.Set<Enrollment>().FirstOrDefaultAsync(x => x.Id == enrollmentId, ct) ?? throw new NotFoundException("ghi danh");
        var progress = await db.Set<LessonProgress>().Where(p => p.EnrollmentId == enrollmentId).ToListAsync(ct);
        db.RemoveRange(progress);
        var lessonIds = await db.Set<Lesson>().Where(l => l.CourseId == e.CourseId).Select(l => l.Id).ToListAsync(ct);
        db.RemoveRange(await db.Set<ScormRuntime>().Where(s => s.UserId == e.UserId && lessonIds.Contains(s.LessonId)).ToListAsync(ct));
        e.Cycle++;
        e.Status = EnrollmentStatus.NotStarted;
        e.ProgressPercent = 0;
        e.StartedAt = null;
        e.CompletedAt = null;
        e.DueAt = dueAt;
        e.Source = EnrollmentSource.Assigned;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Đào tạo lại định kỳ cho lộ trình: mở chu kỳ mới của lộ trình và của mọi khoá học trong lộ trình mà học viên đã hoàn thành
    /// (khoá đang học dở giữ nguyên tiến độ, chỉ cập nhật hạn). Lịch sử hoàn thành vẫn giữ ở CourseCompletion và chứng chỉ cũ.
    /// </summary>
    public async Task ResetPathForNewCycleAsync(Guid pathEnrollmentId, DateTime? dueAt, CancellationToken ct = default)
    {
        var pe = await db.Set<PathEnrollment>().FirstOrDefaultAsync(x => x.Id == pathEnrollmentId, ct) ?? throw new NotFoundException("ghi danh lộ trình");
        var courseIds = await db.Set<LearningPathItem>().Where(i => i.PathId == pe.PathId).Select(i => i.CourseId).ToListAsync(ct);
        var courseEnrollments = await db.Set<Enrollment>().Where(e => e.UserId == pe.UserId && courseIds.Contains(e.CourseId)).ToListAsync(ct);
        foreach (var e in courseEnrollments)
        {
            if (e.Status == EnrollmentStatus.Completed) await ResetForNewCycleAsync(e.Id, dueAt, ct);
            else { e.DueAt = dueAt; e.Source = EnrollmentSource.Assigned; }
        }
        // Khoá mới thêm vào lộ trình sau lần học trước → ghi danh luôn
        var missing = courseIds.Except(courseEnrollments.Select(e => e.CourseId)).ToList();
        foreach (var cid in missing) await EnrollManyAsync(cid, [pe.UserId], EnrollmentSource.Assigned, dueAt, viaPath: true, ct);
        pe.Status = EnrollmentStatus.NotStarted;
        pe.ProgressPercent = 0;
        pe.CompletedAt = null;
        pe.DueAt = dueAt;
        pe.Source = EnrollmentSource.Assigned;
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<EnrollmentRow>> CourseEnrollmentsAsync(Guid courseId, string? q, EnrollmentStatus? status, int page, CancellationToken ct = default)
    {
        var query = db.Set<Enrollment>().AsNoTracking().Where(e => e.CourseId == courseId);
        if (status is { } s) query = query.Where(e => e.Status == s);
        var all = await query.OrderByDescending(e => e.EnrolledAt).ToListAsync(ct);
        var users = (await directory.GetManyAsync(all.Select(e => e.UserId), ct)).ToDictionary(u => u.Id);
        var rows = all.Where(e => users.ContainsKey(e.UserId)).Select(e =>
        {
            var u = users[e.UserId];
            return new EnrollmentRow(e.Id, e.UserId, u.FullName, u.Email, u.DepartmentName, e.Source, e.Status, e.ProgressPercent, e.EnrolledAt, e.DueAt, e.CompletedAt, e.LastAccessedAt);
        });
        if (!string.IsNullOrWhiteSpace(q))
            rows = rows.Where(r => r.FullName.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Email.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = rows.ToList();
        page = Math.Max(1, page);
        return new PagedResult<EnrollmentRow>(list.Skip((page - 1) * 50).Take(50).ToList(), list.Count, page, 50);
    }

    // ---------- Lộ trình ----------
    public async Task<PathEnrollment> EnrollPathAsync(Guid userId, Guid pathId, EnrollmentSource source, DateTime? dueAt, CancellationToken ct = default)
    {
        var map = await EnrollPathManyAsync(pathId, [userId], source, dueAt, ct);
        return await db.Set<PathEnrollment>().FirstAsync(p => p.Id == map[userId], ct);
    }

    public async Task<Dictionary<Guid, Guid>> EnrollPathManyAsync(Guid pathId, IEnumerable<Guid> userIds, EnrollmentSource source, DateTime? dueAt, CancellationToken ct = default)
    {
        var path = await db.Set<LearningPath>().Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == pathId, ct) ?? throw new NotFoundException("lộ trình");
        if (source == EnrollmentSource.Self && (path.Status != PathStatus.Published || path.Visibility != CourseVisibility.Catalog))
            throw new ForbiddenException("Lộ trình không cho phép tự đăng ký.");
        var ids = userIds.Distinct().ToList();
        var existing = await db.Set<PathEnrollment>().Where(p => p.PathId == pathId && ids.Contains(p.UserId)).ToListAsync(ct);
        var now = clock.UtcNow;
        foreach (var e in existing.Where(e => source == EnrollmentSource.Assigned && e.Status != EnrollmentStatus.Completed))
        {
            e.Source = EnrollmentSource.Assigned;
            if (dueAt is not null && (e.DueAt is null || dueAt < e.DueAt)) e.DueAt = dueAt;
        }
        foreach (var uid in ids.Where(u => existing.All(e => e.UserId != u)))
        {
            var pe = new PathEnrollment { UserId = uid, PathId = pathId, Source = source, EnrolledAt = now, DueAt = dueAt };
            db.Add(pe);
            existing.Add(pe);
        }
        await db.SaveChangesAsync(ct);
        foreach (var item in path.Items) await EnrollManyAsync(item.CourseId, ids, source, dueAt, viaPath: true, ct);
        return existing.ToDictionary(e => e.UserId, e => e.Id);
    }
}
