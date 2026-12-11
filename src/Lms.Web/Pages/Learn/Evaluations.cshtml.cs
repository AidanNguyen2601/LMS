using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Learn;

/// <summary>Phiếu đánh giá cần trả lời: đánh giá khoá học (học viên) và đánh giá áp dụng sau đào tạo (quản lý).</summary>
public sealed class EvaluationsModel(EvaluationService evaluations) : LmsPageModel
{
    public List<PendingEvaluation> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await evaluations.PendingForAsync(UserId, Ct);
}
