using Lms.Modules.Assessment.Application;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class LessonModel(DiscussionService discussion, ProgressService progress, ScormRuntimeService scorm, ExamAdminService exams, SessionService sessions, IAppUrls urls,
    Cmi5LaunchService cmi5, Microsoft.Extensions.Caching.Memory.IMemoryCache cache) : LmsPageModel
{
    /// <summary>cmi5: URL khởi chạy AU kèm endpoint, fetch (token dùng một lần), actor, registration, activityId.</summary>
    public string? Cmi5LaunchUrl { get; private set; }
    public PlayerModel? Player { get; private set; }
    public Dictionary<string, string> ScormData { get; private set; } = [];
    public string? ExamTitle { get; private set; }
    public VirtualSession? Session { get; private set; }
    public LessonNote? Note { get; private set; }
    public string UserName => CurrentUser.FullName ?? "";
    public string UserEmail => CurrentUser.Email ?? "";
    public string UserIdText => UserId.ToString();
    public string BaseUrl => urls.BaseUrl;
    public bool CanMarkComplete => Player?.Lesson.Type is LessonType.Text or LessonType.Document or LessonType.ExternalLink
                                   || Player?.Lesson is { Type: LessonType.Video, MinWatchPercent: 0 };

    public async Task<IActionResult> OnGetAsync(Guid courseId, Guid lessonId)
    {
        try
        {
            Player = await progress.OpenLessonAsync(UserId, courseId, lessonId, CurrentUser.HasPermission(Permissions.CoursesManage), Ct);
        }
        catch (Lms.SharedKernel.Errors.ForbiddenException ex)
        {
            FlashError = ex.Message;
            return RedirectToPage("/Learn/Course", new { id = courseId });
        }
        Note = await discussion.NoteForLessonAsync(UserId, lessonId, Ct);
        if (Player.Lesson.Type == LessonType.Package) ScormData = await scorm.GetDataAsync(UserId, lessonId, Ct);
        if (Player.Package is { Standard: PackageStandard.Cmi5 } pkg)
        {
            var actor = System.Text.Json.JsonSerializer.Serialize(new { objectType = "Agent", name = UserName, account = new { homePage = urls.BaseUrl, name = UserId.ToString() } });
            var returnUrl = urls.Absolute($"/Learn/Lesson?courseId={courseId}&lessonId={lessonId}");
            if (Player.TrackProgress) await cmi5.PrepareAsync(UserId, lessonId, pkg, actor, returnUrl, Ct);   // xem thử (chưa ghi danh): không ghi launched/LaunchData
            var token = Cmi5Fetch.Issue(cache, UserId);
            var launch = $"/content/{pkg.Id}/{pkg.LaunchPath}";
            // endpoint/fetch theo đúng địa chỉ trình duyệt đang dùng (cùng origin với AU; sau proxy đã có ForwardedHeaders)
            var origin = $"{Request.Scheme}://{Request.Host}";
            Cmi5LaunchUrl = launch + (launch.Contains('?') ? "&" : "?") +
                $"endpoint={Uri.EscapeDataString(origin + "/xapi/")}&fetch={Uri.EscapeDataString(origin + "/xapi/cmi5/fetch?token=" + token)}" +
                $"&actor={Uri.EscapeDataString(actor)}&registration={lessonId}&activityId={Uri.EscapeDataString(pkg.ActivityId ?? "")}";
        }
        if (Player.Lesson.ExamId is { } examId) ExamTitle = (await exams.LookupAsync(Ct)).FirstOrDefault(e => e.Id == examId)?.Name ?? "Bài thi";
        if (Player.Lesson.SessionId is { } sid)
        {
            try { Session = await sessions.GetAsync(sid, Ct); } catch (Lms.SharedKernel.Errors.NotFoundException) { }
        }
        return Page();
    }

    public Task<IActionResult> OnPostCompleteAsync(Guid courseId, Guid lessonId) =>
        RunAndRedirectAsync(() => progress.MarkCompleteAsync(UserId, lessonId, Ct), "Đã hoàn thành bài học.",
            () => RedirectToPage(new { courseId, lessonId }));

    /// <summary>Chuyển link YouTube/Vimeo thành link nhúng; null nếu là file video trực tiếp.</summary>
    public static string? EmbedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        var host = u.Host.ToLowerInvariant();
        if (host.EndsWith("youtube.com") && System.Web.HttpUtility.ParseQueryString(u.Query)["v"] is { } v) return $"https://www.youtube-nocookie.com/embed/{Uri.EscapeDataString(v)}";
        if (host == "youtu.be") return $"https://www.youtube-nocookie.com/embed/{Uri.EscapeDataString(u.AbsolutePath.Trim('/'))}";
        if (host.EndsWith("vimeo.com") && u.Segments.LastOrDefault()?.Trim('/') is { Length: > 0 } id && id.All(char.IsDigit)) return $"https://player.vimeo.com/video/{id}";
        return null;
    }
}
