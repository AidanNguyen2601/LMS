using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Reports;

/// <summary>Bảng điều khiển đào tạo cho lãnh đạo: chỉ số chính, xu hướng, so sánh phòng ban, dự báo rủi ro quá hạn.</summary>
[HasPermission(Permissions.ReportsView)]
public sealed class DashboardModel(DashboardService dashboard) : LmsPageModel
{
    public DashboardData D { get; private set; } = null!;
    public async Task OnGetAsync() => D = await dashboard.BuildAsync(Ct);
}
