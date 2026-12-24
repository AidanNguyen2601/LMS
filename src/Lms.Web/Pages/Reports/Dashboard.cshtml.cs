using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Reports;

/// <summary>Bảng điều khiển đào tạo cho lãnh đạo: chỉ số chính, xu hướng, so sánh phòng ban, dự báo rủi ro quá hạn.</summary>
[HasPermission(Permissions.ReportsView)]
public sealed class DashboardModel(DashboardService dashboard) : LmsPageModel
{
    public DashboardData D { get; private set; } = null!;
    public DateTime GeneratedAt { get; private set; }
    [Microsoft.AspNetCore.Mvc.BindProperty(SupportsGet = true)] public bool Refresh { get; set; }

    public async Task OnGetAsync()
    {
        var cached = await dashboard.BuildCachedAsync(Refresh);   // lưu tạm 2 phút, nhiều người mở cùng lúc chỉ tính một lần
        (D, GeneratedAt) = (cached.Value, cached.GeneratedAt);
    }
}
