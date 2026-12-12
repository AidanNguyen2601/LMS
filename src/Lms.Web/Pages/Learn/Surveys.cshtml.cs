using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

/// <summary>Khảo sát đang mở dành cho tôi và trang trả lời.</summary>
public sealed class SurveysModel(SurveyService surveys) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    public List<Survey> Pending { get; private set; } = [];
    public SurveyForm? Form { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            try { Form = await surveys.FormAsync(id, UserId, Ct); }
            catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; return RedirectToPage(); }
        }
        Pending = await surveys.PendingForAsync(UserId, Ct);
        return Page();
    }

    /// <summary>Form gửi "r_{questionId}" (điểm), "t_{questionId}" (nhận xét), "c_{questionId}" (lựa chọn).</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        var answers = new Dictionary<Guid, (int?, string?, string?)>();
        foreach (var key in Request.Form.Keys.Where(k => k.Length > 2 && k[1] == '_'))
        {
            if (!Guid.TryParse(key[2..], out var qid)) continue;
            var cur = answers.GetValueOrDefault(qid);
            var v = Request.Form[key].ToString();
            answers[qid] = key[0] switch
            {
                'r' => (int.TryParse(v, out var n) ? n : null, cur.Item2, cur.Item3),
                't' => (cur.Item1, v, cur.Item3),
                'c' => (cur.Item1, cur.Item2, v),
                _ => cur,
            };
        }
        return await RunAndRedirectAsync(() => surveys.SubmitAsync(UserId, Id!.Value, answers, Ct), "Cảm ơn bạn đã tham gia khảo sát.", () => RedirectToPage());
    }
}
