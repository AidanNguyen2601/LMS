using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.OrgManage)]
public sealed class JobTitlesModel(OrgService org) : LmsPageModel
{
    public List<JobTitle> Items { get; private set; } = [];
    public JobTitle? Editing { get; private set; }

    public async Task OnGetAsync(Guid? editId) => await LoadAsync(editId);

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string code, string name, bool isActive) =>
        RunAsync(() => org.SaveJobTitleAsync(id, code, name, isActive, Ct), () => RedirectToPage(), "Đã lưu chức danh.", () => LoadAsync(id));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => org.DeleteJobTitleAsync(id, Ct), "Đã xoá chức danh.", () => RedirectToPage());

    private async Task LoadAsync(Guid? editId)
    {
        Items = await org.GetJobTitlesAsync(Ct);
        Editing = Items.FirstOrDefault(j => j.Id == editId);
    }
}
