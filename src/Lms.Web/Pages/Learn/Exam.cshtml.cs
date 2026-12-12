using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Errors;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class ExamModel(AttemptService attempts) : LmsPageModel
{
    public ExamInfo? Info { get; private set; }
    public TakeView? Take { get; private set; }
    [BindProperty(SupportsGet = true)] public Guid? CourseId { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid? id, Guid? attemptId)
    {
        try
        {
            if (attemptId is { } aid) Take = await attempts.GetTakeViewAsync(UserId, aid, Ct);
            else if (id is { } eid) Info = await attempts.GetInfoAsync(UserId, eid, Ct);
            else return NotFound();
        }
        catch (ValidationException ex) when (attemptId is not null)
        {
            FlashError = ex.Message;
            return RedirectToPage("/Learn/ExamResult", new { id = attemptId });
        }
        return Page();
    }

    public async Task<IActionResult> OnPostStartAsync(Guid id, bool consent)
    {
        try
        {
            var a = await attempts.StartAsync(UserId, id, consent, Ct);
            return RedirectToPage(new { attemptId = a.Id, courseId = CourseId });
        }
        catch (AppException ex)
        {
            FlashError = ex.Message;
            return RedirectToPage(new { id, courseId = CourseId });
        }
    }

    /// <summary>Nộp bài: lưu toàn bộ đáp án trên form (phòng khi JS tự lưu chưa kịp) rồi chấm.</summary>
    public async Task<IActionResult> OnPostSubmitAsync(Guid attemptId)
    {
        try
        {
            var view = await attempts.GetTakeViewAsync(UserId, attemptId, Ct);
            foreach (var q in view.Questions)
            {
                var selected = Request.Form[$"q_{q.AttemptQuestionId}"].Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
                string? text = Request.Form.TryGetValue($"t_{q.AttemptQuestionId}", out var t) ? t.ToString() : null;
                await attempts.SaveAnswerAsync(UserId, attemptId, q.AttemptQuestionId, selected, text, Ct);
            }
        }
        catch (ValidationException) { /* hết giờ: chấm theo đáp án đã lưu */ }
        var attempt = await attempts.SubmitAsync(UserId, attemptId, Ct);
        Flash = attempt.Status == AttemptStatus.PendingReview ? "Đã nộp bài. Phần tự luận đang chờ chấm." : "Đã nộp bài.";
        return RedirectToPage("/Learn/ExamResult", new { id = attemptId, courseId = CourseId });
    }
}
