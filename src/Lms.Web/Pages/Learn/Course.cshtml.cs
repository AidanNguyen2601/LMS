using Lms.Modules.Learning.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class CourseModel(LearnerService learner, EnrollmentService enrollments, Lms.Modules.Training.Application.EvaluationService evaluations) : LmsPageModel
{
    public CourseDetail? Detail { get; private set; }
    public bool CanManage => CurrentUser.HasPermission(Permissions.CoursesManage);
    /// <summary>Phiếu đánh giá khoá học (cấp 1) đang chờ học viên trả lời.</summary>
    public Guid? PendingEvaluationId { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        Detail = await learner.GetCourseDetailAsync(UserId, id, CanManage, Ct);
        if (Detail is null || !Detail.CanView) return NotFound();
        PendingEvaluationId = await evaluations.PendingReactionForCourseAsync(UserId, id, Ct);
        return Page();
    }

    public Task<IActionResult> OnPostEnrollAsync(Guid id) =>
        RunAndRedirectAsync(() => enrollments.EnrollSelfAsync(UserId, id, Ct), "Đã đăng ký khoá học. Chúc bạn học tốt!", () => RedirectToPage(new { id }));
}
