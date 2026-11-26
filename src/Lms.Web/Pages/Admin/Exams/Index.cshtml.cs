using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Admin.Exams;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class IndexModel(ExamAdminService exams) : LmsPageModel
{
    public List<ExamListItem> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await exams.ListAsync(Ct);
}
