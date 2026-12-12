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
    /// <summary>Báo cáo người tham dự sau buổi họp. null = chưa có (họp chưa kết thúc / báo cáo chưa sẵn sàng) hoặc nhà cung cấp không hỗ trợ (Thủ công).</summary>
    Task<IReadOnlyList<ParticipantRecord>?> GetParticipantsAsync(string externalId, CancellationToken ct);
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
    public Guid? InstructorProfileId { get; set; }
    public int? Capacity { get; set; }
    public bool SelfRegistration { get; set; }
    public bool RequireApproval { get; set; }
}

public sealed record AttendeeRow(Guid UserId, string FullName, string? Department, DateTime RegisteredAt, bool Attended, int? AttendedSeconds = null,
    AttendeeStatus Status = AttendeeStatus.Confirmed, int? Rating = null, int? InstructorRating = null, string? Feedback = null);
public sealed record MySession(VirtualSession Session, bool Attended, string? CourseTitle, AttendeeStatus Status = AttendeeStatus.Confirmed, int? Rating = null);

/// <summary>Lớp mở đăng ký hiện cho học viên: số chỗ còn lại và trạng thái đăng ký của chính họ (null = chưa đăng ký).</summary>
public sealed record OpenSession(VirtualSession Session, int Confirmed, int? Free, AttendeeStatus? MyStatus, int WaitlistPosition);

public sealed record SessionFeedback(int Responses, double? AvgRating, double? AvgInstructorRating, List<string> Comments);

/// <summary>Kết quả lấy điểm danh tự động: ai có mặt đủ, ai dưới ngưỡng, ai không khớp email, ai không vào họp.</summary>
public sealed record AttendanceImportResult(int Present, int NewlyMarked, int BelowThreshold, int NoShow, int MinPercent,
    IReadOnlyList<AttendanceMatch> Matches, IReadOnlyList<ParticipantRecord> Unmatched);

public sealed class SessionService(DbContext db, IClock clock, IEnumerable<IVirtualMeetingProvider> providers, UserDirectory directory,
    IEventBus events, INotificationService notifications, InstructorService instructors, ILogger<SessionService> logger, IDistributedLock locks)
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
        var instructorUserId = input.InstructorId;
        if (input.InstructorProfileId is { } ipid)
        {
            var prof = await instructors.GetAsync(ipid, ct);
            if (!prof.IsActive && s.InstructorProfileId != ipid) throw new ValidationException("Giảng viên này đã ngừng hoạt động.");
            if (await instructors.FindConflictAsync(ipid, input.StartAtUtc, input.DurationMinutes, id, ct) is { } clash)
                throw new ValidationException($"Giảng viên {prof.FullName} đã có lớp \"{clash.Title}\" trùng giờ.");
            instructorUserId = prof.UserId ?? input.InstructorId;
        }
        var timeChanged = s.StartAt != input.StartAtUtc || s.DurationMinutes != input.DurationMinutes;
        s.Title = input.Title.Trim(); s.Description = input.Description; s.CourseId = input.CourseId; s.StartAt = input.StartAtUtc;
        s.DurationMinutes = input.DurationMinutes; s.Location = input.Location; s.InstructorId = instructorUserId; s.InstructorProfileId = input.InstructorProfileId; s.Capacity = input.Capacity; s.SelfRegistration = input.SelfRegistration; s.RequireApproval = input.RequireApproval;
        if (string.IsNullOrEmpty(s.CheckInSecret)) s.CheckInSecret = SessionRules.NewSecret();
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
        await using var seatLock = await locks.AcquireAsync($"session:{id}", ct);   // tránh hai người cùng lấy chỗ cuối
        var s = await GetAsync(id, ct);
        var now = clock.UtcNow;
        var added = 0;
        foreach (var w in s.Attendees.Where(a => a.Status != AttendeeStatus.Confirmed && userIds.Contains(a.UserId)).ToList())
        {
            if (s.Capacity is { } cap0 && Confirmed(s) >= cap0) throw new ValidationException($"Lớp đã đủ {cap0} người.");
            w.Status = AttendeeStatus.Confirmed; added++;
        }
        foreach (var uid in userIds.Distinct().Where(u => s.Attendees.All(a => a.UserId != u)))
        {
            if (s.Capacity is { } cap && Confirmed(s) >= cap) throw new ValidationException($"Lớp đã đủ {cap} người.");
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
        var wasConfirmed = a.Status == AttendeeStatus.Confirmed;
        db.Remove(a);
        await db.SaveChangesAsync(ct);
        if (wasConfirmed) await PromoteWaitlistAsync(s, ct);
    }

    /// <summary>Điểm danh: người có mặt được tính hoàn thành bài "Lớp học trực tuyến" của khoá học.</summary>
    public async Task MarkAttendanceAsync(Guid id, IReadOnlyCollection<Guid> attendedUserIds, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        var now = clock.UtcNow;
        var newly = new List<Guid>();
        foreach (var a in s.Attendees.Where(x => x.Status == AttendeeStatus.Confirmed))
        {
            var present = attendedUserIds.Contains(a.UserId);
            if (present && !a.Attended) { a.CheckedInAt = now; newly.Add(a.UserId); }
            a.Attended = present;
        }
        if (s.StartAt < now) s.Status = SessionStatus.Completed;
        var attendedEvents = newly.Select(uid => new SessionAttended(s.TenantId, uid, s.Id, null)).ToList();
        foreach (var e in attendedEvents) events.Stage(e);
        await db.SaveChangesAsync(ct);
        foreach (var e in attendedEvents) await events.PublishAsync(e, ct);
    }

    /// <summary>
    /// Lấy báo cáo tham dự từ Zoom/Teams → đối chiếu email → ai có mặt ≥ minPercent thời lượng lớp thì được điểm danh (không bỏ điểm danh tay đã có).
    /// Báo cáo chưa sẵn sàng → ValidationException (họp chưa kết thúc hoặc cần chờ vài phút).
    /// </summary>
    public async Task<AttendanceImportResult> ImportAttendanceAsync(Guid id, int minPercent = 50, CancellationToken ct = default)
    {
        if (minPercent is < 1 or > 100) throw new ValidationException("Ngưỡng có mặt từ 1 đến 100%.");
        var s = await GetAsync(id, ct);
        if (s.Provider == SessionProvider.Manual || s.ExternalId is null) throw new ValidationException("Chỉ lấy điểm danh tự động cho lớp tạo qua Zoom/Teams. Lớp thủ công hãy điểm danh tay.");
        var provider = providers.FirstOrDefault(p => p.Provider == s.Provider && p.IsConfigured) ?? throw new ValidationException($"Chưa cấu hình tích hợp {s.Provider}.");
        s.AttendanceImportAttemptAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        var participants = await provider.GetParticipantsAsync(s.ExternalId, ct)
            ?? throw new ValidationException("Chưa có báo cáo tham dự từ " + s.Provider + " (buổi họp chưa kết thúc hoặc báo cáo chưa sẵn sàng, thường sau vài phút). Thử lại sau.");
        var users = (await directory.GetManyAsync(s.Attendees.Select(a => a.UserId), ct)).ToDictionary(u => u.Id);
        var candidates = s.Attendees.Where(a => a.Status == AttendeeStatus.Confirmed && users.ContainsKey(a.UserId)).Select(a => new AttendeeCandidate(a.UserId, users[a.UserId].FullName, users[a.UserId].Email)).ToList();
        var instructorEmail = s.InstructorId is { } iid ? (await directory.GetAsync(iid, ct))?.Email : null;
        var eval = AttendanceCalculator.Evaluate(participants, candidates, s.DurationMinutes, minPercent, [instructorEmail]);

        var now = clock.UtcNow;
        var newly = new List<Guid>();
        foreach (var m in eval.Matches)
        {
            var a = s.Attendees.First(x => x.UserId == m.UserId);
            a.AttendedSeconds = m.Seconds;
            if (m.Present && !a.Attended) { a.Attended = true; a.CheckedInAt = now; newly.Add(a.UserId); }
        }
        s.AttendanceImportedAt = now;
        if (s.StartAt.AddMinutes(s.DurationMinutes) < now && s.Status == SessionStatus.Scheduled) s.Status = SessionStatus.Completed;
        var attendedEvents = newly.Select(uid => new SessionAttended(s.TenantId, uid, s.Id, null)).ToList();
        foreach (var e in attendedEvents) events.Stage(e);
        await db.SaveChangesAsync(ct);
        foreach (var e in attendedEvents) await events.PublishAsync(e, ct);
        return new AttendanceImportResult(eval.Matches.Count(m => m.Present), newly.Count, eval.Matches.Count(m => !m.Present), eval.NoShow, minPercent, eval.Matches, eval.Unmatched);
    }

    public async Task<List<AttendeeRow>> AttendeesAsync(Guid id, CancellationToken ct = default)

    {
        var s = await GetAsync(id, ct);
        var users = (await directory.GetManyAsync(s.Attendees.Select(a => a.UserId), ct)).ToDictionary(u => u.Id);
        return s.Attendees.Where(a => users.ContainsKey(a.UserId))
            .Select(a => new AttendeeRow(a.UserId, users[a.UserId].FullName, users[a.UserId].DepartmentName, a.RegisteredAt, a.Attended, a.AttendedSeconds, a.Status, a.Rating, a.InstructorRating, a.Feedback))
            .OrderBy(a => a.FullName).ToList();
    }

    public async Task<List<MySession>> MySessionsAsync(Guid userId, CancellationToken ct = default)
    {
        var sessions = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.Status != SessionStatus.Cancelled && s.Attendees.Any(a => a.UserId == userId))
            .OrderByDescending(s => s.StartAt).Take(100).ToListAsync(ct);
        var courseIds = sessions.Where(s => s.CourseId != null).Select(s => s.CourseId!.Value).ToList();
        var titles = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        return sessions.Select(s => { var me = s.Attendees.First(a => a.UserId == userId); return new MySession(s, me.Attended, s.CourseId is { } c ? titles.GetValueOrDefault(c) : null, me.Status, me.Rating); }).ToList();
    }

    // ---------- Đăng ký tự phục vụ, danh sách chờ, duyệt, điểm danh QR, đánh giá ----------

    private static int Confirmed(VirtualSession s) => s.Attendees.Count(a => a.Status == AttendeeStatus.Confirmed);

    /// <summary>Lớp sắp diễn ra cho phép tự đăng ký, kèm số chỗ còn lại và trạng thái của người xem.</summary>
    public async Task<List<OpenSession>> OpenSessionsAsync(Guid userId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var list = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.SelfRegistration && s.Status == SessionStatus.Scheduled && s.StartAt > now).OrderBy(s => s.StartAt).Take(100).ToListAsync(ct);
        return list.Select(s =>
        {
            var me = s.Attendees.FirstOrDefault(a => a.UserId == userId);
            var wait = me?.Status == AttendeeStatus.Waitlist ? s.Attendees.Where(a => a.Status == AttendeeStatus.Waitlist).OrderBy(a => a.RegisteredAt).ToList().FindIndex(a => a.UserId == userId) + 1 : 0;
            var c = Confirmed(s);
            return new OpenSession(s, c, s.Capacity is null ? null : SessionRules.FreeSeats(s.Capacity, c), me?.Status, wait);
        }).ToList();
    }

    /// <summary>Học viên tự đăng ký: có chỗ → xác nhận (hoặc chờ duyệt nếu lớp yêu cầu); hết chỗ → vào danh sách chờ.</summary>
    public async Task<AttendeeStatus> RegisterAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        await using var seatLock = await locks.AcquireAsync($"session:{sessionId}", ct);   // tránh hai người cùng lấy chỗ cuối
        var s = await GetAsync(sessionId, ct);
        if (!s.SelfRegistration) throw new ForbiddenException("Lớp này không mở đăng ký tự do.");
        if (s.Status != SessionStatus.Scheduled || s.StartAt <= clock.UtcNow) throw new ValidationException("Lớp đã diễn ra hoặc bị huỷ, không đăng ký được.");
        if (s.Attendees.Any(a => a.UserId == userId)) throw new ValidationException("Bạn đã đăng ký lớp này.");
        var user = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        // Không có quản lý để duyệt → bỏ qua bước duyệt (tránh đăng ký kẹt mãi)
        var needApproval = s.RequireApproval && user.ManagerId is not null;
        var status = SessionRules.OnRegister(s.Capacity, Confirmed(s), needApproval);
        s.Attendees.Add(new SessionAttendee { SessionId = s.Id, UserId = userId, RegisteredAt = clock.UtcNow, Status = status });
        await db.SaveChangesAsync(ct);
        if (status == AttendeeStatus.PendingApproval && user.ManagerId is { } m)
            await notifications.NotifyAsync(m, "Có đăng ký lớp học chờ duyệt", $"{user.FullName} đăng ký lớp \"{s.Title}\" ({s.StartAt:dd/MM/yyyy HH:mm} UTC).", "/Learn/Sessions?tab=approve", true, ct);
        return status;
    }

    /// <summary>Huỷ đăng ký (hoặc rời danh sách chờ). Nhả chỗ thì người đầu danh sách chờ được xác nhận và báo ngay.</summary>
    public async Task UnregisterAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var s = await GetAsync(sessionId, ct);
        var a = s.Attendees.FirstOrDefault(x => x.UserId == userId) ?? throw new NotFoundException("đăng ký của bạn");
        if (a.Attended) throw new ValidationException("Bạn đã được điểm danh, không huỷ được.");
        if (s.StartAt <= clock.UtcNow) throw new ValidationException("Lớp đã bắt đầu, không huỷ đăng ký được.");
        var wasConfirmed = a.Status == AttendeeStatus.Confirmed;
        db.Remove(a);
        await db.SaveChangesAsync(ct);
        if (wasConfirmed) await PromoteWaitlistAsync(s, ct);
    }

    /// <summary>Lấp chỗ trống bằng người đầu danh sách chờ (theo thứ tự đăng ký).</summary>
    private async Task PromoteWaitlistAsync(VirtualSession s, CancellationToken ct)
    {
        var promoted = new List<Guid>();
        while (SessionRules.FreeSeats(s.Capacity, Confirmed(s)) > 0 && s.Attendees.Where(a => a.Status == AttendeeStatus.Waitlist).OrderBy(a => a.RegisteredAt).FirstOrDefault() is { } next)
        {
            next.Status = AttendeeStatus.Confirmed; promoted.Add(next.UserId);
        }
        if (promoted.Count == 0) return;
        await db.SaveChangesAsync(ct);
        foreach (var uid in promoted)
            await notifications.NotifyAsync(uid, "Bạn đã có chỗ trong lớp học", $"Lớp \"{s.Title}\" vừa có chỗ trống, đăng ký của bạn đã được xác nhận.", "/Learn/Sessions", true, ct);
    }

    /// <summary>Đăng ký chờ duyệt mà người này được duyệt (cấp dưới của họ, hoặc tất cả nếu có quyền quản lý lớp).</summary>
    public async Task<List<(VirtualSession Session, AttendeeRow Row)>> PendingApprovalsAsync(Guid approverId, bool canManageAll, CancellationToken ct = default)
    {
        var reports = canManageAll ? null : await directory.GetReportIdsAsync(approverId, ct);
        var sessions = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.Status == SessionStatus.Scheduled && s.Attendees.Any(a => a.Status == AttendeeStatus.PendingApproval)).OrderBy(s => s.StartAt).ToListAsync(ct);
        var pend = sessions.SelectMany(s => s.Attendees.Where(a => a.Status == AttendeeStatus.PendingApproval && a.UserId != approverId && (reports is null || reports.Contains(a.UserId))).Select(a => (s, a))).ToList();
        var users = (await directory.GetManyAsync(pend.Select(p => p.a.UserId).Distinct(), ct)).ToDictionary(u => u.Id);
        return pend.Where(p => users.ContainsKey(p.a.UserId))
            .Select(p => (p.s, new AttendeeRow(p.a.UserId, users[p.a.UserId].FullName, users[p.a.UserId].DepartmentName, p.a.RegisteredAt, false, null, p.a.Status))).ToList();
    }

    public async Task DecideRegistrationAsync(Guid approverId, bool canManageAll, Guid sessionId, Guid userId, bool approve, CancellationToken ct = default)
    {
        await using var seatLock = await locks.AcquireAsync($"session:{sessionId}", ct);   // tránh hai người cùng lấy chỗ cuối
        var s = await GetAsync(sessionId, ct);
        var a = s.Attendees.FirstOrDefault(x => x.UserId == userId && x.Status == AttendeeStatus.PendingApproval) ?? throw new NotFoundException("đăng ký chờ duyệt");
        if (userId == approverId) throw new ForbiddenException("Bạn không thể tự duyệt đăng ký của mình.");
        if (!canManageAll && !(await directory.GetReportIdsAsync(approverId, ct)).Contains(userId)) throw new ForbiddenException("Bạn chỉ duyệt được đăng ký của nhân viên cấp dưới.");
        string message;
        if (approve)
        {
            a.Status = SessionRules.OnApproved(s.Capacity, Confirmed(s));
            message = a.Status == AttendeeStatus.Confirmed ? $"Đăng ký lớp \"{s.Title}\" đã được duyệt." : $"Đăng ký lớp \"{s.Title}\" đã được duyệt; lớp đang đầy nên bạn ở danh sách chờ.";
        }
        else { db.Remove(a); message = $"Đăng ký lớp \"{s.Title}\" không được duyệt."; }
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(userId, approve ? "Đăng ký lớp được duyệt" : "Đăng ký lớp không được duyệt", message, "/Learn/Sessions", true, ct);
    }

    /// <summary>Mã điểm danh hiện tại để hiện trên màn hình QR của giảng viên (sinh khoá bí mật nếu lớp cũ chưa có).</summary>
    public async Task<string> CurrentCheckInCodeAsync(Guid sessionId, CancellationToken ct = default)
    {
        var s = await GetAsync(sessionId, ct);
        if (string.IsNullOrEmpty(s.CheckInSecret)) { s.CheckInSecret = SessionRules.NewSecret(); await db.SaveChangesAsync(ct); }
        return SessionRules.CheckInCode(s.CheckInSecret, clock.UtcNow);
    }

    /// <summary>Học viên quét QR: phải là người đã được xác nhận chỗ, mã còn hiệu lực và trong khung giờ điểm danh.</summary>
    public async Task CheckInAsync(Guid userId, Guid sessionId, string? code, CancellationToken ct = default)
    {
        var s = await GetAsync(sessionId, ct);
        if (s.Status != SessionStatus.Scheduled && s.Status != SessionStatus.Completed) throw new ValidationException("Lớp đã bị huỷ.");
        var now = clock.UtcNow;
        if (!SessionRules.InCheckInWindow(s.StartAt, s.DurationMinutes, now)) throw new ValidationException("Chưa đến giờ hoặc đã quá giờ điểm danh của lớp này.");
        if (string.IsNullOrEmpty(s.CheckInSecret) || !SessionRules.IsValidCode(s.CheckInSecret, code, now)) throw new ValidationException("Mã điểm danh không hợp lệ hoặc đã hết hạn. Hãy quét lại mã QR đang hiện trên màn hình.");
        var a = s.Attendees.FirstOrDefault(x => x.UserId == userId) ?? throw new ForbiddenException("Bạn chưa đăng ký lớp này.");
        if (a.Status != AttendeeStatus.Confirmed) throw new ForbiddenException("Đăng ký của bạn chưa được xác nhận chỗ.");
        if (a.Attended) return;
        a.Attended = true; a.CheckedInAt = now;
        var attended = new SessionAttended(s.TenantId, userId, s.Id, null);
        events.Stage(attended);
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(attended, ct);
    }

    /// <summary>Đánh giá lớp (nội dung/tổ chức và giảng viên): chỉ người đã điểm danh.</summary>
    public async Task RateAsync(Guid userId, Guid sessionId, int rating, int? instructorRating, string? feedback, CancellationToken ct = default)
    {
        new Guard().Require(rating is >= 1 and <= 5, "Rating", "Điểm đánh giá từ 1 đến 5.")
            .Require(instructorRating is null or (>= 1 and <= 5), "InstructorRating", "Điểm giảng viên từ 1 đến 5.")
            .MaxLength(feedback, 1000, "Feedback", "Nhận xét").ThrowIfInvalid();
        var s = await GetAsync(sessionId, ct);
        var a = s.Attendees.FirstOrDefault(x => x.UserId == userId) ?? throw new NotFoundException("đăng ký của bạn");
        if (!a.Attended) throw new ValidationException("Chỉ đánh giá được lớp bạn đã tham dự.");
        a.Rating = rating; a.InstructorRating = instructorRating; a.Feedback = string.IsNullOrWhiteSpace(feedback) ? null : feedback.Trim();
        await db.SaveChangesAsync(ct);
    }

    public async Task<SessionFeedback> FeedbackAsync(Guid sessionId, CancellationToken ct = default)
    {
        var s = await GetAsync(sessionId, ct);
        var rated = s.Attendees.Where(a => a.Rating != null).ToList();
        return new SessionFeedback(rated.Count, rated.Count == 0 ? null : Math.Round(rated.Average(a => a.Rating!.Value), 2),
            rated.Where(a => a.InstructorRating != null).Select(a => (double)a.InstructorRating!.Value).DefaultIfEmpty(double.NaN).Average() is var ia && !double.IsNaN(ia) ? Math.Round(ia, 2) : null,
            rated.Where(a => !string.IsNullOrEmpty(a.Feedback)).Select(a => a.Feedback!).ToList());
    }
}
