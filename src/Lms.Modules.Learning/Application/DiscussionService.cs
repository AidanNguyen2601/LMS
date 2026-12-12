using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

public sealed record ThreadRow(Guid Id, string Title, string Author, Guid? LessonId, bool Resolved, int Replies, DateTime LastActivityAt);
public sealed record ReplyRow(Guid Id, Guid UserId, string Author, string Body, bool Accepted, DateTime CreatedAt);
public sealed record ThreadDetail(Guid Id, Guid CourseId, Guid UserId, string Title, string Body, string Author, bool Resolved, DateTime CreatedAt, IReadOnlyList<ReplyRow> Replies);
public sealed record NoteRow(Guid Id, Guid CourseId, Guid LessonId, string LessonTitle, string Text, bool Bookmarked, DateTime UpdatedAt);

/// <summary>Hỏi đáp theo khoá học (học viên ghi danh hỏi/trả lời; quản lý khoá kiểm duyệt) và ghi chú/đánh dấu cá nhân trên bài học.</summary>
public sealed class DiscussionService(DbContext db, IClock clock, UserDirectory directory, INotificationService notifications)
{
    private async Task EnsureCanParticipateAsync(Guid userId, Guid courseId, bool moderator, CancellationToken ct)
    {
        if (!await db.Set<Course>().AnyAsync(c => c.Id == courseId, ct)) throw new NotFoundException("khoá học");
        if (moderator) return;
        if (!await db.Set<Enrollment>().AnyAsync(e => e.CourseId == courseId && e.UserId == userId, ct))
            throw new ForbiddenException("Chỉ học viên đã ghi danh khoá học mới tham gia hỏi đáp.");
    }

    public async Task<List<ThreadRow>> ThreadsAsync(Guid userId, Guid courseId, bool moderator, CancellationToken ct = default)
    {
        await EnsureCanParticipateAsync(userId, courseId, moderator, ct);
        var threads = await db.Set<CourseThread>().AsNoTracking().Where(t => t.CourseId == courseId).OrderByDescending(t => t.LastActivityAt).Take(200).ToListAsync(ct);
        var ids = threads.Select(t => t.Id).ToList();
        var counts = await db.Set<CourseReply>().AsNoTracking().Where(r => ids.Contains(r.ThreadId)).GroupBy(r => r.ThreadId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var users = (await directory.GetManyAsync(threads.Select(t => t.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        return threads.Select(t => new ThreadRow(t.Id, t.Title, users.GetValueOrDefault(t.UserId)?.FullName ?? "—", t.LessonId, t.Resolved, counts.GetValueOrDefault(t.Id), t.LastActivityAt)).ToList();
    }

    public async Task<ThreadDetail> GetAsync(Guid userId, Guid threadId, bool moderator, CancellationToken ct = default)
    {
        var t = await db.Set<CourseThread>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == threadId, ct) ?? throw new NotFoundException("câu hỏi");
        await EnsureCanParticipateAsync(userId, t.CourseId, moderator, ct);
        var replies = await db.Set<CourseReply>().AsNoTracking().Where(r => r.ThreadId == threadId).OrderByDescending(r => r.Accepted).ThenBy(r => r.CreatedAt).ToListAsync(ct);
        var users = (await directory.GetManyAsync(replies.Select(r => r.UserId).Append(t.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        string Name(Guid id) => users.GetValueOrDefault(id)?.FullName ?? "—";
        return new ThreadDetail(t.Id, t.CourseId, t.UserId, t.Title, t.Body, Name(t.UserId), t.Resolved, t.CreatedAt,
            replies.Select(r => new ReplyRow(r.Id, r.UserId, Name(r.UserId), r.Body, r.Accepted, r.CreatedAt)).ToList());
    }

    public async Task<CourseThread> AskAsync(Guid userId, Guid courseId, Guid? lessonId, string title, string body, bool moderator, CancellationToken ct = default)
    {
        new Guard().NotEmpty(title, "title", "Tiêu đề").MaxLength(title, 300, "title", "Tiêu đề").NotEmpty(body, "body", "Nội dung").MaxLength(body, 5000, "body", "Nội dung").ThrowIfInvalid();
        await EnsureCanParticipateAsync(userId, courseId, moderator, ct);
        if (lessonId is { } l && !await db.Set<Lesson>().AnyAsync(x => x.Id == l && x.CourseId == courseId, ct)) throw new ValidationException("Bài học không thuộc khoá học này.");
        var t = new CourseThread { CourseId = courseId, LessonId = lessonId, UserId = userId, Title = title.Trim(), Body = body.Trim(), LastActivityAt = clock.UtcNow };
        db.Add(t);
        await db.SaveChangesAsync(ct);
        // Báo cho chủ khoá học
        var owner = await db.Set<Course>().Where(c => c.Id == courseId).Select(c => new { c.OwnerId, c.Title }).FirstAsync(ct);
        if (owner.OwnerId is { } o && o != userId)
            await notifications.NotifyAsync(o, "Câu hỏi mới trong khoá học", $"Khoá \"{owner.Title}\": {t.Title}", $"/Learn/Discussion?courseId={courseId}&thread={t.Id}", false, ct);
        return t;
    }

    public async Task ReplyAsync(Guid userId, Guid threadId, string body, bool moderator, CancellationToken ct = default)
    {
        new Guard().NotEmpty(body, "body", "Nội dung").MaxLength(body, 5000, "body", "Nội dung").ThrowIfInvalid();
        var t = await db.Set<CourseThread>().FirstOrDefaultAsync(x => x.Id == threadId, ct) ?? throw new NotFoundException("câu hỏi");
        await EnsureCanParticipateAsync(userId, t.CourseId, moderator, ct);
        db.Add(new CourseReply { ThreadId = threadId, UserId = userId, Body = body.Trim() });
        t.LastActivityAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        if (t.UserId != userId)
            await notifications.NotifyAsync(t.UserId, "Có trả lời cho câu hỏi của bạn", t.Title, $"/Learn/Discussion?courseId={t.CourseId}&thread={t.Id}", false, ct);
    }

    /// <summary>Chọn một câu trả lời đúng (người hỏi hoặc quản lý khoá); chọn lại câu đang chọn = bỏ chọn.</summary>
    public async Task AcceptAsync(Guid userId, Guid replyId, bool moderator, CancellationToken ct = default)
    {
        var r = await db.Set<CourseReply>().FirstOrDefaultAsync(x => x.Id == replyId, ct) ?? throw new NotFoundException("câu trả lời");
        var t = await db.Set<CourseThread>().FirstAsync(x => x.Id == r.ThreadId, ct);
        if (t.UserId != userId && !moderator) throw new ForbiddenException("Chỉ người hỏi hoặc quản lý khoá học được chọn câu trả lời đúng.");
        var accept = !r.Accepted;
        foreach (var other in await db.Set<CourseReply>().Where(x => x.ThreadId == t.Id && x.Accepted).ToListAsync(ct)) other.Accepted = false;
        r.Accepted = accept;
        t.Resolved = accept;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Xoá câu hỏi/câu trả lời: người viết xoá của mình, quản lý khoá xoá của mọi người.</summary>
    public async Task DeleteThreadAsync(Guid userId, Guid threadId, bool moderator, CancellationToken ct = default)
    {
        var t = await db.Set<CourseThread>().FirstOrDefaultAsync(x => x.Id == threadId, ct) ?? throw new NotFoundException("câu hỏi");
        if (t.UserId != userId && !moderator) throw new ForbiddenException("Bạn chỉ xoá được câu hỏi của mình.");
        db.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteReplyAsync(Guid userId, Guid replyId, bool moderator, CancellationToken ct = default)
    {
        var r = await db.Set<CourseReply>().FirstOrDefaultAsync(x => x.Id == replyId, ct) ?? throw new NotFoundException("câu trả lời");
        if (r.UserId != userId && !moderator) throw new ForbiddenException("Bạn chỉ xoá được câu trả lời của mình.");
        if (r.Accepted) { var t = await db.Set<CourseThread>().FirstAsync(x => x.Id == r.ThreadId, ct); t.Resolved = false; }
        db.Remove(r);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Ghi chú cá nhân ----------
    public async Task<List<NoteRow>> NotesAsync(Guid userId, Guid? courseId, CancellationToken ct = default)
    {
        var q = db.Set<LessonNote>().AsNoTracking().Where(n => n.UserId == userId);
        if (courseId is { } c) q = q.Where(n => n.CourseId == c);
        return await (from n in q join l in db.Set<Lesson>() on n.LessonId equals l.Id orderby n.UpdatedAt ?? n.CreatedAt descending
                      select new NoteRow(n.Id, n.CourseId, n.LessonId, l.Title, n.Text, n.Bookmarked, n.UpdatedAt ?? n.CreatedAt)).Take(500).ToListAsync(ct);
    }

    /// <summary>Lưu ghi chú của bài học (mỗi người một ghi chú cho mỗi bài). Rỗng và không đánh dấu = xoá.</summary>
    public async Task SaveNoteAsync(Guid userId, Guid courseId, Guid lessonId, string? text, bool bookmarked, CancellationToken ct = default)
    {
        text = text?.Trim() ?? "";
        if (text.Length > 4000) throw new ValidationException("Ghi chú tối đa 4000 ký tự.");
        if (!await db.Set<Lesson>().AnyAsync(l => l.Id == lessonId && l.CourseId == courseId, ct)) throw new NotFoundException("bài học");
        if (!await db.Set<Enrollment>().AnyAsync(e => e.CourseId == courseId && e.UserId == userId, ct)) throw new ForbiddenException("Bạn chưa ghi danh khoá học này.");
        var n = await db.Set<LessonNote>().FirstOrDefaultAsync(x => x.UserId == userId && x.LessonId == lessonId, ct);
        if (text.Length == 0 && !bookmarked) { if (n is not null) db.Remove(n); }
        else
        {
            if (n is null) db.Add(n = new LessonNote { UserId = userId, CourseId = courseId, LessonId = lessonId });
            n.Text = text; n.Bookmarked = bookmarked;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<LessonNote?> NoteForLessonAsync(Guid userId, Guid lessonId, CancellationToken ct = default) =>
        await db.Set<LessonNote>().AsNoTracking().FirstOrDefaultAsync(n => n.UserId == userId && n.LessonId == lessonId, ct);
}
