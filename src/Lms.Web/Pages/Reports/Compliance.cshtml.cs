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
    [BindProperty(SupportsGet = true)] public Guid? GroupId { get; set; }
    /// <summary>Bỏ số liệu lưu tạm (2 phút), tính lại ngay.</summary>
    [BindProperty(SupportsGet = true)] public bool Refresh { get; set; }
    public DateTime GeneratedAt { get; private set; }
    public List<LookupItem> Groups { get; private set; } = [];
    private ComplianceFilter Filter => new(AssignmentId, DepartmentId, GroupId: GroupId);
    public ComplianceReport Report { get; private set; } = null!;
    public List<AssignmentListItem> Assignments { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Assignments = (await assignments.ListAsync(Ct)).Where(a => a.IsMandatory).ToList();
        Departments = await directory.DepartmentsAsync(Ct);
        Groups = await directory.GroupsAsync(Ct);
        var cached = await reports.BuildCachedAsync(Filter, Refresh);
        (Report, GeneratedAt) = (cached.Value, cached.GeneratedAt);
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        var r = (await reports.BuildCachedAsync(Filter)).Value;
        return File(ComplianceReportService.ToCsv(r, exports.Zone, Loc.Lookup), "text/csv", exports.FileName("tuan-thu-dao-tao", "csv"));
    }

    public async Task<IActionResult> OnGetXlsxAsync()
    {
        var r = (await reports.BuildCachedAsync(Filter)).Value;
        return File(exports.ComplianceXlsx(r), ReportExports.XlsxMime, exports.FileName("tuan-thu-dao-tao", "xlsx"));
    }

    public async Task<IActionResult> OnGetPdfAsync()
    {
        var r = (await reports.BuildCachedAsync(Filter)).Value;
        var filters = new List<string>();
        if (AssignmentId is { } a) filters.Add("Đợt giao: " + ((await assignments.ListAsync(Ct)).FirstOrDefault(x => x.Id == a)?.Title ?? "?"));
        if (DepartmentId is { } d) filters.Add("Phòng ban: " + ((await directory.DepartmentsAsync(Ct)).FirstOrDefault(x => x.Id == d)?.Name ?? "?") + " (gồm phòng con)");
        if (GroupId is { } g) filters.Add("Nhóm: " + ((await directory.GroupsAsync(Ct)).FirstOrDefault(x => x.Id == g)?.Name ?? "?"));
        return File(exports.CompliancePdf(r, "Báo cáo tuân thủ đào tạo", string.Join("  ·  ", filters)), "application/pdf", exports.FileName("tuan-thu-dao-tao", "pdf"));
    }
}
