using Lms.Modules.Learning.Application;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Training.Application;

public sealed record JobRunSummary(int Synced, int Renewed, int Reminders, int SessionReminders, int Evaluations = 0, int AttendanceImports = 0);

/// <summary>Việc chạy nền theo từng doanh nghiệp (gọi từ worker ở Infrastructure, đã đặt tenant).</summary>
public sealed class TrainingJobs(DbContext db, IClock clock, AssignmentService assignments, EnrollmentService enrollments, UserDirectory directory,
    INotificationService notifications, ITenantContext tenantContext, EvaluationService evaluations, SessionService sessionService, ILogger<TrainingJobs> logger)
{
    public static readonly TimeSpan SyncInterval = TimeSpan.FromHours(1);

    private static EmailTemplateData Email(string kind, params (string Key, string? Value)[] values) =>
        new(kind, values.ToDictionary(v => v.Key, v => v.Value));

    public async Task<JobRunSummary> RunAsync(CancellationToken ct)
    {
        var synced = await AutoSyncAsync(ct);
        var renewed = await RenewRecurringAsync(ct);
        var reminders = await SendRemindersAsync(ct);
        var sessions = await SessionRemindersAsync(ct);
        var evaluationNotices = await evaluations.NotifyDueAsync(ct) + await evaluations.RemindPendingAsync(ct);
        var imports = await AutoImportAttendanceAsync(ct);
        return new JobRunSummary(synced, renewed, reminders, sessions, evaluationNotices, imports);
    }

    private async Task<int> AutoSyncAsync(CancellationToken ct)
    {
        var threshold = clock.UtcNow - SyncInterval;
        var ids = await db.Set<TrainingAssignment>()
            .Where(a => a.Status == AssignmentStatus.Active && a.AutoAssignNewUsers && (a.LastSyncedAt == null || a.LastSyncedAt < threshold))
            .Select(a => a.Id).ToListAsync(ct);
        var added = 0;
        foreach (var id in ids)
        {
            try { added += (await assignments.SyncAsync(id, ct)).Added; }
            catch (Exception ex) { logger.LogWarning(ex, "Đồng bộ đợt giao {Id} lỗi", id); }
        }
        return added;
    }

    private async Task<int> RenewRecurringAsync(CancellationToken ct)
    {
        var tz = await TenantZones.FindAsync(db, tenantContext.TenantId, ct);
        var now = clock.UtcNow;
        var recurring = await db.Set<TrainingAssignment>().Where(a => a.Status == AssignmentStatus.Active && a.RecurrenceMonths != null).ToListAsync(ct);
        var count = 0;
        foreach (var a in recurring)
        {
            var targets = await db.Set<AssignmentTarget>().Where(t => t.AssignmentId == a.Id && t.Status == TargetStatus.Completed).ToListAsync(ct);
            foreach (var t in targets.Where(t => RecurrencePolicy.ShouldRenew(t.CompletedAt, a.RecurrenceMonths, now)))
            {
                var due = RecurrencePolicy.NextDue(t.CompletedAt!.Value, a.RecurrenceMonths!.Value, tz);
                var dueText = $"{TenantZones.ToLocal(due, tz):dd/MM/yyyy}";
                t.Cycle++;
                t.Status = TargetStatus.Assigned;
                t.AssignedAt = now;
                t.DueAt = due;
                t.CompletedAt = null;
                if (t.EnrollmentId is { } eid) await enrollments.ResetForNewCycleAsync(eid, due, ct);
                else if (t.PathEnrollmentId is { } pid) await enrollments.ResetPathForNewCycleAsync(pid, due, ct);
                await db.SaveChangesAsync(ct);
                var link = a.TargetType == AssignmentTargetType.Course ? $"/Learn/Course?id={a.CourseId}" : $"/Learn/Paths?id={a.LearningPathId}";
                await notifications.NotifyAsync(t.UserId, "Đến kỳ đào tạo lại", $"\"{a.Title}\" cần hoàn thành lại trước {dueText}.", link, true,
                    Email(EmailKinds.TrainingRetraining, ("DotGiao", a.Title), ("Han", dueText)), ct);
                count++;
            }
        }
        return count;
    }

    private async Task<int> SendRemindersAsync(CancellationToken ct)
    {
        var tz = await TenantZones.FindAsync(db, tenantContext.TenantId, ct);
        var now = clock.UtcNow;
        var horizon = now.AddDays(31);
        // Chỉ đọc: không theo dõi để mỗi lần NotifyAsync lưu không phải quét hàng chục nghìn bản ghi
        var rows = await (from t in db.Set<AssignmentTarget>().AsNoTracking()
                          join a in db.Set<TrainingAssignment>().AsNoTracking() on t.AssignmentId equals a.Id
                          where a.Status == AssignmentStatus.Active && t.Status == TargetStatus.Assigned && t.DueAt != null && t.DueAt < horizon
                          select new { Target = t, Assignment = a }).ToListAsync(ct);
        if (rows.Count == 0) return 0;
        var users = (await directory.GetManyAsync(rows.Select(r => r.Target.UserId), ct)).ToDictionary(u => u.Id);
        var sentKeys = (await db.Set<ReminderLog>().Where(l => l.SentAt > now.AddDays(-400)).Select(l => l.DedupKey).ToListAsync(ct)).ToHashSet();
        var sent = 0;
        foreach (var r in rows)
        {
            if (!users.TryGetValue(r.Target.UserId, out var user) || !user.IsActive) continue;
            var policy = new ReminderPolicy(TextUtil.ParseIntList(r.Assignment.ReminderDaysBefore), r.Assignment.OverdueReminderEveryDays, r.Assignment.EscalateToManager);
            foreach (var d in ReminderPlanner.Plan(new TargetSnapshot(r.Target.Id, r.Target.Cycle, r.Target.DueAt, false), policy, now))
            {
                if (sentKeys.Contains(d.DedupKey)) continue;
                var link = r.Assignment.CourseId is { } c ? $"/Learn/Course?id={c}" : $"/Learn/Paths?id={r.Assignment.LearningPathId}";
                var due = $"{TenantZones.ToLocal(r.Target.DueAt, tz):dd/MM/yyyy}";
                Guid recipient = user.Id;
                switch (d.Kind)
                {
                    case ReminderKind.DueSoon:
                        await notifications.NotifyAsync(user.Id, "Sắp đến hạn đào tạo", $"\"{r.Assignment.Title}\" cần hoàn thành trước {due}.", link, true,
                            Email(EmailKinds.TrainingDueSoon, ("DotGiao", r.Assignment.Title), ("Han", due)), ct);
                        break;
                    case ReminderKind.Overdue:
                        await notifications.NotifyAsync(user.Id, "Đã quá hạn đào tạo", $"\"{r.Assignment.Title}\" đã quá hạn từ {due}. Vui lòng hoàn thành sớm.", link, true,
                            Email(EmailKinds.TrainingOverdue, ("DotGiao", r.Assignment.Title), ("Han", due)), ct);
                        break;
                    case ReminderKind.ManagerEscalation:
                        if (user.ManagerId is not { } manager) continue;
                        recipient = manager;
                        await notifications.NotifyAsync(manager, "Nhân viên quá hạn đào tạo",
                            $"{user.FullName} chưa hoàn thành \"{r.Assignment.Title}\" (hạn {due}).", "/Reports/Team", true,
                            Email(EmailKinds.TrainingManagerOverdue, ("NhanVien", user.FullName), ("DotGiao", r.Assignment.Title), ("Han", due)), ct);
                        break;
                }
                db.Add(new ReminderLog { TargetId = r.Target.Id, Kind = d.Kind, DedupKey = d.DedupKey, SentAt = now, RecipientUserId = recipient });
                sentKeys.Add(d.DedupKey);
                sent++;
                // Doanh nghiệp đông người: lưu và bỏ theo dõi định kỳ để SaveChanges trong NotifyAsync không chậm dần
                if (sent % 200 == 0) { await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); }
            }
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>Lớp Zoom/Teams đã kết thúc → tự lấy báo cáo tham dự và điểm danh (thử lại mỗi 20 phút trong 48 giờ nếu báo cáo chưa sẵn sàng).</summary>
    private async Task<int> AutoImportAttendanceAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var candidates = await db.Set<VirtualSession>().Where(s => s.Provider != SessionProvider.Manual && s.ExternalId != null && s.Status != SessionStatus.Cancelled
            && s.AttendanceImportedAt == null && s.StartAt > now.AddDays(-3) && s.StartAt < now && s.Attendees.Any())
            .Select(s => new { s.Id, s.StartAt, s.DurationMinutes, s.AttendanceImportAttemptAt, s.Title, s.InstructorId }).ToListAsync(ct);
        var done = 0;
        foreach (var c in candidates.Where(c => AttendanceCalculator.ShouldAutoImport(c.StartAt, c.DurationMinutes, null, c.AttendanceImportAttemptAt, now)))
        {
            try
            {
                var r = await sessionService.ImportAttendanceAsync(c.Id, 50, ct);
                done++;
                if (c.InstructorId is { } instructor)
                    await notifications.NotifyAsync(instructor, "Đã điểm danh tự động", $"Lớp \"{c.Title}\": {r.Present} học viên có mặt đủ {r.MinPercent}% thời lượng, {r.BelowThreshold} chưa đủ, {r.NoShow} không vào họp.",
                        $"/Admin/Sessions/Edit?id={c.Id}", false, ct);
            }
            catch (Lms.SharedKernel.Errors.ValidationException) { /* báo cáo chưa sẵn sàng: thử lại ở lượt sau */ }
            catch (Exception ex) { logger.LogWarning(ex, "Tự điểm danh lớp {Id} lỗi", c.Id); }
        }
        return done;
    }

    private async Task<int> SessionRemindersAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var sessions = await db.Set<VirtualSession>().Include(s => s.Attendees)
            .Where(s => s.Status == SessionStatus.Scheduled && s.StartAt > now && s.StartAt < now.AddHours(24)).ToListAsync(ct);
        var sent = 0;
        var tz = await TenantZones.FindAsync(db, tenantContext.TenantId, ct);
        foreach (var s in sessions)
        {
            foreach (var a in s.Attendees.Where(x => x.Status == AttendeeStatus.Confirmed))
            {
                var key = $"session:{s.Id:N}:{a.UserId:N}:24h";
                if (await db.Set<ReminderLog>().AnyAsync(l => l.DedupKey == key, ct)) continue;
                await notifications.NotifyAsync(a.UserId, "Lớp học trực tuyến sắp diễn ra", $"\"{s.Title}\" bắt đầu lúc {TimeZoneInfo.ConvertTimeFromUtc(s.StartAt, tz):HH:mm dd/MM/yyyy}.", "/Learn/Sessions", true,
                    Email(EmailKinds.SessionUpcoming, ("LopHoc", s.Title), ("ThoiGian", $"{TimeZoneInfo.ConvertTimeFromUtc(s.StartAt, tz):HH:mm dd/MM/yyyy}")), ct);
                db.Add(new ReminderLog { Kind = ReminderKind.SessionUpcoming, DedupKey = key, SentAt = now, RecipientUserId = a.UserId });
                sent++;
            }
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}
