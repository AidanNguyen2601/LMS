using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Learn;

/// <summary>Đề xuất đào tạo: nhân viên gửi đề xuất; quản lý trực tiếp (hoặc bộ phận đào tạo) duyệt, có thể ghi chi phí vào kế hoạch ngân sách.</summary>
public sealed class RequestsModel(TrainingRequestService requests, TrainingPlanService plans, LmsDbContext db) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    [BindProperty] public TrainingRequestInput Input { get; set; } = new();
    public List<TrainingRequestRow> Mine { get; private set; } = [];
    public List<TrainingRequestRow> Pending { get; private set; } = [];
    public List<(Guid Id, string Title)> Courses { get; private set; } = [];
    public List<PlanListItem> OpenPlans { get; private set; } = [];
    public bool CanManageAll => CurrentUser.HasPermission(Permissions.TrainingManage);

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostSubmitAsync() =>
        RunAsync(() => requests.SubmitAsync(UserId, Input, Ct), () => RedirectToPage(), "Đã gửi đề xuất. Quản lý trực tiếp sẽ nhận được thông báo.", LoadAsync);

    public Task<IActionResult> OnPostCancelAsync(Guid id) =>
        RunAndRedirectAsync(() => requests.CancelAsync(UserId, id, Ct), "Đã rút đề xuất.", () => RedirectToPage());

    public Task<IActionResult> OnPostDecideAsync(Guid id, bool approve, string? note, Guid? planId, decimal? cost) =>
        RunAndRedirectAsync(() => requests.DecideAsync(UserId, CanManageAll, id, approve, note, planId, cost, Ct),
            approve ? "Đã duyệt đề xuất." : "Đã từ chối đề xuất.", () => RedirectToPage(new { tab = "approve" }));

    private async Task LoadAsync()
    {
        Mine = await requests.MineAsync(UserId, Ct);
        Pending = await requests.PendingForAsync(UserId, CanManageAll, Ct);
        Courses = (await db.Set<Course>().AsNoTracking().Where(c => c.Status == CourseStatus.Published).OrderBy(c => c.Title).Select(c => new { c.Id, c.Title }).ToListAsync(Ct))
            .Select(c => (c.Id, c.Title)).ToList();
        if (Pending.Count > 0 && CanManageAll) OpenPlans = (await plans.ListAsync(null, Ct)).Where(p => p.Status == PlanStatus.Approved).ToList();
    }
}
