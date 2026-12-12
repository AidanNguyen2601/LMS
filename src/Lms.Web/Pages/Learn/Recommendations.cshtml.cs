using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Learn;

/// <summary>Khoá học gợi ý cho tôi (theo khoảng cách năng lực, đồng nghiệp cùng chức danh, chủ đề đã học).</summary>
public sealed class RecommendationsModel(RecommendationService recommendations) : LmsPageModel
{
    public List<Recommendation> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await recommendations.ForUserAsync(UserId, 12, Ct);
}
