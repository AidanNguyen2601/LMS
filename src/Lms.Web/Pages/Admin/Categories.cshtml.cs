using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.CoursesManage)]
public sealed class CategoriesModel(CourseAdminService courses) : LmsPageModel
{
    public List<Category> Items { get; private set; } = [];
    public Category? Editing { get; private set; }

    public async Task OnGetAsync(Guid? editId) => await LoadAsync(editId);

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string name, string? description, Guid? parentId, int sortOrder) =>
        RunAsync(() => courses.SaveCategoryAsync(id, name, description, parentId, sortOrder, Ct), () => RedirectToPage(), "Đã lưu danh mục.", () => LoadAsync(id));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => courses.DeleteCategoryAsync(id, Ct), "Đã xoá danh mục.", () => RedirectToPage());

    private async Task LoadAsync(Guid? editId)
    {
        Items = await courses.GetCategoriesAsync(Ct);
        Editing = Items.FirstOrDefault(c => c.Id == editId);
    }
}
