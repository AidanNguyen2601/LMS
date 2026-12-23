using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class AssignmentInput
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public AssignmentTargetType TargetType { get; set; } = AssignmentTargetType.Course;
    public Guid? CourseId { get; set; }
    public Guid? LearningPathId { get; set; }
    public bool IsMandatory { get; set; } = true;
    public DueMode DueMode { get; set; } = DueMode.DaysAfterAssigned;
    public DateTime? DueDate { get; set; }
    public int? DueDays { get; set; } = 30;
    public int? RecurrenceMonths { get; set; }
    public bool AutoAssignNewUsers { get; set; } = true;
    public string ReminderDaysBefore { get; set; } = "7,3,1";
    public int OverdueReminderEveryDays { get; set; } = 3;
    public bool EscalateToManager { get; set; } = true;
    public bool NotifyOnAssign { get; set; } = true;
    public List<AudienceRule> Audiences { get; set; } = [];
}

public sealed record AssignmentListItem(Guid Id, string Title, AssignmentTargetType TargetType, string TargetName, AssignmentStatus Status, bool IsMandatory,
    int Assigned, int Completed, int Overdue, DateTime? LastSyncedAt);

public sealed record TargetRow(Guid TargetId, Guid UserId, string FullName, string Email, string? Department, int Cycle, DateTime AssignedAt, DateTime? DueAt,
    DateTime? CompletedAt, int ProgressPercent, ComplianceState State, string? ExemptReason);

public sealed record SyncResult(int Added, int AlreadyCompleted, int TotalTargets);

/// <summary>Giao đào tạo bắt buộc: chọn đối tượng (toàn công ty/phòng ban/chức danh/cá nhân), hạn, nhắc nhở, đào tạo lại định kỳ.</summary>
public sealed class AssignmentService(DbContext db, IClock clock, UserDirectory directory, EnrollmentService enrollments,
    INotificationService notifications, ITenantContext tenant)
{
    public async Task<List<AssignmentListItem>> ListAsync(CancellationToken ct = default)
    {
        var list = await db.Set<TrainingAssignment>().AsNoTracking().Where(a => a.Status != AssignmentStatus.Archived).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        var ids = list.Select(a => a.Id).ToList();
        var now = clock.UtcNow;
        var stats = await db.Set<AssignmentTarget>().Where(t => ids.Contains(t.AssignmentId)).GroupBy(t => t.AssignmentId)
            .Select(g => new
            {
                g.Key, Total = g.Count(t => t.Status != TargetStatus.Exempt), Done = g.Count(t => t.Status == TargetStatus.Completed),
                Overdue = g.Count(t => t.Status == TargetStatus.Assigned && t.DueAt < now),
            }).ToDictionaryAsync(x => x.Key, ct);
        var names = await TargetNamesAsync(list, ct);
        return list.Select(a => new AssignmentListItem(a.Id, a.Title, a.TargetType, names.GetValueOrDefault(a.Id, "?"), a.Status, a.IsMandatory,
            stats.GetValueOrDefault(a.Id)?.Total ?? 0, stats.GetValueOrDefault(a.Id)?.Done ?? 0, stats.GetValueOrDefault(a.Id)?.Overdue ?? 0, a.LastSyncedAt)).ToList();
    }

    public async Task<TrainingAssignment> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<TrainingAssignment>().Include(a => a.Audiences).FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("đợt giao đào tạo");

    public async Task<string> TargetNameAsync(TrainingAssignment a, CancellationToken ct = default) =>
        (await TargetNamesAsync([a], ct)).GetValueOrDefault(a.Id, "?");

    private async Task<Dictionary<Guid, string>> TargetNamesAsync(List<TrainingAssignment> list, CancellationToken ct)
    {
        var courseIds = list.Where(a => a.CourseId != null).Select(a => a.CourseId!.Value).ToList();
        var pathIds = list.Where(a => a.LearningPathId != null).Select(a => a.LearningPathId!.Value).ToList();
        var courses = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var paths = await db.Set<LearningPath>().Where(p => pathIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        return list.ToDictionary(a => a.Id, a => a.TargetType == AssignmentTargetType.Course
            ? courses.GetValueOrDefault(a.CourseId ?? Guid.Empty, "?") : paths.GetValueOrDefault(a.LearningPathId ?? Guid.Empty, "?"));
    }

    public async Task<TrainingAssignment> SaveAsync(Guid? id, AssignmentInput input, CancellationToken ct = default)
    {
        new Guard()
            .NotEmpty(input.Title, nameof(input.Title), "Tên đợt giao")
            .Require(input.TargetType != AssignmentTargetType.Course || input.CourseId is not null, nameof(input.CourseId), "Chọn khoá học.")
            .Require(input.TargetType != AssignmentTargetType.LearningPath || input.LearningPathId is not null, nameof(input.LearningPathId), "Chọn lộ trình.")
            .Require(input.DueMode != DueMode.FixedDate || input.DueDate is not null, nameof(input.DueDate), "Chọn ngày hạn.")
            .Require(input.DueMode != DueMode.DaysAfterAssigned || input.DueDays is > 0, nameof(input.DueDays), "Số ngày phải > 0.")
            .Require(input.RecurrenceMonths is null || input.RecurrenceMonths is > 0 and <= 120, nameof(input.RecurrenceMonths),
                "Số tháng đào tạo lại phải từ 1 đến 120.")
            .Require(input.Audiences.Count > 0, "Audiences", "Chọn ít nhất một đối tượng.")
            .ThrowIfInvalid();
        if (input.CourseId is { } cid && !await db.Set<Course>().AnyAsync(c => c.Id == cid && c.Status == CourseStatus.Published, ct))
            throw new ValidationException("Khoá học chưa xuất bản.");
        if (input.LearningPathId is { } pid && !await db.Set<LearningPath>().AnyAsync(p => p.Id == pid && p.Status == PathStatus.Published, ct))
            throw new ValidationException("Lộ trình chưa xuất bản.");

        var a = id is { } e ? await GetAsync(e, ct) : new TrainingAssignment();
        if (id is not null && (a.CourseId != input.CourseId || a.LearningPathId != input.LearningPathId)
            && await db.Set<AssignmentTarget>().AnyAsync(t => t.AssignmentId == a.Id, ct))
            throw new ValidationException("Đợt giao đã có người được giao, không đổi được khoá học/lộ trình. Hãy tạo đợt mới.");
        a.Title = input.Title.Trim(); a.Description = input.Description; a.TargetType = input.TargetType;
        a.CourseId = input.TargetType == AssignmentTargetType.Course ? input.CourseId : null;
        a.LearningPathId = input.TargetType == AssignmentTargetType.LearningPath ? input.LearningPathId : null;
        a.IsMandatory = input.IsMandatory; a.DueMode = input.DueMode; a.DueDate = input.DueDate; a.DueDays = input.DueDays;
        a.RecurrenceMonths = input.RecurrenceMonths; a.AutoAssignNewUsers = input.AutoAssignNewUsers;
        a.ReminderDaysBefore = string.Join(",", TextUtil.ParseIntList(input.ReminderDaysBefore).Where(d => d > 0).OrderByDescending(d => d));
        a.OverdueReminderEveryDays = Math.Max(1, input.OverdueReminderEveryDays); a.EscalateToManager = input.EscalateToManager; a.NotifyOnAssign = input.NotifyOnAssign;
        db.RemoveRange(a.Audiences);
        a.Audiences = input.Audiences.Select(r => new AssignmentAudience { AssignmentId = a.Id, Kind = r.Kind, RefId = r.Kind == AudienceKind.AllUsers ? null : r.RefId, IncludeSubDepartments = r.IncludeSubDepartments }).ToList();
        if (id is null) db.Add(a);
        await db.SaveChangesAsync(ct);
        return a;
    }

    public async Task SetStatusAsync(Guid id, AssignmentStatus status, CancellationToken ct = default)
    {
        var a = await GetAsync(id, ct);
        a.Status = status;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Đồng bộ: thêm người mới thuộc đối tượng, ghi danh khoá học/lộ trình kèm hạn, gửi thông báo giao.</summary>
    public async Task<SyncResult> SyncAsync(Guid id, CancellationToken ct = default)
    {
        var a = await GetAsync(id, ct);
        if (a.Status != AssignmentStatus.Active) throw new ValidationException("Đợt giao đang tạm dừng.");
        var users = await directory.GetAllAsync(true, ct);
        var parents = await directory.GetDepartmentParentsAsync(ct);
        var groupIds = a.Audiences.Where(x => x.Kind == AudienceKind.Group && x.RefId != null).Select(x => x.RefId!.Value).ToList();
        var groupMembers = groupIds.Count > 0 ? await directory.GroupMembersAsync(groupIds, ct) : null;
        var audience = AudienceResolver.Resolve(users.Select(u => new AudienceUser(u.Id, u.DepartmentId, u.JobTitleId, u.IsActive)), parents,
            a.Audiences.Select(x => new AudienceRule(x.Kind, x.RefId, x.IncludeSubDepartments)), groupMembers);
        var existing = (await db.Set<AssignmentTarget>().Where(t => t.AssignmentId == id).Select(t => t.UserId).ToListAsync(ct)).ToHashSet();
        var newUsers = audience.Where(u => !existing.Contains(u)).ToList();
        var now = clock.UtcNow;
        var tz = await TenantZones.FindAsync(db, tenant.TenantId, ct);
        var due = DueDateCalculator.Compute(a.DueMode, a.DueDate, a.DueDays, now, tz);
        var dueLocal = TenantZones.ToLocal(due, tz);
        var already = 0;
        if (newUsers.Count > 0)
        {
            Dictionary<Guid, Guid> map;
            Dictionary<Guid, (Learning.Domain.EnrollmentStatus Status, DateTime? CompletedAt)> status;
            if (a.TargetType == AssignmentTargetType.Course)
            {
                map = await enrollments.EnrollManyAsync(a.CourseId!.Value, newUsers, EnrollmentSource.Assigned, due, ct);
                var ids = map.Values.ToList();
                status = await db.Set<Enrollment>().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.UserId, e => (e.Status, e.CompletedAt), ct);
            }
            else
            {
                map = await enrollments.EnrollPathManyAsync(a.LearningPathId!.Value, newUsers, EnrollmentSource.Assigned, due, ct);
                var ids = map.Values.ToList();
                status = await db.Set<PathEnrollment>().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.UserId, e => (e.Status, e.CompletedAt), ct);
            }
            foreach (var uid in newUsers)
            {
                var t = new AssignmentTarget { AssignmentId = id, UserId = uid, AssignedAt = now, DueAt = due, Status = TargetStatus.Assigned };
                if (a.TargetType == AssignmentTargetType.Course) t.EnrollmentId = map[uid]; else t.PathEnrollmentId = map[uid];
                // Đã hoàn thành từ trước (và chưa hết hạn nếu có đào tạo lại) → tính là hoàn thành
                if (status.TryGetValue(uid, out var s) && s.Status == Learning.Domain.EnrollmentStatus.Completed
                    && !RecurrencePolicy.ShouldRenew(s.CompletedAt, a.RecurrenceMonths, now))
                {
                    t.Status = TargetStatus.Completed;
                    t.CompletedAt = s.CompletedAt;
                    already++;
                }
                db.Add(t);
            }
        }
        a.LastSyncedAt = now;
        await db.SaveChangesAsync(ct);
        if (a.NotifyOnAssign && newUsers.Count > 0)
        {
            var link = a.TargetType == AssignmentTargetType.Course ? $"/Learn/Course?id={a.CourseId}" : $"/Learn/Paths?id={a.LearningPathId}";
            var dueText = dueLocal is { } d ? $" Hạn hoàn thành: {d:dd/MM/yyyy}." : "";
            foreach (var uid in newUsers)
                await notifications.NotifyAsync(uid, "Bạn được giao đào tạo mới", $"\"{a.Title}\"{(a.IsMandatory ? " (bắt buộc)" : "")}.{dueText}", link, true,
                    new EmailTemplateData(EmailKinds.TrainingAssigned, new Dictionary<string, string?> { ["DotGiao"] = a.Title, ["BatBuoc"] = a.IsMandatory ? "bắt buộc" : "tự chọn", ["Han"] = dueLocal?.ToString("dd/MM/yyyy") }), ct);
        }
        return new SyncResult(newUsers.Count, already, existing.Count + newUsers.Count);
    }

    public async Task<List<TargetRow>> TargetsAsync(Guid id, CancellationToken ct = default)
    {
        var a = await GetAsync(id, ct);
        var targets = await db.Set<AssignmentTarget>().AsNoTracking().Where(t => t.AssignmentId == id).ToListAsync(ct);
        return await BuildRowsAsync(targets, ct);
    }

    internal async Task<List<TargetRow>> BuildRowsAsync(List<AssignmentTarget> targets, CancellationToken ct)
    {
        var users = (await directory.GetManyAsync(targets.Select(t => t.UserId), ct)).ToDictionary(u => u.Id);
        var enrIds = targets.Where(t => t.EnrollmentId != null).Select(t => t.EnrollmentId!.Value).ToList();
        var pathIds = targets.Where(t => t.PathEnrollmentId != null).Select(t => t.PathEnrollmentId!.Value).ToList();
        var progress = await db.Set<Enrollment>().Where(e => enrIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.ProgressPercent, ct);
        var pathProgress = await db.Set<PathEnrollment>().Where(e => pathIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.ProgressPercent, ct);
        var now = clock.UtcNow;
        return targets.Where(t => users.ContainsKey(t.UserId)).Select(t =>
        {
            var u = users[t.UserId];
            var p = t.EnrollmentId is { } e ? progress.GetValueOrDefault(e) : t.PathEnrollmentId is { } pe ? pathProgress.GetValueOrDefault(pe) : 0;
            if (t.Status == TargetStatus.Completed) p = 100;
            return new TargetRow(t.Id, t.UserId, u.FullName, u.Email, u.DepartmentName, t.Cycle, t.AssignedAt, t.DueAt, t.CompletedAt, p,
                ComplianceCalculator.State(t.Status, t.DueAt, t.CompletedAt, p, now), t.ExemptReason);
        }).OrderBy(r => r.Department).ThenBy(r => r.FullName).ToList();
    }

    public async Task ExemptAsync(Guid targetId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Nhập lý do miễn.");
        var t = await db.Set<AssignmentTarget>().FirstOrDefaultAsync(x => x.Id == targetId, ct) ?? throw new NotFoundException("người được giao");
        t.Status = TargetStatus.Exempt;
        t.ExemptReason = reason.Trim();
        await db.SaveChangesAsync(ct);
    }

    public async Task ExtendDueAsync(Guid targetId, DateTime newDueUtc, CancellationToken ct = default)
    {
        var t = await db.Set<AssignmentTarget>().FirstOrDefaultAsync(x => x.Id == targetId, ct) ?? throw new NotFoundException("người được giao");
        if (t.Status == TargetStatus.Exempt) t.Status = TargetStatus.Assigned;
        t.DueAt = newDueUtc;
        if (t.EnrollmentId is { } eid && await db.Set<Enrollment>().FirstOrDefaultAsync(e => e.Id == eid, ct) is { } enr) enr.DueAt = newDueUtc;
        if (t.PathEnrollmentId is { } pid && await db.Set<PathEnrollment>().FirstOrDefaultAsync(e => e.Id == pid, ct) is { } pe) pe.DueAt = newDueUtc;
        await db.SaveChangesAsync(ct);
    }
}
