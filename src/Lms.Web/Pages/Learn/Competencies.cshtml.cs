using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Learn;

/// <summary>Năng lực của tôi: yêu cầu theo chức danh, cấp độ hiện tại, khoảng cách và khoá học gợi ý.</summary>
public sealed class CompetenciesModel(CompetencyService competencies) : LmsPageModel
{
    public CompetencyProfile Profile { get; private set; } = null!;
    public async Task OnGetAsync() => Profile = await competencies.ProfileAsync(UserId, Ct);
}
