using Lms.Modules.Learning.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

/// <summary>Ghi chú và đánh dấu bài học của tôi.</summary>
public sealed class NotesModel(DiscussionService service) : LmsPageModel
{
    public List<NoteRow> Rows { get; private set; } = [];
    public async Task OnGetAsync() => Rows = await service.NotesAsync(UserId, null, Ct);

    /// <summary>Lưu từ trang bài học rồi quay lại đúng bài.</summary>
    public Task<IActionResult> OnPostSaveAsync(Guid courseId, Guid lessonId, string? text, bool bookmarked, bool back) =>
        RunAndRedirectAsync(() => service.SaveNoteAsync(UserId, courseId, lessonId, text, bookmarked, Ct), "Đã lưu ghi chú.",
            () => back ? RedirectToPage("/Learn/Lesson", new { courseId, lessonId }) : RedirectToPage());
}
