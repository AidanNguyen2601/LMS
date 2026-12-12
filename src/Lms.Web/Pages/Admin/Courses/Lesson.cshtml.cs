using Lms.Modules.Assessment.Application;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

[HasPermission(Permissions.CoursesManage)]
public sealed class LessonModel(CourseAdminService courses, PackageService packages, ExamAdminService exams, SessionService sessions) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid CourseId { get; set; }
    public string CourseTitle { get; private set; } = "";
    public Lesson? Lesson { get; private set; }
    public List<CourseSection> Sections { get; private set; } = [];
    public List<ContentPackage> Packages { get; private set; } = [];
    public List<LookupItem> Exams { get; private set; } = [];
    public List<LookupItem> Sessions2 { get; private set; } = [];
    [BindProperty] public LessonInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        await LoadAsync(id);
        if (Lesson is null) return NotFound();
        var l = Lesson;
        Input = new LessonInput
        {
            SectionId = l.SectionId, Title = l.Title, Type = l.Type, DurationMinutes = l.DurationMinutes, IsRequired = l.IsRequired, IsPreview = l.IsPreview,
            Body = l.Body, MediaUrl = l.MediaUrl, ExternalUrl = l.ExternalUrl, PackageId = l.PackageId, ExamId = l.ExamId, SessionId = l.SessionId,
            MinWatchPercent = l.MinWatchPercent,
        };
        return Page();
    }

    public Task<IActionResult> OnPostSaveAsync(Guid id) =>
        RunAsync(() => courses.SaveLessonAsync(CourseId, id, Input, Ct), () => RedirectToPage(new { courseId = CourseId, id }), "Đã lưu bài giảng.", () => LoadAsync(id));

    public async Task<IActionResult> OnPostUploadAsync(Guid id, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await RunAndRedirectAsync(() => courses.AttachLessonFileAsync(CourseId, id, s, file.FileName, file.Length, Ct), "Đã tải file lên.",
            () => RedirectToPage(new { courseId = CourseId, id }));
    }

    public Task<IActionResult> OnPostRetryPreviewAsync(Guid id) =>
        RunAndRedirectAsync(() => courses.RetryPreviewAsync(CourseId, id, Ct), "Đã xếp hàng chuyển đổi lại.", () => RedirectToPage(new { courseId = CourseId, id }));

    public Task<IActionResult> OnPostRetryHlsAsync(Guid id) =>
        RunAndRedirectAsync(() => courses.RetryHlsAsync(CourseId, id, Ct), "Đã xếp hàng chuyển mã lại.", () => RedirectToPage(new { courseId = CourseId, id }));

    private async Task LoadAsync(Guid id)
    {
        var course = await courses.GetAsync(CourseId, Ct);
        CourseTitle = course.Title;
        Sections = course.Sections;
        Lesson = course.Lessons.FirstOrDefault(l => l.Id == id);
        Packages = await packages.ListAsync(Ct);
        Exams = await exams.LookupAsync(Ct);
        Sessions2 = await sessions.LookupAsync(Ct);
    }
}
