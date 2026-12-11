using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Lms.Web.Pages.Admin.Plans;

/// <summary>Trang kế hoạch đào tạo: người lập (training.plan) hoặc người duyệt (training.plan.approve) đều xem được.</summary>
public abstract class PlanPageModel : LmsPageModel
{
    public bool CanManage => CurrentUser.HasPermission(Permissions.TrainingPlanManage);
    public bool CanApprove => CurrentUser.HasPermission(Permissions.TrainingPlanApprove);

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        if (!CanManage && !CanApprove) context.Result = Forbid();
    }

    /// <summary>Thao tác ghi dữ liệu cần quyền lập kế hoạch.</summary>
    protected void RequireManage()
    {
        if (!CanManage) throw new Lms.SharedKernel.Errors.ForbiddenException("Bạn không có quyền lập kế hoạch đào tạo.");
    }

    protected void RequireApprove()
    {
        if (!CanApprove) throw new Lms.SharedKernel.Errors.ForbiddenException("Bạn không có quyền duyệt kế hoạch đào tạo.");
    }
}
