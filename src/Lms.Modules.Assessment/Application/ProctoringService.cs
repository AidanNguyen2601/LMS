using Lms.Modules.Assessment.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

public sealed record ProctorStatus(int Violations, int MaxViolations, bool AutoSubmitted);

public sealed record ProctorReport(ExamAttempt Attempt, Exam Exam, string UserName, IReadOnlyList<AttemptEvent> Events, IReadOnlyList<AttemptSnapshot> Snapshots);

/// <summary>
/// Giám sát khi thi: ghi nhận sự kiện (rời tab/cửa sổ, thoát toàn màn hình, sao chép...), tự nộp khi vượt số lần vi phạm,
/// nhận ảnh camera định kỳ, báo cáo cho giám khảo, xoá ảnh quá hạn lưu.
/// Lưu ý: giám sát trên trình duyệt chỉ có tác dụng răn đe và làm bằng chứng — không thể ngăn tuyệt đối (thí sinh có thể dùng thiết bị khác).
/// </summary>
public sealed class ProctoringService(DbContext db, IClock clock, IFileStorage storage, ITenantContext tenant, AttemptService attempts, UserDirectory directory)
{
    private async Task<(ExamAttempt Attempt, Exam Exam)> LoadOwnAsync(Guid userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await db.Set<ExamAttempt>().FirstOrDefaultAsync(a => a.Id == attemptId, ct) ?? throw new NotFoundException("bài thi");
        if (attempt.UserId != userId) throw new ForbiddenException();
        var exam = await db.Set<Exam>().AsNoTracking().FirstAsync(e => e.Id == attempt.ExamId, ct);
        return (attempt, exam);
    }

    public async Task<ProctorStatus> RecordEventAsync(Guid userId, Guid attemptId, ProctorEventType type, CancellationToken ct = default)
    {
        var (attempt, exam) = await LoadOwnAsync(userId, attemptId, ct);
        var status = new ProctorStatus(attempt.ViolationCount, exam.MaxViolations, false);
        if (!exam.ProctorEnabled || attempt.Status != AttemptStatus.InProgress) return status;
        if (await db.Set<AttemptEvent>().CountAsync(e => e.AttemptId == attemptId, ct) >= ProctorRules.MaxEventsPerAttempt) return status;

        var now = clock.UtcNow;
        var lastLeave = await db.Set<AttemptEvent>().Where(e => e.AttemptId == attemptId && e.Counted && (e.Type == ProctorEventType.TabHidden || e.Type == ProctorEventType.WindowBlur))
            .OrderByDescending(e => e.At).Select(e => (DateTime?)e.At).FirstOrDefaultAsync(ct);
        var counted = ProctorRules.Counts(type, exam.RequireFullscreen, now, lastLeave);
        db.Add(new AttemptEvent { AttemptId = attemptId, Type = type, At = now, Counted = counted });
        if (counted) attempt.ViolationCount++;
        await db.SaveChangesAsync(ct);

        var auto = counted && ProctorRules.ShouldAutoSubmit(attempt.ViolationCount, exam.MaxViolations);
        if (auto) await attempts.SubmitAsync(userId, attemptId, ct);
        return new ProctorStatus(attempt.ViolationCount, exam.MaxViolations, auto);
    }

    /// <summary>Nhận một ảnh JPEG từ camera. Trả về false nếu bỏ qua (gửi quá dày hoặc đã đủ số ảnh).</summary>
    public async Task<bool> AddSnapshotAsync(Guid userId, Guid attemptId, Stream content, long length, CancellationToken ct = default)
    {
        var (attempt, exam) = await LoadOwnAsync(userId, attemptId, ct);
        if (!exam.ProctorEnabled || !exam.CameraSnapshots || attempt.Status != AttemptStatus.InProgress) throw new ValidationException("Bài thi không bật chụp ảnh camera.");
        if (length is <= 0 or > ProctorRules.MaxSnapshotBytes) throw new ValidationException("Ảnh không hợp lệ.");
        var now = clock.UtcNow;
        var recent = await db.Set<AttemptSnapshot>().Where(s => s.AttemptId == attemptId).OrderByDescending(s => s.CapturedAt).Select(s => (DateTime?)s.CapturedAt).FirstOrDefaultAsync(ct);
        if (recent is { } r && now - r < TimeSpan.FromSeconds(20)) return false;
        if (await db.Set<AttemptSnapshot>().CountAsync(s => s.AttemptId == attemptId, ct) >= ProctorRules.MaxSnapshotsPerAttempt) return false;

        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        if (ms.Length > ProctorRules.MaxSnapshotBytes || ImageSniffer.Detect(ms.GetBuffer().AsSpan(0, (int)ms.Length)) != ".jpg")
            throw new ValidationException("Ảnh phải là JPEG.");
        ms.Position = 0;
        var key = await storage.SaveAsync(ms, $"{tenant.TenantId}/proctor/{attemptId}", "snap.jpg", ct);
        db.Add(new AttemptSnapshot { AttemptId = attemptId, FileKey = key, CapturedAt = now, SizeBytes = (int)ms.Length });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ProctorReport> ReportAsync(Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await db.Set<ExamAttempt>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == attemptId, ct) ?? throw new NotFoundException("lượt thi");
        var exam = await db.Set<Exam>().AsNoTracking().FirstAsync(e => e.Id == attempt.ExamId, ct);
        var name = (await directory.GetAsync(attempt.UserId, ct))?.FullName ?? "?";
        var events = await db.Set<AttemptEvent>().AsNoTracking().Where(e => e.AttemptId == attemptId).OrderBy(e => e.At).ToListAsync(ct);
        var snaps = await db.Set<AttemptSnapshot>().AsNoTracking().Where(s => s.AttemptId == attemptId).OrderBy(s => s.CapturedAt).ToListAsync(ct);
        return new ProctorReport(attempt, exam, name, events, snaps);
    }

    /// <summary>Đường dẫn file ảnh để phát cho giám khảo (null nếu không có).</summary>
    public async Task<string?> SnapshotPathAsync(Guid snapshotId, CancellationToken ct = default)
    {
        var key = await db.Set<AttemptSnapshot>().Where(s => s.Id == snapshotId).Select(s => s.FileKey).FirstOrDefaultAsync(ct);
        if (key is null) return null;
        var path = storage.GetPhysicalPath(key);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Job nền: xoá ảnh camera quá thời hạn lưu (bảo vệ dữ liệu cá nhân). Trả về số ảnh đã xoá.</summary>
    public async Task<int> PurgeOldSnapshotsAsync(int retentionDays, CancellationToken ct = default)
    {
        if (retentionDays <= 0) return 0;
        var cutoff = clock.UtcNow.AddDays(-retentionDays);
        var old = await db.Set<AttemptSnapshot>().Where(s => s.CapturedAt < cutoff).OrderBy(s => s.CapturedAt).Take(500).ToListAsync(ct);
        foreach (var s in old) await storage.DeleteAsync(s.FileKey, ct);
        db.RemoveRange(old);
        await db.SaveChangesAsync(ct);
        return old.Count;
    }
}
