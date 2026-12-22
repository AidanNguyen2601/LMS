using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Paths;

[HasPermission(Permissions.CoursesManage)]
public sealed class EditModel(LearningPathService paths, CourseAdminService courses) : LmsPageModel
{
    public LearningPath? PathEntity { get; private set; }
    public List<LookupItem> Courses { get; private set; } = [];

    public async Task OnGetAsync(Guid? id)
    {
        await LoadAsync(id);
        if (id is { } pid) await LoadFormVersionAsync<LearningPath>(pid);
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid? id, string title, string? description, bool sequential, bool certificate, CourseVisibility visibility, PathStatus status)
    {
        LearningPath? saved = null;
        ExpectFormVersion<LearningPath>(id);
        return await RunAsync(async () => saved = await paths.SaveAsync(id, title, description, sequential, certificate, visibility, status, Ct),
            () => RedirectToPage(new { id = saved!.Id }), "Đã lưu lộ trình.", () => LoadAsync(id));
    }

    public Task<IActionResult> OnPostAddAsync(Guid id, Guid courseId, bool required) =>
        RunAndRedirectAsync(() => paths.AddCourseAsync(id, courseId, required, Ct), "Đã thêm khoá học.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostRemoveAsync(Guid id, Guid itemId) =>
        RunAndRedirectAsync(() => paths.RemoveCourseAsync(id, itemId, Ct), "Đã bỏ khoá học khỏi lộ trình.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostMoveAsync(Guid id, Guid itemId, int direction) =>
        RunAndRedirectAsync(() => paths.MoveCourseAsync(id, itemId, direction, Ct), "Đã sắp xếp lại.", () => RedirectToPage(new { id }));

    private async Task LoadAsync(Guid? id)
    {
        if (id is { } pid) PathEntity = await paths.GetAsync(pid, Ct);
        Courses = await courses.LookupAsync(true, Ct);
    }
}
