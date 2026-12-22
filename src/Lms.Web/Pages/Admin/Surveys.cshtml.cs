using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Khảo sát độc lập và khảo sát mức độ gắn kết: tạo, soạn câu hỏi, mở/đóng, xem kết quả.</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class SurveysModel(SurveyService surveys, UserDirectory directory) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public SurveyInput Input { get; set; } = new();
    [BindProperty] public DateTime? CloseLocal { get; set; }
    public List<SurveyListRow> Rows { get; private set; } = [];
    public Survey? Survey { get; private set; }
    public SurveyResults? Results { get; private set; }
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync(true);

    public async Task<IActionResult> OnPostSaveAsync()
    {
        Input.CloseAtUtc = CloseLocal is { } l ? Time.ToUtc(l) : null;
        Survey? saved = null;
        ExpectFormVersion<Survey>(Id);
        return await RunAsync(async () => saved = await surveys.SaveAsync(Id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu khảo sát.", () => LoadAsync(false));
    }

    public Task<IActionResult> OnPostAddQuestionAsync(string text, SurveyQuestionType type, string? options, bool required) =>
        RunAndRedirectAsync(() => surveys.AddQuestionAsync(Id!.Value, text, type, options, required, Ct), "Đã thêm câu hỏi.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostDeleteQuestionAsync(Guid questionId) =>
        RunAndRedirectAsync(() => surveys.DeleteQuestionAsync(Id!.Value, questionId, Ct), "Đã xoá câu hỏi.", () => RedirectToPage(new { id = Id }));

    public async Task<IActionResult> OnPostOpenAsync()
    {
        try { Flash = $"Đã mở khảo sát và thông báo cho {await surveys.OpenAsync(Id!.Value, Ct)} người."; }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; }
        return RedirectToPage(new { id = Id });
    }

    public Task<IActionResult> OnPostCloseAsync() => RunAndRedirectAsync(() => surveys.CloseAsync(Id!.Value, Ct), "Đã đóng khảo sát.", () => RedirectToPage(new { id = Id }));
    public Task<IActionResult> OnPostDeleteAsync() => RunAndRedirectAsync(() => surveys.DeleteAsync(Id!.Value, Ct), "Đã xoá khảo sát.", () => RedirectToPage());

    public async Task<IActionResult> OnGetCsvAsync() =>
        File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(await surveys.ExportCsvAsync(Id!.Value, Ct))).ToArray(), "text/csv", $"khao-sat-{DateTime.UtcNow:yyyyMMdd}.csv");

    private async Task LoadAsync(bool fill)
    {
        Rows = await surveys.ListAsync(Ct);
        Departments = await directory.DepartmentsAsync(Ct);
        if (Id is { } id)
        {
            Survey = await surveys.GetAsync(id, Ct);
            if (fill)
            {
                await LoadFormVersionAsync<Survey>(id);
                Input = new SurveyInput { Title = Survey.Title, Description = Survey.Description, Anonymous = Survey.Anonymous, IsEngagement = Survey.IsEngagement, DepartmentIds = Survey.Audience.Select(a => a.DepartmentId).ToList() };
                CloseLocal = Survey.CloseAt is { } c ? Time.ToLocal(c) : null;
            }
            if (Survey.Status != SurveyStatus.Draft) Results = await surveys.ResultsAsync(id, Ct);
        }
    }
}
