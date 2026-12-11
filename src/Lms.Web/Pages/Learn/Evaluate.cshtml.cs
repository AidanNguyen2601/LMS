using Lms.Modules.Training.Application;
using Lms.SharedKernel.Errors;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class EvaluateModel(EvaluationService evaluations) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty] public Dictionary<Guid, int?> Ratings { get; set; } = [];
    [BindProperty] public Dictionary<Guid, string?> Texts { get; set; } = [];
    public EvaluationToFill? E { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        try { E = await evaluations.ToFillAsync(Id, UserId, Ct); }
        catch (AppException ex) { FlashError = ex.Message; return RedirectToPage("/Learn/Evaluations"); }
        return Page();
    }

    public Task<IActionResult> OnPostAsync() =>
        RunAsync(async () =>
        {
            var answers = new Dictionary<Guid, (int? Rating, string? Text)>();
            foreach (var key in Ratings.Keys.Union(Texts.Keys))
                answers[key] = (Ratings.GetValueOrDefault(key), Texts.GetValueOrDefault(key));
            await evaluations.SubmitAsync(Id, UserId, answers, Ct);
        }, () => RedirectToPage("/Learn/Evaluations"), "Cảm ơn bạn đã gửi đánh giá!", async () => E = await evaluations.ToFillAsync(Id, UserId, Ct));
}
