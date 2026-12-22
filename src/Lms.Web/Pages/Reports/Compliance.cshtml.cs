using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

[HasPermission(Permissions.ReportsView)]
public sealed class ComplianceModel(ComplianceReportService reports, AssignmentService assignments, UserDirectory directory, ReportExports exports) : LmsPageModel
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
        return File(ComplianceReportService.ToCsv(r, exports.Zone, Loc.Lookup), "text/csv", exports.FileName("tuan-thu-dao-tao", "csv"));
    }

    public async Task<IActionResult> OnGetXlsxAsync()
    {
        var r = await reports.BuildAsync(new ComplianceFilter(AssignmentId, DepartmentId), Ct);
        return File(exports.ComplianceXlsx(r), ReportExports.XlsxMime, exports.FileName("tuan-thu-dao-tao", "xlsx"));
    }

    public async Task<IActionResult> OnGetPdfAsync()
    {
        var r = await reports.BuildAsync(new ComplianceFilter(AssignmentId, DepartmentId), Ct);
        var filters = new List<string>();
        if (AssignmentId is { } a) filters.Add("Đợt giao: " + ((await assignments.ListAsync(Ct)).FirstOrDefault(x => x.Id == a)?.Title ?? "?"));
        if (DepartmentId is { } d) filters.Add("Phòng ban: " + ((await directory.DepartmentsAsync(Ct)).FirstOrDefault(x => x.Id == d)?.Name ?? "?") + " (gồm phòng con)");
        return File(exports.CompliancePdf(r, "Báo cáo tuân thủ đào tạo", string.Join("  ·  ", filters)), "application/pdf", exports.FileName("tuan-thu-dao-tao", "pdf"));
    }
}
