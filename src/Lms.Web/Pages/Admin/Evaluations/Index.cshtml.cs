using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Evaluations;

[HasPermission(Permissions.TrainingManage)]
public sealed class IndexModel(EvaluationService evaluations) : LmsPageModel
{
    public List<EvaluationOverviewRow> Rows { get; private set; } = [];
    public List<EvaluationForm> Forms { get; private set; } = [];
    [BindProperty] public string NewTitle { get; set; } = "";
    [BindProperty] public EvaluationLevel NewLevel { get; set; } = EvaluationLevel.Reaction;

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostDefaultsAsync() =>
        RunAndRedirectAsync(async () =>
        {
            var n = await evaluations.EnsureDefaultFormsAsync(Ct);
            if (n == 0) throw new Lms.SharedKernel.Errors.ValidationException("Đã có mẫu phiếu cấp 1 và cấp 3.");
        }, "Đã tạo mẫu phiếu chuẩn. Vào từng khoá học để bật đánh giá.", () => RedirectToPage());

    public async Task<IActionResult> OnPostCreateFormAsync()
    {
        Guid id = default;
        return await RunAsync(async () => id = (await evaluations.SaveFormAsync(null, NewTitle, NewLevel, null, true, Ct)).Id,
            () => RedirectToPage("Form", new { id }), "Đã tạo mẫu phiếu. Thêm câu hỏi.", LoadAsync);
    }

    private async Task LoadAsync()
    {
        Rows = await evaluations.OverviewAsync(Ct);
        Forms = await evaluations.FormsAsync(Ct);
    }
}
