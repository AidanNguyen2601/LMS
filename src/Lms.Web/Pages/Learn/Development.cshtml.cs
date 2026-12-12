using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Learn;

/// <summary>Kế hoạch phát triển cá nhân (IDP): đặt mục tiêu theo năm, gửi quản lý duyệt, theo dõi tiến độ; quản lý duyệt kế hoạch của cấp dưới.</summary>
public sealed class DevelopmentModel(DevelopmentPlanService plans, LmsDbContext db) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty] public GoalInput Input { get; set; } = new();
    public int CurrentYear => Year ?? Time.ToLocal(DateTime.UtcNow).Year;
    public DevelopmentView Mine { get; private set; } = null!;
    public List<DevelopmentView> Pending { get; private set; } = [];
    public List<(Guid Id, string Title)> Courses { get; private set; } = [];
    private bool All => CurrentUser.HasPermission(Permissions.TrainingManage);

    public async Task OnGetAsync() => await LoadAsync();

    private Task<IActionResult> Act(Func<Task> action, string ok, int? year = null, string? tab = null) =>
        RunAndRedirectAsync(action, ok, () => RedirectToPage(new { year = year ?? CurrentYear, tab }));

    public Task<IActionResult> OnPostAddAsync(Guid planId) => Act(() => plans.AddGoalAsync(UserId, planId, Input, Ct), "Đã thêm mục tiêu.");
    public Task<IActionResult> OnPostFromGapsAsync(Guid planId) =>
        Act(async () => Flash = (await plans.AddFromGapsAsync(UserId, planId, Ct)) switch { 0 => "Không có khoảng cách năng lực nào cần thêm.", var n => $"Đã thêm {n} mục tiêu từ khoảng cách năng lực." }, Flash ?? "");
    public Task<IActionResult> OnPostRemoveAsync(Guid planId, Guid goalId) => Act(() => plans.RemoveGoalAsync(UserId, planId, goalId, Ct), "Đã xoá mục tiêu.");
    public Task<IActionResult> OnPostProgressAsync(Guid planId, Guid goalId, DevelopmentGoalStatus status, string? note) => Act(() => plans.UpdateProgressAsync(UserId, planId, goalId, status, note, Ct), "Đã cập nhật tiến độ.");
    public Task<IActionResult> OnPostSubmitAsync(Guid planId) => Act(() => plans.SubmitAsync(UserId, planId, Ct), "Đã gửi kế hoạch cho quản lý duyệt.");
    public Task<IActionResult> OnPostDecideAsync(Guid planId, bool approve, string? note) =>
        Act(() => plans.DecideAsync(UserId, All, planId, approve, note, Ct), approve ? "Đã duyệt kế hoạch." : "Đã trả kế hoạch để chỉnh sửa.", tab: "approve");

    private async Task LoadAsync()
    {
        Mine = await plans.MineAsync(UserId, CurrentYear, Ct);
        Pending = await plans.PendingForAsync(UserId, All, Ct);
        Courses = (await db.Set<Course>().AsNoTracking().Where(c => c.Status == CourseStatus.Published).OrderBy(c => c.Title).Select(c => new { c.Id, c.Title }).ToListAsync(Ct)).Select(c => (c.Id, c.Title)).ToList();
    }
}
