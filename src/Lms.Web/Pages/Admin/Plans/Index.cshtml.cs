using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Plans;

public sealed class IndexModel(TrainingPlanService plans, UserDirectory directory) : PlanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty] public PlanInput Input { get; set; } = new();
    public List<PlanListItem> Items { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        Guid id = default;
        return await RunAsync(async () => { RequireManage(); id = (await plans.SavePlanAsync(null, Input, Ct)).Id; },
            () => RedirectToPage("Detail", new { id }), "Đã tạo kế hoạch. Thêm các hạng mục đào tạo rồi gửi duyệt.", LoadAsync);
    }

    private async Task LoadAsync()
    {
        Items = await plans.ListAsync(Year, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
    }
}
