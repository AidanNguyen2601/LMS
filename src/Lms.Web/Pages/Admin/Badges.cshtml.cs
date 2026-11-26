using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.GamificationManage)]
public sealed class BadgesModel(GamificationService game) : LmsPageModel
{
    public List<Badge> Items { get; private set; } = [];
    public Badge? Editing { get; private set; }

    public async Task OnGetAsync(Guid? editId) => await LoadAsync(editId);

    public Task<IActionResult> OnPostSaveAsync(Guid? id, string name, string? description, string icon, string color, BadgeRule rule, int threshold, bool isActive) =>
        RunAsync(() => game.SaveBadgeAsync(id, name, description, icon, color, rule, threshold, isActive, Ct), () => RedirectToPage(), "Đã lưu huy hiệu.", () => LoadAsync(id));

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => game.DeleteBadgeAsync(id, Ct), "Đã xoá huy hiệu.", () => RedirectToPage());

    private async Task LoadAsync(Guid? editId)
    {
        Items = await game.BadgesAsync(Ct);
        Editing = Items.FirstOrDefault(b => b.Id == editId);
    }
}
