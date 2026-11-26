using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Sessions;

[HasPermission(Permissions.SessionsManage)]
public sealed class IndexModel(SessionService sessions) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public bool Upcoming { get; set; } = true;
    public List<VirtualSession> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await sessions.ListAsync(Upcoming, Ct);
}
