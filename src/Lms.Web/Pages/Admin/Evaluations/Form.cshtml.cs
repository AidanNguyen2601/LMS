using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Evaluations;

[HasPermission(Permissions.TrainingManage)]
public sealed class FormModel(EvaluationService evaluations) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    public EvaluationForm F { get; private set; } = null!;

    public async Task OnGetAsync() => F = await evaluations.FormAsync(Id, Ct);

    public Task<IActionResult> OnPostSaveAsync(string title, EvaluationLevel level, string? intro, bool active) =>
        RunAsync(() => evaluations.SaveFormAsync(Id, title, level, intro, active, Ct), Self, "Đã lưu mẫu phiếu.", Reload);

    public Task<IActionResult> OnPostAddQuestionAsync(string text, EvaluationQuestionType type, bool required) =>
        RunAsync(() => evaluations.AddQuestionAsync(Id, text, type, required, Ct), Self, "Đã thêm câu hỏi.", Reload);

    public Task<IActionResult> OnPostDeleteQuestionAsync(Guid questionId) =>
        RunAndRedirectAsync(() => evaluations.DeleteQuestionAsync(Id, questionId, Ct), "Đã xoá câu hỏi.", Self);

    private IActionResult Self() => RedirectToPage(new { id = Id });
    private async Task Reload() => F = await evaluations.FormAsync(Id, Ct);
}
