using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Admin.Paths;

[HasPermission(Permissions.CoursesManage)]
public sealed class IndexModel(LearningPathService paths) : LmsPageModel
{
    public List<LearningPath> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await paths.ListAsync(Ct);
}
