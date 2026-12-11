using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Plans;

public sealed class DetailModel(TrainingPlanService plans, UserDirectory directory, ReportExports exports) : PlanPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty] public PlanInput Input { get; set; } = new();
    [BindProperty] public ExpenseInput Expense { get; set; } = new();
    public PlanDetail D { get; private set; } = null!;
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        var p = D.Plan;
        Input = new PlanInput { Year = p.Year, Title = p.Title, DepartmentId = p.DepartmentId, BudgetAmount = p.BudgetAmount, Notes = p.Notes };
        Expense.SpentOn = DateOnly.FromDateTime(Time.ToLocal(DateTime.UtcNow));
    }

    public Task<IActionResult> OnPostUpdateAsync() =>
        RunAsync(async () => { RequireManage(); await plans.SavePlanAsync(Id, Input, Ct); }, Self, "Đã lưu thông tin kế hoạch.", LoadAsync);

    public Task<IActionResult> OnPostSubmitAsync() => Act(() => { RequireManage(); return plans.SubmitAsync(Id, Ct); }, "Đã gửi duyệt kế hoạch.");
    public Task<IActionResult> OnPostApproveAsync(string? note) => Act(() => { RequireApprove(); return plans.ApproveAsync(Id, note, Ct); }, "Đã duyệt kế hoạch.");
    public Task<IActionResult> OnPostRejectAsync(string? note) => Act(() => { RequireApprove(); return plans.RejectAsync(Id, note, Ct); }, "Đã từ chối kế hoạch.");
    public Task<IActionResult> OnPostReopenAsync(string? note) => Act(() => { RequireApprove(); return plans.ReopenAsync(Id, note, Ct); }, "Đã mở lại kế hoạch để điều chỉnh.");
    public Task<IActionResult> OnPostCloseAsync() => Act(() => { RequireManage(); return plans.CloseAsync(Id, Ct); }, "Đã đóng kế hoạch.");
    public Task<IActionResult> OnPostDeleteItemAsync(Guid itemId) => Act(() => { RequireManage(); return plans.DeleteItemAsync(Id, itemId, Ct); }, "Đã xoá hạng mục.");
    public Task<IActionResult> OnPostDeleteExpenseAsync(Guid expenseId) => Act(() => { RequireManage(); return plans.DeleteExpenseAsync(Id, expenseId, Ct); }, "Đã xoá chi phí.");

    public Task<IActionResult> OnPostDeleteAsync() =>
        RunAndRedirectAsync(() => { RequireManage(); return plans.DeletePlanAsync(Id, Ct); }, "Đã xoá kế hoạch.", () => RedirectToPage("Index"));

    public Task<IActionResult> OnPostAddExpenseAsync() =>
        RunAsync(async () => { RequireManage(); await plans.AddExpenseAsync(Id, Expense, Ct); }, () => Redirect($"?id={Id}#expenses"), "Đã ghi nhận chi phí.", LoadAsync);

    public async Task<IActionResult> OnGetXlsxAsync() =>
        File(exports.PlanXlsx(await plans.DetailAsync(Id, Ct)), ReportExports.XlsxMime, exports.FileName("ke-hoach-dao-tao", "xlsx"));

    public async Task<IActionResult> OnGetPdfAsync() =>
        File(exports.PlanPdf(await plans.DetailAsync(Id, Ct)), "application/pdf", exports.FileName("ke-hoach-dao-tao", "pdf"));

    private IActionResult Self() => RedirectToPage(new { id = Id });
    private Task<IActionResult> Act(Func<Task> action, string message) => RunAndRedirectAsync(action, message, Self);

    private async Task LoadAsync()
    {
        D = await plans.DetailAsync(Id, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
    }
}
