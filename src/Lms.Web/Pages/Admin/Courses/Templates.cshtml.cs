using Lms.Modules.Learning.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

/// <summary>Thư viện khoá học mẫu: tạo khoá học mới (Nháp) từ khoá mẫu, giữ nguyên chương/bài giảng.</summary>
[HasPermission(Permissions.CoursesManage)]
public sealed class TemplatesModel(CourseAdminService courses, SharedTemplateService shared) : LmsPageModel
{
    public List<TemplateItem> Items { get; private set; } = [];
    /// <summary>Khoá mẫu dùng chung do quản trị nền tảng phát hành.</summary>
    public List<TemplateItem> Shared { get; private set; } = [];
    public bool IsPlatformTenant { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        Items = await courses.TemplatesAsync(Ct);
        Shared = await shared.ListAsync(Ct);
        IsPlatformTenant = await shared.IsPlatformTenantAsync(Ct);
    }

    public async Task<IActionResult> OnPostCreateSharedAsync(Guid id, string code, string title)
    {
        SharedCopyResult? r = null;
        return await RunAsync(async () =>
            {
                r = await shared.CreateFromSharedAsync(id, code, title, Ct);
                Flash = r.ExamLessonsToFix > 0
                    ? Lms.Web.Infrastructure.Loc.T("Đã tạo khoá học từ khoá mẫu dùng chung (trạng thái Nháp). Có {0} bài thi cần chọn đề thi của doanh nghiệp.", r.ExamLessonsToFix)
                    : Lms.Web.Infrastructure.Loc.T("Đã tạo khoá học từ khoá mẫu dùng chung (trạng thái Nháp).");
            },
            () => RedirectToPage("Edit", new { id = r!.Course.Id }), null, LoadAsync);
    }

    public async Task<IActionResult> OnPostCreateAsync(Guid id, string code, string title)
    {
        Lms.Modules.Learning.Domain.Course? created = null;
        return await RunAsync(async () => created = await courses.CreateFromTemplateAsync(id, code, title, Ct),
            () => RedirectToPage("Edit", new { id = created!.Id }), "Đã tạo khoá học từ khoá mẫu (trạng thái Nháp).", LoadAsync);
    }
}
