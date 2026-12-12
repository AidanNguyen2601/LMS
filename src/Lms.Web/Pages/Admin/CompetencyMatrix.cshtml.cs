using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Ma trận chức danh × năng lực: cấp độ yêu cầu của từng chức danh.</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class CompetencyMatrixModel(CompetencyService competencies) : LmsPageModel
{
    public MatrixData Data { get; private set; } = null!;
    public async Task OnGetAsync() => Data = await competencies.MatrixAsync(Ct);

    /// <summary>Form gửi các ô "c_{jobTitleId}_{competencyId}" (0–5).</summary>
    public Task<IActionResult> OnPostAsync() =>
        RunAndRedirectAsync(() =>
        {
            var cells = new Dictionary<(Guid, Guid), int>();
            foreach (var (k, v) in Request.Form.Where(f => f.Key.StartsWith("c_")))
            {
                var parts = k.Split('_');
                if (parts.Length == 3 && Guid.TryParse(parts[1], out var jt) && Guid.TryParse(parts[2], out var cp) && int.TryParse(v.ToString(), out var lv)) cells[(jt, cp)] = lv;
            }
            return competencies.SaveMatrixAsync(cells, Ct);
        }, "Đã lưu ma trận năng lực.", () => RedirectToPage());
}
