using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

[HasPermission(Permissions.CoursesManage)]
public sealed class EditModel(CourseAdminService courses, SharedTemplateService shared) : LmsPageModel
{
    /// <summary>Đang ở doanh nghiệp nền tảng: hiện nút chia sẻ khoá mẫu cho mọi doanh nghiệp.</summary>
    public bool IsPlatformTenant { get; private set; }

    public Task<IActionResult> OnPostShareAsync(Guid id, bool on) =>
        RunAndRedirectAsync(() => shared.SetSharedAsync(id, on, Ct), on ? "Đã chia sẻ khoá mẫu cho mọi doanh nghiệp." : "Đã thôi chia sẻ khoá mẫu.", () => RedirectToPage(new { id }));
    public Course? Course { get; private set; }
    public List<Category> Categories { get; private set; } = [];
    [BindProperty] public CourseInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid? id)
    {
        await LoadAsync(id);
        if (Course is { } c)
            Input = new CourseInput
            {
                Code = c.Code, Title = c.Title, Summary = c.Summary, Description = c.Description, CategoryId = c.CategoryId, Level = c.Level,
                EstimatedMinutes = c.EstimatedMinutes, Visibility = c.Visibility, SelfEnrollAllowed = c.SelfEnrollAllowed, SequentialLessons = c.SequentialLessons,
                CertificateEnabled = c.CertificateEnabled, CertificateValidityMonths = c.CertificateValidityMonths, Tags = c.Tags, Version = await courses.VersionOfAsync(c.Id, Ct),
            };
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid? id)
    {
        Course? saved = null;
        return await RunAsync(async () => saved = await courses.SaveAsync(id, Input, Ct),
            () => RedirectToPage(new { id = saved!.Id }), id is null ? "Đã tạo khoá học. Hãy thêm chương và bài giảng." : "Đã lưu.", () => LoadAsync(id));
    }

    public async Task<IActionResult> OnPostThumbnailAsync(Guid id, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await RunAndRedirectAsync(() => courses.SetThumbnailAsync(id, s, file.FileName, Ct), "Đã cập nhật ảnh bìa.", () => RedirectToPage(new { id }));
    }

    public Task<IActionResult> OnPostStatusAsync(Guid id, CourseStatus status) =>
        RunAndRedirectAsync(() => courses.SetStatusAsync(id, status, Ct), $"Đã chuyển trạng thái: {Labels.Of(status)}.", () => RedirectToPage(new { id }));

    public async Task<IActionResult> OnPostDuplicateAsync(Guid id)
    {
        var copy = await courses.DuplicateAsync(id, Ct);
        Flash = "Đã tạo bản sao (trạng thái Nháp).";
        return RedirectToPage(new { id = copy.Id });
    }

    public Task<IActionResult> OnPostTemplateAsync(Guid id, bool on) =>
        RunAndRedirectAsync(() => courses.SetTemplateAsync(id, on, Ct), on ? "Đã đặt làm khoá mẫu (ẩn khỏi danh mục học viên)." : "Đã bỏ đặt làm khoá mẫu.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => courses.DeleteAsync(id, Ct), "Đã xoá khoá học.", () => RedirectToPage("Index"));

    public Task<IActionResult> OnPostAddSectionAsync(Guid id, string title) =>
        RunAndRedirectAsync(() => courses.SaveSectionAsync(id, null, title, Ct), "Đã thêm chương.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostRenameSectionAsync(Guid id, Guid sectionId, string title) =>
        RunAndRedirectAsync(() => courses.SaveSectionAsync(id, sectionId, title, Ct), "Đã đổi tên chương.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostDeleteSectionAsync(Guid id, Guid sectionId) =>
        RunAndRedirectAsync(() => courses.DeleteSectionAsync(id, sectionId, Ct), "Đã xoá chương.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostMoveSectionAsync(Guid id, Guid sectionId, int direction) =>
        RunAndRedirectAsync(() => courses.MoveSectionAsync(id, sectionId, direction, Ct), "Đã sắp xếp lại.", () => RedirectToPage(new { id }));

    public async Task<IActionResult> OnPostAddLessonAsync(Guid id, Guid sectionId, string title, LessonType type)
    {
        try
        {
            var lesson = await courses.SaveLessonAsync(id, null, new LessonInput { SectionId = sectionId, Title = title, Type = type }, Ct);
            Flash = "Đã thêm bài. Hãy bổ sung nội dung.";
            return RedirectToPage("Lesson", new { courseId = id, id = lesson.Id });
        }
        catch (Lms.SharedKernel.Errors.AppException ex)
        {
            FlashError = ex.Message;
            return RedirectToPage(new { id });
        }
    }

    public Task<IActionResult> OnPostMoveLessonAsync(Guid id, Guid lessonId, int direction) =>
        RunAndRedirectAsync(() => courses.MoveLessonAsync(id, lessonId, direction, Ct), "Đã sắp xếp lại.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostDeleteLessonAsync(Guid id, Guid lessonId) =>
        RunAndRedirectAsync(() => courses.DeleteLessonAsync(id, lessonId, Ct), "Đã xoá bài.", () => RedirectToPage(new { id }));

    private async Task LoadAsync(Guid? id)
    {
        Categories = await courses.GetCategoriesAsync(Ct);
        if (id is { } cid) Course = await courses.GetAsync(cid, Ct);
        IsPlatformTenant = await shared.IsPlatformTenantAsync(Ct);
    }
}
