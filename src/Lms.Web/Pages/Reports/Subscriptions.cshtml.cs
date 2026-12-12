using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

/// <summary>Đăng ký nhận báo cáo tuân thủ đào tạo định kỳ qua chuông + email (tuần/tháng).</summary>
public sealed class SubscriptionsModel(ReportSubscriptionService service) : LmsPageModel
{
    public List<SubscriptionRow> Rows { get; private set; } = [];
    public bool CanOrg => CurrentUser.HasPermission(Permissions.ReportsView);
    public bool CanTeam => CurrentUser.HasPermission(Permissions.ReportsTeam);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanOrg && !CanTeam) return Forbid();
        Rows = await service.MineAsync(UserId, Ct);
        return Page();
    }

    public Task<IActionResult> OnPostAsync(ReportScope scope, ReportFrequency frequency, bool active) =>
        RunAndRedirectAsync(() => service.SaveAsync(CurrentUser, UserId, scope, frequency, active, Ct), "Đã lưu đăng ký báo cáo.", () => RedirectToPage());
}
