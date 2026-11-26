using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.QuestionBanks;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class QuestionModel(QuestionBankService banks) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid BankId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    public string BankName { get; private set; } = "";
    [BindProperty] public QuestionInput Input { get; set; } = new();
    public bool TrueIsCorrect => Input.Type != QuestionType.TrueFalse || Input.Options.FirstOrDefault(o => o.Text == "Đúng")?.IsCorrect != false;

    public async Task OnGetAsync()
    {
        BankName = (await banks.GetAsync(BankId, Ct)).Name;
        if (Id is { } id)
        {
            var q = await banks.GetQuestionAsync(id, Ct);
            Input = new QuestionInput
            {
                Type = q.Type, Text = q.Text, Explanation = q.Explanation, Difficulty = q.Difficulty, Points = q.Points, Tags = q.Tags, IsActive = q.IsActive,
                Options = q.Options.Select(o => new OptionInput { Text = o.Text, IsCorrect = o.IsCorrect }).ToList(),
            };
        }
    }

    public async Task<IActionResult> OnPostAsync(bool next, bool tfAnswer = true)
    {
        if (Input.Type == QuestionType.TrueFalse)
            Input.Options = [new() { Text = "Đúng", IsCorrect = tfAnswer }, new() { Text = "Sai", IsCorrect = !tfAnswer }];
        return await RunAsync(() => banks.SaveQuestionAsync(BankId, Id, Input, Ct),
            () => next ? RedirectToPage(new { bankId = BankId, id = (Guid?)null }) : RedirectToPage("Detail", new { id = BankId }), "Đã lưu câu hỏi.",
            async () => BankName = (await banks.GetAsync(BankId, Ct)).Name);
    }

    public Task<IActionResult> OnPostDeleteAsync() =>
        RunAndRedirectAsync(() => banks.DeleteQuestionAsync(Id!.Value, Ct), "Đã xoá câu hỏi.", () => RedirectToPage("Detail", new { id = BankId }));
}
