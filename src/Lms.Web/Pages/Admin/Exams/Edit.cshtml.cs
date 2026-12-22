using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Exams;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class EditModel(ExamAdminService exams, QuestionBankService banks) : LmsPageModel
{
    public Exam? Exam { get; private set; }
    public List<BankListItem> Banks { get; private set; } = [];
    [BindProperty(SupportsGet = true)] public Guid? BankId { get; set; }
    public List<Question> BankQuestions { get; private set; } = [];
    [BindProperty] public ExamInput Input { get; set; } = new();

    public async Task OnGetAsync(Guid? id)
    {
        await LoadAsync(id);
        if (id is { } eid) await LoadFormVersionAsync<Exam>(eid);
        if (Exam is { } e)
            Input = new ExamInput
            {
                Title = e.Title, Description = e.Description, TimeLimitMinutes = e.TimeLimitMinutes, PassScorePercent = e.PassScorePercent, MaxAttempts = e.MaxAttempts,
                ShuffleQuestions = e.ShuffleQuestions, ShuffleOptions = e.ShuffleOptions, PartialCredit = e.PartialCredit, ResultVisibility = e.ResultVisibility,
                ShowCorrectAnswers = e.ShowCorrectAnswers, AvailableFrom = e.AvailableFrom, AvailableTo = e.AvailableTo,
                ProctorEnabled = e.ProctorEnabled, RequireFullscreen = e.RequireFullscreen, MaxViolations = e.MaxViolations, CameraSnapshots = e.CameraSnapshots,
            };
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid? id)
    {
        Input.AvailableFrom = Time.ToUtc(Input.AvailableFrom);
        Input.AvailableTo = Time.ToUtc(Input.AvailableTo);
        Exam? saved = null;
        ExpectFormVersion<Exam>(id);
        return await RunAsync(async () => saved = await exams.SaveAsync(id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu đề thi.", () => LoadAsync(id));
    }

    public Task<IActionResult> OnPostStatusAsync(Guid id, ExamStatus status) =>
        RunAndRedirectAsync(() => exams.SetStatusAsync(id, status, Ct), $"Trạng thái: {Labels.Of(status)}.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostAddQuestionsAsync(Guid id, List<Guid> questionIds) =>
        RunAndRedirectAsync(() => exams.AddQuestionsAsync(id, questionIds, Ct), $"Đã thêm {questionIds.Count} câu.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostRemoveQuestionAsync(Guid id, Guid examQuestionId) =>
        RunAndRedirectAsync(() => exams.RemoveQuestionAsync(id, examQuestionId, Ct), "Đã bỏ câu hỏi.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostAddRuleAsync(Guid id, Guid bankId, Difficulty? difficulty, int count) =>
        RunAndRedirectAsync(() => exams.AddRandomRuleAsync(id, bankId, difficulty, count, Ct), "Đã thêm quy tắc ngẫu nhiên.", () => RedirectToPage(new { id }));

    public Task<IActionResult> OnPostRemoveRuleAsync(Guid id, Guid ruleId) =>
        RunAndRedirectAsync(() => exams.RemoveRandomRuleAsync(id, ruleId, Ct), "Đã xoá quy tắc.", () => RedirectToPage(new { id }));

    private async Task LoadAsync(Guid? id)
    {
        if (id is { } eid) Exam = await exams.GetAsync(eid, Ct);
        Banks = await banks.ListAsync(Ct);
        if (BankId is { } b) BankQuestions = await banks.QuestionsAsync(b, null, null, Ct);
    }
}
