using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

[HasPermission(Permissions.ReportsView)]
public sealed class CoursesModel(ComplianceReportService reports, ReportExports exports) : LmsPageModel
{
    public List<CourseStat> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await reports.CourseStatsAsync(Ct);

    public async Task<IActionResult> OnGetCsvAsync()
    {
        var items = await reports.CourseStatsAsync(Ct);
        return File(Csv.Write(["Mã", "Khoá học", "Ghi danh", "Đang học", "Hoàn thành", "Tỷ lệ hoàn thành %", "Tiến độ TB %"],
            items.Select(c => new object?[] { c.Code, c.Title, c.Enrolled, c.InProgress, c.Completed, c.CompletionRate, c.AvgProgress }), Loc.Lookup), "text/csv", exports.FileName("thong-ke-khoa-hoc", "csv"));
    }

    public async Task<IActionResult> OnGetXlsxAsync() =>
        File(exports.CoursesXlsx(await reports.CourseStatsAsync(Ct)), ReportExports.XlsxMime, exports.FileName("thong-ke-khoa-hoc", "xlsx"));

    public async Task<IActionResult> OnGetPdfAsync() =>
        File(exports.CoursesPdf(await reports.CourseStatsAsync(Ct)), "application/pdf", exports.FileName("thong-ke-khoa-hoc", "pdf"));
}
