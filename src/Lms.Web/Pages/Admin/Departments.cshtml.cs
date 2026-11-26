using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.OrgManage)]
public sealed class DepartmentsModel(OrgService org, UserService users, LmsDbContext db) : LmsPageModel
{
    public List<DepartmentNode> Tree { get; private set; } = [];
    public List<LookupItem> Users { get; private set; } = [];
    public Department? Editing { get; private set; }

    public async Task OnGetAsync(Guid? editId) => await LoadAsync(editId);

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string code, string name, Guid? parentId, Guid? managerId, bool isActive, int sortOrder) =>
        RunAsync(() => org.SaveDepartmentAsync(id, code, name, parentId, managerId, isActive, sortOrder, Ct), () => RedirectToPage(), "Đã lưu phòng ban.", () => LoadAsync(id));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => org.DeleteDepartmentAsync(id, Ct), "Đã xoá phòng ban.", () => RedirectToPage());

    private async Task LoadAsync(Guid? editId)
    {
        Tree = await org.GetDepartmentTreeAsync(Ct);
        Users = await users.LookupAsync(Ct);
        if (editId is { } id) Editing = await db.Set<Department>().AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, Ct);
    }
}
