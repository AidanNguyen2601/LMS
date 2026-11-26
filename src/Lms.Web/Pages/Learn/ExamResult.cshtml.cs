using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class ExamResultModel(AttemptService attempts) : LmsPageModel
{
    public ResultView? Result { get; private set; }
    [BindProperty(SupportsGet = true)] public Guid? CourseId { get; set; }

    public async Task OnGetAsync(Guid id) =>
        Result = await attempts.GetResultAsync(UserId, id, CurrentUser.HasPermission(Permissions.AssessmentsGrade), Ct);
}
