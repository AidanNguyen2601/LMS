using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.CoursesManage)]
[RequestSizeLimit(1024L * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 1024L * 1024 * 1024)]
public sealed class PackagesModel(PackageService packages) : LmsPageModel
{
    public List<ContentPackage> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await packages.ListAsync(Ct);

    public async Task<IActionResult> OnPostUploadAsync(IFormFile file, string? title)
    {
        await using var s = file.OpenReadStream();
        return await RunAndRedirectAsync(() => packages.ImportAsync(s, file.FileName, title, Ct), "Đã nhập gói nội dung.", () => RedirectToPage());
    }

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => packages.DeleteAsync(id, Ct), "Đã xoá gói.", () => RedirectToPage());
}
