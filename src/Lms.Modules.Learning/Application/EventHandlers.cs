using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Thi đạt → hoàn thành các bài thi gắn đề này trong khoá học mà học viên đã ghi danh.</summary>
internal sealed class ExamPassedHandler(DbContext db, ProgressService progress) : IEventHandler<ExamPassed>
{
    public async Task HandleAsync(ExamPassed e, CancellationToken ct)
    {
        var lessons = await db.Set<Lesson>().Where(l => l.ExamId == e.ExamId && l.Type == LessonType.Exam)
            .Where(l => db.Set<Enrollment>().Any(en => en.CourseId == l.CourseId && en.UserId == e.UserId))
            .Select(l => l.Id).ToListAsync(ct);
        foreach (var id in lessons) await progress.CompleteByIdAsync(e.UserId, id, ct);
    }
}

/// <summary>Được điểm danh lớp trực tuyến → hoàn thành bài "Lớp học trực tuyến".</summary>
internal sealed class SessionAttendedHandler(DbContext db, ProgressService progress) : IEventHandler<SessionAttended>
{
    public async Task HandleAsync(SessionAttended e, CancellationToken ct)
    {
        var lessons = await db.Set<Lesson>().Where(l => l.Type == LessonType.LiveSession && (l.SessionId == e.SessionId || l.Id == e.LessonId))
            .Where(l => db.Set<Enrollment>().Any(en => en.CourseId == l.CourseId && en.UserId == e.UserId))
            .Select(l => l.Id).ToListAsync(ct);
        foreach (var id in lessons) await progress.CompleteByIdAsync(e.UserId, id, ct);
    }
}

/// <summary>Hoàn thành khoá → cập nhật tiến độ lộ trình.</summary>
internal sealed class CourseCompletedPathHandler(LearningPathService paths) : IEventHandler<CourseCompleted>
{
    public Task HandleAsync(CourseCompleted e, CancellationToken ct) => paths.RecalculateForUserAsync(e.UserId, e.CourseId, ct);
}
