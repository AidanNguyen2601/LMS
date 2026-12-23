using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

/// <summary>Tuân thủ đào tạo theo kỳ (tháng/quý): xu hướng tỷ lệ hoàn thành và quá hạn.</summary>
[HasPermission(Permissions.ReportsView)]
public sealed class HistoryModel(ComplianceReportService reports, AssignmentService assignments, UserDirectory directory, ReportExports exports) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? AssignmentId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? DepartmentId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? GroupId { get; set; }
    public List<LookupItem> Groups { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public PeriodKind Kind { get; set; } = PeriodKind.Month;
    [BindProperty(SupportsGet = true)] public int Count { get; set; } = 12;
    public List<PeriodStat> Items { get; private set; } = [];
    public List<AssignmentListItem> Assignments { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Assignments = (await assignments.ListAsync(Ct)).Where(a => a.IsMandatory).ToList();
        Departments = await directory.DepartmentsAsync(Ct);
        Groups = await directory.GroupsAsync(Ct);
        Items = await LoadAsync();
    }

    public async Task<IActionResult> OnGetXlsxAsync() =>
        File(exports.HistoryXlsx(await LoadAsync()), ReportExports.XlsxMime, exports.FileName("tuan-thu-theo-ky", "xlsx"));

    public async Task<IActionResult> OnGetPdfAsync()
    {
        var filters = new List<string> { Kind == PeriodKind.Quarter ? "Theo quý" : "Theo tháng" };
        if (AssignmentId is { } a) filters.Add("Đợt giao: " + ((await assignments.ListAsync(Ct)).FirstOrDefault(x => x.Id == a)?.Title ?? "?"));
        if (DepartmentId is { } d) filters.Add("Phòng ban: " + ((await directory.DepartmentsAsync(Ct)).FirstOrDefault(x => x.Id == d)?.Name ?? "?"));
        if (GroupId is { } g) filters.Add("Nhóm: " + ((await directory.GroupsAsync(Ct)).FirstOrDefault(x => x.Id == g)?.Name ?? "?"));
        return File(exports.HistoryPdf(await LoadAsync(), string.Join("  ·  ", filters)), "application/pdf", exports.FileName("tuan-thu-theo-ky", "pdf"));
    }

    private Task<List<PeriodStat>> LoadAsync() =>
        reports.HistoryAsync(new ComplianceFilter(AssignmentId, DepartmentId, GroupId: GroupId), Kind, Math.Clamp(Count, 3, 36), Time.Zone, Ct);
}
