using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Reports;

[HasPermission(Permissions.ReportsTeam)]
public sealed class TeamModel(ComplianceReportService reports) : LmsPageModel
{
    public ComplianceReport Report { get; private set; } = null!;
    public async Task OnGetAsync() => Report = await reports.TeamAsync(UserId, Ct);
}
