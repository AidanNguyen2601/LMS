using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

[HasPermission(Permissions.CoursesManage)]
public sealed class EnrollmentsModel(CourseAdminService courses, EnrollmentService enrollments, UserService users) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public EnrollmentStatus? Status { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public string CourseTitle { get; private set; } = "";
    public PagedResult<EnrollmentRow> Result { get; private set; } = new([], 0, 1, 50);
    public List<LookupItem> Users { get; private set; } = [];
    public bool CanEnroll => CurrentUser.HasPermission(Permissions.EnrollmentsManage);

    public async Task OnGetAsync()
    {
        CourseTitle = (await courses.GetAsync(Id, Ct)).Title;
        Result = await enrollments.CourseEnrollmentsAsync(Id, Q, Status, PageNo, Ct);
        if (CanEnroll) Users = await users.LookupAsync(Ct);
    }

    public Task<IActionResult> OnPostEnrollAsync(List<Guid> userIds, DateTime? due)
    {
        if (!CanEnroll) return Task.FromResult<IActionResult>(Forbid());
        return RunAndRedirectAsync(() => enrollments.EnrollManyAsync(Id, userIds, EnrollmentSource.Admin, due is { } d ? Time.EndOfDayUtc(d) : null, Ct),
            $"Đã ghi danh {userIds.Count} người.", () => RedirectToPage(new { Id }));
    }

    public Task<IActionResult> OnPostRemoveAsync(Guid enrollmentId)
    {
        if (!CanEnroll) return Task.FromResult<IActionResult>(Forbid());
        return RunAndRedirectAsync(() => enrollments.UnenrollAsync(enrollmentId, Ct), "Đã huỷ ghi danh.", () => RedirectToPage(new { Id }));
    }
}
