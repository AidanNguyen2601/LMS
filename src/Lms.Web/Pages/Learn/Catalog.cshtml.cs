using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Paging;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class CatalogModel(LearnerService learner, CourseAdminService courses) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? CategoryId { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public PagedResult<CatalogItem> Result { get; private set; } = new([], 0, 1, 12);
    public List<Category> Categories { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Categories = await courses.GetCategoriesAsync(Ct);
        Result = await learner.BrowseAsync(UserId, Q, CategoryId, PageNo, Ct);
    }
}
