using Lms.Modules.Training.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Admin.Assignments;

[HasPermission(Permissions.TrainingManage)]
public sealed class IndexModel(AssignmentService assignments) : LmsPageModel
{
    public List<AssignmentListItem> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await assignments.ListAsync(Ct);
}
