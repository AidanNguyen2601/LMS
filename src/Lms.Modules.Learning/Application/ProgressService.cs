using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Theo dõi tiến độ học: mở bài, xem video, đánh dấu hoàn thành, tự hoàn thành khoá khi đủ bài bắt buộc.</summary>
public sealed class ProgressService(DbContext db, IClock clock, IEventBus events, LearnerService learner)
{
    /// <summary>
    /// Bài có mở với người học không (đã ghi danh khoá, đã qua các bài bắt buộc phía trước, không bị khoá theo lộ trình)? Chỉ đọc, không ghi tiến độ.
    /// Trả null nếu học được, ngược lại là lý do (tiếng Việt).
    /// </summary>
    public async Task<string?> LessonBlockReasonAsync(Guid userId, Guid lessonId, CancellationToken ct = default)
    {
        var lesson = await db.Set<Lesson>().AsNoTracking().FirstOrDefaultAsync(l => l.Id == lessonId, ct);
        if (lesson is null) return "Không tìm thấy bài giảng.";
        var course = await db.Set<Course>().AsNoTracking().Include(c => c.Sections).Include(c => c.Lessons).Include(c => c.Category).FirstAsync(c => c.Id == lesson.CourseId, ct);
        var enrollment = await db.Set<Enrollment>().AsNoTracking().FirstOrDefaultAsync(e => e.CourseId == course.Id && e.UserId == userId, ct);
        if (enrollment is null) return "Bạn cần ghi danh khoá học trước khi học.";
        var progressList = await db.Set<LessonProgress>().AsNoTracking().Where(p => p.EnrollmentId == enrollment.Id).ToListAsync(ct);
        var pathLock = await learner.PathLockAsync(userId, course.Id, ct);
        var detail = LearnerService.BuildDetail(course, enrollment, progressList, false, pathLock);
        var current = detail.Sections.SelectMany(s => s.Lessons).First(l => l.Id == lessonId);
        return current.Unlocked ? null : pathLock ?? "Bài này chưa mở. Hãy hoàn thành các bài bắt buộc phía trước.";
    }

    public async Task<PlayerModel> OpenLessonAsync(Guid userId, Guid courseId, Guid lessonId, bool canManage, CancellationToken ct = default)
    {
        var course = await db.Set<Course>().Include(c => c.Sections).Include(c => c.Lessons).Include(c => c.Category)
            .FirstOrDefaultAsync(c => c.Id == courseId, ct) ?? throw new NotFoundException("khoá học");
        var lesson = course.Lessons.FirstOrDefault(l => l.Id == lessonId) ?? throw new NotFoundException("bài giảng");
        var enrollment = await db.Set<Enrollment>().FirstOrDefaultAsync(e => e.CourseId == courseId && e.UserId == userId, ct);
        if (enrollment is null && !lesson.IsPreview && !canManage) throw new ForbiddenException("Bạn cần ghi danh khoá học trước khi học.");
        var progressList = enrollment is null ? [] : await db.Set<LessonProgress>().Where(p => p.EnrollmentId == enrollment.Id).ToListAsync(ct);
        var pathLock = canManage || lesson.IsPreview ? null : await learner.PathLockAsync(userId, courseId, ct);
        var detail = LearnerService.BuildDetail(course, enrollment, progressList, canManage, pathLock);
        var outline = detail.Sections.SelectMany(s => s.Lessons).ToList();
        var current = outline.First(l => l.Id == lessonId);
        if (!current.Unlocked) throw new ForbiddenException(pathLock ?? "Bài này chưa mở. Hãy hoàn thành các bài bắt buộc phía trước.");

        LessonProgress? progress = null;
        var now = clock.UtcNow;
        if (enrollment is not null)
        {
            progress = progressList.FirstOrDefault(p => p.LessonId == lessonId);
            if (progress is null)
            {
                progress = new LessonProgress { EnrollmentId = enrollment.Id, UserId = userId, LessonId = lessonId, Status = EnrollmentStatus.InProgress, LastAccessedAt = now };
                db.Add(progress);
            }
            progress.LastAccessedAt = now;
            if (progress.Status == EnrollmentStatus.NotStarted) progress.Status = EnrollmentStatus.InProgress;
            enrollment.LastAccessedAt = now;
            enrollment.LastLessonId = lessonId;
            if (enrollment.Status == EnrollmentStatus.NotStarted) { enrollment.Status = EnrollmentStatus.InProgress; enrollment.StartedAt = now; }
            await db.SaveChangesAsync(ct);
        }
        var idx = outline.FindIndex(l => l.Id == lessonId);
        var package = lesson.PackageId is { } pid ? await db.Set<ContentPackage>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct) : null;
        return new PlayerModel(detail, lesson, progress, idx > 0 ? outline[idx - 1].Id : null, idx < outline.Count - 1 ? outline[idx + 1].Id : null,
            package, enrollment is not null);
    }

    /// <summary>Video gửi tiến độ định kỳ (mỗi ~15 giây). Hoàn thành khi xem đủ MinWatchPercent.</summary>
    public async Task<int> RecordVideoAsync(Guid userId, Guid lessonId, int positionSeconds, int durationSeconds, int secondsWatched, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(userId, lessonId, ct);
        var (enrollment, lesson, progress) = await LoadAsync(userId, lessonId, ct);
        if (lesson.Type != LessonType.Video) throw new ValidationException("Bài không phải video.");
        var now = clock.UtcNow;
        var elapsed = (int)Math.Ceiling((now - progress.LastAccessedAt).TotalSeconds);
        progress.MaxPositionSeconds = ProgressCalculator.AdvanceMaxPosition(progress.MaxPositionSeconds, positionSeconds, Math.Min(elapsed, secondsWatched + 5));
        progress.PositionSeconds = Math.Max(0, positionSeconds);
        if (durationSeconds > 0) progress.DurationSeconds = durationSeconds;
        progress.TimeSpentSeconds += Math.Clamp(secondsWatched, 0, 120);
        progress.LastAccessedAt = now;
        if (progress.Status != EnrollmentStatus.Completed)
            progress.ProgressPercent = ProgressCalculator.VideoPercent(progress.MaxPositionSeconds, progress.DurationSeconds);
        await db.SaveChangesAsync(ct);
        if (progress.Status != EnrollmentStatus.Completed && progress.DurationSeconds > 0 && progress.ProgressPercent >= lesson.MinWatchPercent)
            await CompleteAsync(enrollment, lesson, progress, ct);
        return progress.ProgressPercent;
    }

    /// <summary>Học viên tự đánh dấu hoàn thành: chỉ áp dụng bài đọc, tài liệu, liên kết.</summary>
    public async Task MarkCompleteAsync(Guid userId, Guid lessonId, CancellationToken ct = default)
    {
        await EnsureUnlockedAsync(userId, lessonId, ct);
        var (enrollment, lesson, progress) = await LoadAsync(userId, lessonId, ct);
        if (lesson.Type is not (LessonType.Text or LessonType.Document or LessonType.ExternalLink)
            && !(lesson.Type == LessonType.Video && lesson.MinWatchPercent == 0))
            throw new ValidationException("Bài này tự hoàn thành khi bạn học xong (xem video, làm bài thi, gói SCORM hoặc điểm danh lớp học).");
        await CompleteAsync(enrollment, lesson, progress, ct);
    }

    public async Task AddTimeAsync(Guid userId, Guid lessonId, int seconds, CancellationToken ct = default)
    {
        var (_, _, progress) = await LoadAsync(userId, lessonId, ct);
        progress.TimeSpentSeconds += Math.Clamp(seconds, 0, 300);
        progress.LastAccessedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Dùng nội bộ (SCORM, xAPI, bài thi đạt, điểm danh lớp học).</summary>
    public async Task CompleteByIdAsync(Guid userId, Guid lessonId, CancellationToken ct = default)
    {
        var (enrollment, lesson, progress) = await LoadAsync(userId, lessonId, ct);
        await CompleteAsync(enrollment, lesson, progress, ct);
    }

    /// <summary>Học viên tự gửi tiến độ/hoàn thành: bài phải đang mở (đã qua các bài bắt buộc trước, lộ trình) — chặn gọi thẳng API để vượt thứ tự học.</summary>
    private async Task EnsureUnlockedAsync(Guid userId, Guid lessonId, CancellationToken ct)
    {
        if (await LessonBlockReasonAsync(userId, lessonId, ct) is { } reason) throw new ForbiddenException(reason);
    }

    private async Task<(Enrollment, Lesson, LessonProgress)> LoadAsync(Guid userId, Guid lessonId, CancellationToken ct)
    {
        var lesson = await db.Set<Lesson>().FirstOrDefaultAsync(l => l.Id == lessonId, ct) ?? throw new NotFoundException("bài giảng");
        var enrollment = await db.Set<Enrollment>().FirstOrDefaultAsync(e => e.CourseId == lesson.CourseId && e.UserId == userId, ct)
                         ?? throw new ForbiddenException("Bạn chưa ghi danh khoá học này.");
        var progress = await db.Set<LessonProgress>().FirstOrDefaultAsync(p => p.EnrollmentId == enrollment.Id && p.LessonId == lessonId, ct);
        if (progress is null)
        {
            progress = new LessonProgress { EnrollmentId = enrollment.Id, UserId = userId, LessonId = lessonId, Status = EnrollmentStatus.InProgress, LastAccessedAt = clock.UtcNow };
            db.Add(progress);
        }
        return (enrollment, lesson, progress);
    }

    private async Task CompleteAsync(Enrollment enrollment, Lesson lesson, LessonProgress progress, CancellationToken ct)
    {
        if (progress.Status == EnrollmentStatus.Completed) { await db.SaveChangesAsync(ct); return; }
        var now = clock.UtcNow;
        progress.Status = EnrollmentStatus.Completed;
        progress.ProgressPercent = 100;
        progress.CompletedAt = now;
        if (enrollment.Status == EnrollmentStatus.NotStarted) { enrollment.Status = EnrollmentStatus.InProgress; enrollment.StartedAt = now; }
        var lessonDone = new LessonCompleted(enrollment.TenantId, enrollment.UserId, enrollment.CourseId, lesson.Id);
        events.Stage(lessonDone);
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(lessonDone, ct);
        await RecalculateAsync(enrollment, ct);
    }

    /// <summary>Tính lại % khoá học; nếu đủ điều kiện thì ghi nhận hoàn thành + phát sự kiện CourseCompleted.</summary>
    public async Task RecalculateAsync(Enrollment enrollment, CancellationToken ct = default)
    {
        var lessons = await db.Set<Lesson>().Where(l => l.CourseId == enrollment.CourseId).Select(l => new LessonRef(l.Id, l.IsRequired)).ToListAsync(ct);
        var completed = (await db.Set<LessonProgress>().Where(p => p.EnrollmentId == enrollment.Id && p.Status == EnrollmentStatus.Completed)
            .Select(p => p.LessonId).ToListAsync(ct)).ToHashSet();
        enrollment.ProgressPercent = ProgressCalculator.Percent(lessons, completed);
        if (enrollment.Status == EnrollmentStatus.Completed || !ProgressCalculator.IsCourseComplete(lessons, completed))
        {
            await db.SaveChangesAsync(ct);
            return;
        }
        var course = await db.Set<Course>().FirstAsync(c => c.Id == enrollment.CourseId, ct);
        var now = clock.UtcNow;
        enrollment.Status = EnrollmentStatus.Completed;
        enrollment.CompletedAt = now;
        enrollment.ProgressPercent = 100;
        var score = await db.Set<ScormRuntime>().Where(s => s.UserId == enrollment.UserId && s.ScoreRaw != null
                && db.Set<Lesson>().Any(l => l.Id == s.LessonId && l.CourseId == enrollment.CourseId))
            .Select(s => s.ScoreRaw).AverageAsync(ct);
        var completion = new CourseCompletion
        {
            UserId = enrollment.UserId, CourseId = enrollment.CourseId, EnrollmentId = enrollment.Id, Cycle = enrollment.Cycle, CompletedAt = now,
            Score = score is null ? null : Math.Round(score.Value, 2),
            ExpiresAt = course.CertificateValidityMonths is { } m ? now.AddMonths(m) : null,
        };
        db.Add(completion);
        var courseDone = new CourseCompleted(enrollment.TenantId, enrollment.UserId, enrollment.CourseId, enrollment.Id, completion.Id, now, completion.Score);
        events.Stage(courseDone);
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(courseDone, ct);
    }
}
