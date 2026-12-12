using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

/// <summary>Lớp học của tôi, lớp mở đăng ký (có chỗ/danh sách chờ), duyệt đăng ký của cấp dưới và đánh giá lớp đã tham dự.</summary>
public sealed class SessionsModel(SessionService sessions) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    public List<MySession> Items { get; private set; } = [];
    public List<OpenSession> Open { get; private set; } = [];
    public List<(VirtualSession Session, AttendeeRow Row)> Pending { get; private set; } = [];
    public bool CanManageAll => CurrentUser.HasPermission(Permissions.SessionsManage);

    public async Task OnGetAsync()
    {
        Items = await sessions.MySessionsAsync(UserId, Ct);
        Open = await sessions.OpenSessionsAsync(UserId, Ct);
        Pending = await sessions.PendingApprovalsAsync(UserId, CanManageAll, Ct);
    }

    public Task<IActionResult> OnPostRegisterAsync(Guid id) =>
        RunAndRedirectAsync(async () =>
        {
            var st = await sessions.RegisterAsync(UserId, id, Ct);
            Flash = st switch { AttendeeStatus.Confirmed => "Đã đăng ký, bạn có chỗ trong lớp.", AttendeeStatus.PendingApproval => "Đã gửi đăng ký, chờ quản lý duyệt.", _ => "Lớp đã đầy, bạn được đưa vào danh sách chờ." };
        }, Flash ?? "Đã đăng ký.", () => RedirectToPage(new { tab = "open" }));

    public Task<IActionResult> OnPostUnregisterAsync(Guid id) =>
        RunAndRedirectAsync(() => sessions.UnregisterAsync(UserId, id, Ct), "Đã huỷ đăng ký.", () => RedirectToPage(new { tab = "open" }));

    public Task<IActionResult> OnPostDecideAsync(Guid id, Guid userId, bool approve) =>
        RunAndRedirectAsync(() => sessions.DecideRegistrationAsync(UserId, CanManageAll, id, userId, approve, Ct), approve ? "Đã duyệt đăng ký." : "Đã từ chối đăng ký.", () => RedirectToPage(new { tab = "approve" }));

    public Task<IActionResult> OnPostRateAsync(Guid id, int rating, int? instructorRating, string? feedback) =>
        RunAndRedirectAsync(() => sessions.RateAsync(UserId, id, rating, instructorRating, feedback, Ct), "Cảm ơn bạn đã đánh giá lớp học.", () => RedirectToPage());
}
