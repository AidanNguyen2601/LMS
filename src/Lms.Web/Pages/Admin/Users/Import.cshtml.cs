using System.Text;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Users;

[HasPermission(Permissions.UsersManage)]
public sealed class ImportModel(UserService users, RoleService roles) : LmsPageModel
{
    public List<LookupItem> Roles { get; private set; } = [];
    public UserImportResult? Result { get; private set; }

    public async Task OnGetAsync() => Roles = await roles.LookupAsync(Ct);

    public async Task<IActionResult> OnPostAsync(IFormFile file, Guid? roleId)
    {
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
        Result = await users.ImportAsync(await reader.ReadToEndAsync(Ct), roleId, Ct);
        await OnGetAsync();
        return Page();
    }

    public IActionResult OnGetTemplate() => File(Csv.Write(UserCsvImporter.Template,
    [
        ["NV100", "Nguyễn Văn Mới", "moi@congty.vn", "IT", "NV", "truongphong.it@congty.vn", "2026-11-01", 1],
    ]), "text/csv", "mau-nguoi-dung.csv");
}
