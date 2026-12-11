using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

[HasPermission(Permissions.ReportsTeam)]
public sealed class TeamModel(ComplianceReportService reports, ReportExports exports) : LmsPageModel
{
    public ComplianceReport Report { get; private set; } = null!;
    public async Task OnGetAsync() => Report = await reports.TeamAsync(UserId, Ct);

    public async Task<IActionResult> OnGetXlsxAsync() =>
        File(exports.ComplianceXlsx(await reports.TeamAsync(UserId, Ct)), ReportExports.XlsxMime, exports.FileName("nhan-vien-cua-toi", "xlsx"));

    public async Task<IActionResult> OnGetPdfAsync() =>
        File(exports.CompliancePdf(await reports.TeamAsync(UserId, Ct), "Đào tạo của nhân viên cấp dưới", $"Quản lý: {CurrentUser.FullName}"),
            "application/pdf", exports.FileName("nhan-vien-cua-toi", "pdf"));
}
