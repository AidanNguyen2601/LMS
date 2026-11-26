using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.RolesManage)]
public sealed class RolesModel(RoleService roles) : LmsPageModel
{
    public List<RoleView> Items { get; private set; } = [];
    public RoleView? Editing { get; private set; }

    public async Task OnGetAsync(Guid? editId) => await LoadAsync(editId);

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string name, string? description, List<string> permissions) =>
        RunAsync(() => roles.SaveAsync(id, name, description, permissions, Ct), () => RedirectToPage(), "Đã lưu vai trò (áp dụng trong vòng 2 phút).", () => LoadAsync(id));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => roles.DeleteAsync(id, Ct), "Đã xoá vai trò.", () => RedirectToPage());

    private async Task LoadAsync(Guid? editId)
    {
        Items = await roles.ListAsync(Ct);
        Editing = Items.FirstOrDefault(r => r.Id == editId);
    }
}
