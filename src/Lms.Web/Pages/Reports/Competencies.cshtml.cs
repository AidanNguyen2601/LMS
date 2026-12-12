using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Reports;

/// <summary>Khoảng cách năng lực của nhân viên cấp dưới và đánh giá cấp độ.</summary>
[HasPermission(Permissions.ReportsTeam)]
public sealed class CompetenciesModel(CompetencyService competencies) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? UserFilter { get; set; }
    public List<TeamGapRow> Rows { get; private set; } = [];
    public CompetencyProfile? Profile { get; private set; }
    private bool All => CurrentUser.HasPermission(Permissions.TrainingManage);

    public async Task OnGetAsync()
    {
        Rows = await competencies.TeamGapsAsync(UserId, All, Ct);
        if (UserFilter is { } uid && Rows.Any(r => r.UserId == uid)) Profile = await competencies.ProfileAsync(uid, Ct);
    }

    public Task<IActionResult> OnPostAssessAsync(Guid userId, Guid competencyId, int level, string? note) =>
        RunAndRedirectAsync(() => competencies.AssessAsync(UserId, All, userId, competencyId, level, note, Ct), "Đã lưu đánh giá năng lực.", () => RedirectToPage(new { userFilter = userId }));
}
