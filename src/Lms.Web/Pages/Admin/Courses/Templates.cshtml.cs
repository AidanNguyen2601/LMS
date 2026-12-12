using Lms.Modules.Learning.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

/// <summary>Thư viện khoá học mẫu: tạo khoá học mới (Nháp) từ khoá mẫu, giữ nguyên chương/bài giảng.</summary>
[HasPermission(Permissions.CoursesManage)]
public sealed class TemplatesModel(CourseAdminService courses) : LmsPageModel
{
    public List<TemplateItem> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await courses.TemplatesAsync(Ct);

    public async Task<IActionResult> OnPostCreateAsync(Guid id, string code, string title)
    {
        Lms.Modules.Learning.Domain.Course? created = null;
        return await RunAsync(async () => created = await courses.CreateFromTemplateAsync(id, code, title, Ct),
            () => RedirectToPage("Edit", new { id = created!.Id }), "Đã tạo khoá học từ khoá mẫu (trạng thái Nháp).", async () => Items = await courses.TemplatesAsync(Ct));
    }
}
