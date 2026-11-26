using Lms.Modules.Assessment.Application;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.AssessmentsGrade)]
public sealed class GradingModel(AttemptService attempts, UserDirectory directory) : LmsPageModel
{
    public List<PendingReviewItem> Items { get; private set; } = [];
    public Dictionary<Guid, string> Names { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Items = await attempts.PendingReviewAsync(Ct);
        Names = (await directory.GetManyAsync(Items.Select(i => i.UserId), Ct)).ToDictionary(u => u.Id, u => u.FullName);
    }

    public Task<IActionResult> OnPostAsync(Guid id, decimal points, string? comment) =>
        RunAndRedirectAsync(() => attempts.GradeManualAsync(id, points, comment, UserId, Ct), "Đã lưu điểm.", () => RedirectToPage());
}
