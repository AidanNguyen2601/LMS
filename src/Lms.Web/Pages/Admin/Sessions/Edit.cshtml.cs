using Lms.Modules.Learning.Application;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Sessions;

[HasPermission(Permissions.SessionsManage)]
public sealed class EditModel(SessionService sessions, CourseAdminService courses, UserService users, InstructorService instructorSvc) : LmsPageModel
{
    public VirtualSession? Session { get; private set; }
    public List<AttendeeRow> Attendees { get; private set; } = [];
    public SessionFeedback? Feedback { get; private set; }
    public List<LookupItem> Courses { get; private set; } = [];
    public List<LookupItem> Users { get; private set; } = [];
    public List<Lms.Modules.Training.Domain.InstructorProfile> Instructors { get; private set; } = [];
    public IReadOnlyList<SessionProvider> Providers => sessions.AvailableProviders;
    public DateTime DefaultStart => DateTime.UtcNow.Date.AddDays(1).AddHours(2);
    [BindProperty] public SessionInput Input { get; set; } = new();
    [BindProperty] public DateTime StartLocal { get; set; }
    [TempData] public string? ImportJson { get; set; }
    public ImportView? Import => string.IsNullOrEmpty(ImportJson) ? null : System.Text.Json.JsonSerializer.Deserialize<ImportView>(ImportJson);

    public async Task OnGetAsync(Guid? id)
    {
        await LoadAsync(id);
        if (id is { } sid) await LoadFormVersionAsync<VirtualSession>(sid);
        if (Session is { } s)
            Input = new SessionInput
            {
                Title = s.Title, Description = s.Description, CourseId = s.CourseId, Provider = s.Provider, StartAtUtc = s.StartAt, DurationMinutes = s.DurationMinutes,
                JoinUrl = s.JoinUrl, Location = s.Location, InstructorId = s.InstructorId, InstructorProfileId = s.InstructorProfileId, Capacity = s.Capacity, SelfRegistration = s.SelfRegistration, RequireApproval = s.RequireApproval,
            };
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid? id)
    {
        Input.StartAtUtc = Time.ToUtc(StartLocal);
        VirtualSession? saved = null;
        ExpectFormVersion<VirtualSession>(id);
        return await RunAsync(async () => saved = await sessions.SaveAsync(id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu lớp học.", () => LoadAsync(id));
    }

    public Task<IActionResult> OnPostCancelAsync(Guid id) =>
        RunAndRedirectAsync(() => sessions.CancelAsync(id, Ct), "Đã huỷ lớp.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostAddAttendeesAsync(Guid id, List<Guid> userIds) =>
        RunAndRedirectAsync(() => sessions.AddAttendeesAsync(id, userIds, Ct), "Đã thêm học viên.", () => RedirectToPage(new { id }));

    public async Task<IActionResult> OnPostInviteCourseAsync(Guid id)
    {
        try { Flash = $"Đã mời {await sessions.InviteCourseEnrolleesAsync(id, Ct)} học viên."; }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; }
        return RedirectToPage(new { id });
    }

    public Task<IActionResult> OnPostRemoveAttendeeAsync(Guid id, Guid userId) =>
        RunAndRedirectAsync(() => sessions.RemoveAttendeeAsync(id, userId, Ct), "Đã bỏ học viên khỏi lớp.", () => RedirectToPage(new { id }));

    /// <summary>Lấy báo cáo tham dự từ Zoom/Teams và điểm danh tự động. Kết quả chi tiết hiển thị sau khi chuyển trang (TempData).</summary>
    public async Task<IActionResult> OnPostImportAsync(Guid id, int minPercent)
    {
        try
        {
            var r = await sessions.ImportAttendanceAsync(id, minPercent, Ct);
            ImportJson = System.Text.Json.JsonSerializer.Serialize(new ImportView(r.Present, r.NewlyMarked, r.BelowThreshold, r.NoShow, r.MinPercent,
                r.Matches.Where(m => !m.Present).Select(m => $"{m.FullName} ({m.Percent}%)").ToList(),
                r.Unmatched.Select(u => $"{(string.IsNullOrEmpty(u.Email) ? u.Name : u.Email)} ({u.DurationSeconds / 60} phút)").ToList()));
            Flash = $"Đã lấy điểm danh: {r.Present} học viên có mặt đủ {r.MinPercent}% thời lượng ({r.NewlyMarked} người mới được ghi nhận).";
        }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; }
        return RedirectToPage(new { id });
    }

    public Task<IActionResult> OnPostDecideAsync(Guid id, Guid userId, bool approve) =>
        RunAndRedirectAsync(() => sessions.DecideRegistrationAsync(UserId, true, id, userId, approve, Ct), approve ? "Đã duyệt đăng ký." : "Đã từ chối đăng ký.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostAttendanceAsync(Guid id, List<Guid> present) =>
        RunAndRedirectAsync(() => sessions.MarkAttendanceAsync(id, present, Ct), "Đã lưu điểm danh.", () => RedirectToPage(new { id }));

    private async Task LoadAsync(Guid? id)
    {
        Courses = await courses.LookupAsync(false, Ct);
        Users = await users.LookupAsync(Ct);
        Instructors = await instructorSvc.LookupAsync(Ct);
        if (id is { } sid)
        {
            Session = await sessions.GetAsync(sid, Ct);
            Attendees = await sessions.AttendeesAsync(sid, Ct);
            Feedback = await sessions.FeedbackAsync(sid, Ct);
        }
    }
}

public sealed record ImportView(int Present, int Newly, int Below, int NoShow, int Min, List<string> BelowNames, List<string> Unmatched);
