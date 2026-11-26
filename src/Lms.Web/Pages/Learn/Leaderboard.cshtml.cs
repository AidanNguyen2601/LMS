using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class LeaderboardModel(GamificationService game, UserDirectory directory) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public bool Month { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? DepartmentId { get; set; }
    public List<LeaderboardRow> Rows { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];
    public List<Badge> Badges { get; private set; } = [];
    public HashSet<Guid> MyBadges { get; private set; } = [];
    public Guid Me => UserId;

    public async Task OnGetAsync()
    {
        Rows = await game.LeaderboardAsync(Month, DepartmentId, 50, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
        Badges = (await game.BadgesAsync(Ct)).Where(b => b.IsActive).ToList();
        MyBadges = (await game.MineAsync(UserId, Ct)).Badges.Select(b => b.Badge.Id).ToHashSet();
    }
}
