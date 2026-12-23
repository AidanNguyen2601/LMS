using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.CoursesManage)]
[RequestSizeLimit(1024L * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 1024L * 1024 * 1024)]
public sealed class PackagesModel(PackageService packages, CourseAdminService courses) : LmsPageModel
{
    /// <summary>Gói theo thư mục đã giải nén: gói cmi5 nhiều AU thành một nhóm nhiều dòng.</summary>
    public List<List<ContentPackage>> Groups { get; private set; } = [];
    public List<LookupItem> Courses { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var items = await packages.ListAsync(Ct);
        Groups = items.GroupBy(p => p.StorageFolder).Select(g => g.OrderBy(p => p.SortOrder).ToList()).OrderByDescending(g => g[0].CreatedAt).ToList();
        Courses = await courses.LookupAsync(false, Ct);
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile file, string? title)
    {
        await using var s = file.OpenReadStream();
        return await RunAndRedirectAsync(() => packages.ImportAllAsync(s, file.FileName, title, Ct), "Đã nhập gói nội dung.", () => RedirectToPage());
    }

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => packages.DeleteAsync(id, Ct), "Đã xoá gói.", () => RedirectToPage());

    public Task<IActionResult> OnPostAddSectionAsync(Guid id, Guid courseId, string? sectionTitle) =>
        RunAndRedirectAsync(() => courses.AddPackageSectionAsync(courseId, id, sectionTitle, Ct), "Đã thêm chương vào khoá học.",
            () => RedirectToPage("/Admin/Courses/Edit", new { id = courseId }));
}
