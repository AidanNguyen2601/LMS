using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

/// <summary>Báo cáo tự dựng: chọn nguồn dữ liệu, cột, bộ lọc, gộp nhóm; xem, tải CSV, gửi email định kỳ.</summary>
public sealed class CustomModel(CustomReportService service, UserDirectory directory, ReportExports exports) : LmsPageModel
{
    public const int PreviewRows = 200;

    public List<CustomReport> Reports { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];
    public List<LookupItem> Groups { get; private set; } = [];
    public CustomReport? Current { get; private set; }
    public ReportTable? Table { get; private set; }

    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty(SupportsGet = true)] public ReportDataset Dataset { get; set; }
    [BindProperty] public CustomReportInput Input { get; set; } = new();

    public bool CanOrg => CurrentUser.HasPermission(Permissions.ReportsView);
    private bool CanTeam => CurrentUser.HasPermission(Permissions.ReportsTeam);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanOrg && !CanTeam) return Forbid();
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        if (!CanOrg && !CanTeam) return Forbid();
        if (Id is not { } id) return NotFound();
        var report = await service.GetAsync(id, UserId, Ct);
        var table = await service.RunAsync(report, CanOrg, CanTeam, Ct);
        return File(CustomReportService.ToCsv(table, Loc.Lookup), "text/csv", exports.FileName("bao-cao-tu-dung", "csv"));
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanOrg && !CanTeam) return Forbid();
        var saved = Guid.Empty;
        Input.Id = Id;
        Dataset = Input.Dataset;   // lỗi nhập liệu → hiển thị lại đúng nguồn dữ liệu
        return await RunAsync(async () => saved = await service.SaveAsync(UserId, Input, Ct, CanOrg),
            () => RedirectToPage(new { id = saved }), "Đã lưu báo cáo.", LoadAsync);
    }

    public Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanOrg && !CanTeam) return Task.FromResult<IActionResult>(Forbid());
        return RunAndRedirectAsync(() => service.DeleteAsync(Id ?? Guid.Empty, UserId, Ct), "Đã xoá báo cáo.", () => RedirectToPage(new { id = (Guid?)null }));
    }

    private async Task LoadAsync()
    {
        Reports = await service.MineAsync(UserId, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
        Groups = await directory.GroupsAsync(Ct);
        Current = Reports.FirstOrDefault(r => r.Id == Id);
        if (Current is null) return;
        Dataset = Current.Dataset;
        Table = await service.RunAsync(Current, CanOrg, CanTeam, Ct);
    }
}
