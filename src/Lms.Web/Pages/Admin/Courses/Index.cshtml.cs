using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

[HasPermission(Permissions.CoursesManage)]
public sealed class IndexModel(CourseAdminService courses) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public CourseStatus? Status { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? CategoryId { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public PagedResult<CourseListItem> Result { get; private set; } = new([], 0, 1, 20);
    public List<Category> Categories { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Categories = await courses.GetCategoriesAsync(Ct);
        Result = await courses.ListAsync(Q, Status, CategoryId, PageNo, Ct);
    }
}
