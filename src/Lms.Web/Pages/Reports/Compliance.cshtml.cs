using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

[HasPermission(Permissions.ReportsView)]
public sealed class ComplianceModel(ComplianceReportService reports, AssignmentService assignments, UserDirectory directory) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? AssignmentId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? DepartmentId { get; set; }
    public ComplianceReport Report { get; private set; } = null!;
    public List<AssignmentListItem> Assignments { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Assignments = (await assignments.ListAsync(Ct)).Where(a => a.IsMandatory).ToList();
        Departments = await directory.DepartmentsAsync(Ct);
        Report = await reports.BuildAsync(new ComplianceFilter(AssignmentId, DepartmentId), Ct);
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        var r = await reports.BuildAsync(new ComplianceFilter(AssignmentId, DepartmentId), Ct);
        return File(ComplianceReportService.ToCsv(r), "text/csv", $"tuan-thu-dao-tao-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
}
