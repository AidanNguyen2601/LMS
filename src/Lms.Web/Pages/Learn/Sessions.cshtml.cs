using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Learn;

public sealed class SessionsModel(SessionService sessions) : LmsPageModel
{
    public List<MySession> Items { get; private set; } = [];
    public async Task OnGetAsync() => Items = await sessions.MySessionsAsync(UserId, Ct);
}
