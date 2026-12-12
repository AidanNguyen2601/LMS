using Lms.Modules.Learning.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

/// <summary>Hỏi đáp theo khoá học: học viên đã ghi danh hỏi/trả lời, người hỏi chọn câu trả lời đúng, quản lý khoá kiểm duyệt.</summary>
public sealed class DiscussionModel(DiscussionService service, CourseAdminService courses) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid CourseId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? Thread { get; set; }
    [BindProperty] public string Title { get; set; } = "";
    [BindProperty] public string Body { get; set; } = "";
    public string CourseTitle { get; private set; } = "";
    public List<ThreadRow> Threads { get; private set; } = [];
    public ThreadDetail? Detail { get; private set; }
    public Guid Me => UserId;
    public bool Moderator => CurrentUser.HasPermission(Permissions.CoursesManage);

    public async Task<IActionResult> OnGetAsync()
    {
        try { await LoadAsync(); }
        catch (Lms.SharedKernel.Errors.ForbiddenException ex) { FlashError = ex.Message; return RedirectToPage("/Learn/Course", new { id = CourseId }); }
        return Page();
    }

    private async Task LoadAsync()
    {
        CourseTitle = (await courses.GetAsync(CourseId, Ct)).Title;
        Threads = await service.ThreadsAsync(UserId, CourseId, Moderator, Ct);
        if (Thread is { } t) Detail = await service.GetAsync(UserId, t, Moderator, Ct);
    }

    public Task<IActionResult> OnPostAskAsync() => RunAsync(async () =>
    {
        var t = await service.AskAsync(UserId, CourseId, null, Title, Body, Moderator, Ct);
        Thread = t.Id;
    }, () => RedirectToPage(new { courseId = CourseId, thread = Thread }), "Đã đăng câu hỏi.", LoadAsync);

    public Task<IActionResult> OnPostReplyAsync() =>
        RunAsync(() => service.ReplyAsync(UserId, Thread!.Value, Body, Moderator, Ct), () => RedirectToPage(new { courseId = CourseId, thread = Thread }), "Đã gửi trả lời.", LoadAsync);

    public Task<IActionResult> OnPostAcceptAsync(Guid replyId) =>
        RunAndRedirectAsync(() => service.AcceptAsync(UserId, replyId, Moderator, Ct), "Đã cập nhật câu trả lời đúng.", () => RedirectToPage(new { courseId = CourseId, thread = Thread }));

    public Task<IActionResult> OnPostDeleteReplyAsync(Guid replyId) =>
        RunAndRedirectAsync(() => service.DeleteReplyAsync(UserId, replyId, Moderator, Ct), "Đã xoá câu trả lời.", () => RedirectToPage(new { courseId = CourseId, thread = Thread }));

    public Task<IActionResult> OnPostDeleteThreadAsync() =>
        RunAndRedirectAsync(() => service.DeleteThreadAsync(UserId, Thread!.Value, Moderator, Ct), "Đã xoá câu hỏi.", () => RedirectToPage(new { courseId = CourseId }));
}
