using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Training.Application;

public sealed record MeetingRequest(string Topic, DateTime StartUtc, int DurationMinutes, string? Agenda);
public sealed record MeetingInfo(string ExternalId, string JoinUrl, string? HostUrl);

/// <summary>Tích hợp tạo phòng họp. Bản cài sẵn: Zoom (Server-to-Server OAuth), Microsoft Teams (Graph API), Thủ công (dán link).</summary>
public interface IVirtualMeetingProvider
{
    SessionProvider Provider { get; }
    bool IsConfigured { get; }
    Task<MeetingInfo> CreateMeetingAsync(MeetingRequest request, CancellationToken ct);
    Task CancelMeetingAsync(string externalId, CancellationToken ct);
}

public sealed class SessionInput
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid? CourseId { get; set; }
    public SessionProvider Provider { get; set; } = SessionProvider.Manual;
    public DateTime StartAtUtc { get; set; }
    public int DurationMinutes { get; set; } = 60;
    public string? JoinUrl { get; set; }
    public string? Location { get; set; }
    public Guid? InstructorId { get; set; }
    public int? Capacity { get; set; }
}

public sealed record AttendeeRow(Guid UserId, string FullName, string? Department, DateTime RegisteredAt, bool Attended);
public sealed record MySession(VirtualSession Session, bool Attended, string? CourseTitle);

public sealed class SessionService(DbContext db, IClock clock, IEnumerable<IVirtualMeetingProvider> providers, UserDirectory directory,
    IEventBus events, INotificationService notifications, ILogger<SessionService> logger)
{
    public IReadOnlyList<SessionProvider> AvailableProviders =>
        [SessionProvider.Manual, .. providers.Where(p => p.IsConfigured && p.Provider != SessionProvider.Manual).Select(p => p.Provider)];

    public Task<List<VirtualSession>> ListAsync(bool upcoming, CancellationToken ct = default)
    {
        var now = clock.UtcNow.AddHours(-12);
        var q = db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees).AsQueryable();
        q = upcoming ? q.Where(s => s.StartAt >= now).OrderBy(s => s.StartAt) : q.Where(s => s.StartAt < now).OrderByDescending(s => s.StartAt);
        return q.Take(200).ToListAsync(ct);
    }

    public Task<List<Organization.Application.LookupItem>> LookupAsync(CancellationToken ct = default) =>
        db.Set<VirtualSession>().Where(s => s.Status != SessionStatus.Cancelled).OrderByDescending(s => s.StartAt)
            .Select(s => new Organization.Application.LookupItem(s.Id, s.Title)).Take(200).ToListAsync(ct);

    public async Task<VirtualSession> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<VirtualSession>().Include(s => s.Attendees).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("lớp học");

    public async Task<VirtualSession> SaveAsync(Guid? id, SessionInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, nameof(input.Title), "Tên lớp")
            .Require(input.DurationMinutes is > 0 and <= 1440, nameof(input.DurationMinutes), "Thời lượng 1–1440 phút.")
            .Require(input.Provider != SessionProvider.Manual || string.IsNullOrWhiteSpace(input.JoinUrl) || Uri.IsWellFormedUriString(input.JoinUrl, UriKind.Absolute),
                nameof(input.JoinUrl), "Link tham gia không hợp lệ.")
            .ThrowIfInvalid();
        var s = id is { } e ? await GetAsync(e, ct) : new VirtualSession();
        var timeChanged = s.StartAt != input.StartAtUtc || s.DurationMinutes != input.DurationMinutes;
        s.Title = input.Title.Trim(); s.Description = input.Description; s.CourseId = input.CourseId; s.StartAt = input.StartAtUtc;
        s.DurationMinutes = input.DurationMinutes; s.Location = input.Location; s.InstructorId = input.InstructorId; s.Capacity = input.Capacity;
        if (input.Provider == SessionProvider.Manual) { s.Provider = SessionProvider.Manual; s.JoinUrl = input.JoinUrl?.Trim(); }
        else if (s.Provider != input.Provider || s.ExternalId is null || timeChanged)
        {
            var provider = providers.FirstOrDefault(p => p.Provider == input.Provider && p.IsConfigured)
                           ?? throw new ValidationException($"Chưa cấu hình tích hợp {input.Provider}. Xem phần Zoom/Teams trong README.");
            var meeting = await provider.CreateMeetingAsync(new MeetingRequest(s.Title, s.StartAt, s.DurationMinutes, s.Description), ct);
            if (s.ExternalId is { } old && s.Provider == input.Provider)
            {
                try { await provider.CancelMeetingAsync(old, ct); } catch (Exception ex) { logger.LogWarning(ex, "Không huỷ được phòng họp cũ {Id}", old); }
            }
            s.Provider = input.Provider; s.ExternalId = meeting.ExternalId; s.JoinUrl = meeting.JoinUrl; s.HostUrl = meeting.HostUrl;
        }
        if (id is null) db.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    public async Task CancelAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        s.Status = SessionStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        if (s.ExternalId is { } ext && providers.FirstOrDefault(p => p.Provider == s.Provider && p.IsConfigured) is { } provider)
        {
            try { await provider.CancelMeetingAsync(ext, ct); } catch (Exception ex) { logger.LogWarning(ex, "Không huỷ được phòng họp {Id}", ext); }
        }
        foreach (var a in s.Attendees)
            await notifications.NotifyAsync(a.UserId, "Lớp học bị huỷ", $"Lớp \"{s.Title}\" đã bị huỷ.", "/Learn/Sessions", true, ct);
    }

    public async Task<int> AddAttendeesAsync(Guid id, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        var now = clock.UtcNow;
        var added = 0;
        foreach (var uid in userIds.Distinct().Where(u => s.Attendees.All(a => a.UserId != u)))
        {
            if (s.Capacity is { } cap && s.Attendees.Count >= cap) throw new ValidationException($"Lớp đã đủ {cap} người.");
            s.Attendees.Add(new SessionAttendee { SessionId = id, UserId = uid, RegisteredAt = now });
            added++;
        }
        await db.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>Mời toàn bộ học viên đã ghi danh khoá học gắn với lớp.</summary>
    public async Task<int> InviteCourseEnrolleesAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        if (s.CourseId is not { } cid) throw new ValidationException("Lớp chưa gắn khoá học.");
        var users = await db.Set<Enrollment>().Where(e => e.CourseId == cid && e.Status != EnrollmentStatus.Completed).Select(e => e.UserId).ToListAsync(ct);
        return await AddAttendeesAsync(id, users, ct);
    }

    public async Task RemoveAttendeeAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        var a = s.Attendees.FirstOrDefault(x => x.UserId == userId) ?? throw new NotFoundException("học viên trong lớp");
        db.Remove(a);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Điểm danh: người có mặt được tính hoàn thành bài "Lớp học trực tuyến" của khoá học.</summary>
    public async Task MarkAttendanceAsync(Guid id, IReadOnlyCollection<Guid> attendedUserIds, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        var now = clock.UtcNow;
        var newly = new List<Guid>();
        foreach (var a in s.Attendees)
        {
            var present = attendedUserIds.Contains(a.UserId);
            if (present && !a.Attended) { a.CheckedInAt = now; newly.Add(a.UserId); }
            a.Attended = present;
        }
        if (s.StartAt < now) s.Status = SessionStatus.Completed;
        await db.SaveChangesAsync(ct);
        foreach (var uid in newly) await events.PublishAsync(new SessionAttended(s.TenantId, uid, s.Id, null), ct);
    }

    public async Task<List<AttendeeRow>> AttendeesAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        var users = (await directory.GetManyAsync(s.Attendees.Select(a => a.UserId), ct)).ToDictionary(u => u.Id);
        return s.Attendees.Where(a => users.ContainsKey(a.UserId))
            .Select(a => new AttendeeRow(a.UserId, users[a.UserId].FullName, users[a.UserId].DepartmentName, a.RegisteredAt, a.Attended))
            .OrderBy(a => a.FullName).ToList();
    }

    public async Task<List<MySession>> MySessionsAsync(Guid userId, CancellationToken ct = default)
    {
        var sessions = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.Status != SessionStatus.Cancelled && s.Attendees.Any(a => a.UserId == userId))
            .OrderByDescending(s => s.StartAt).Take(100).ToListAsync(ct);
        var courseIds = sessions.Where(s => s.CourseId != null).Select(s => s.CourseId!.Value).ToList();
        var titles = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        return sessions.Select(s => new MySession(s, s.Attendees.First(a => a.UserId == userId).Attended, s.CourseId is { } c ? titles.GetValueOrDefault(c) : null)).ToList();
    }
}
