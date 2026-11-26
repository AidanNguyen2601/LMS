using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages;

public sealed class NotificationsModel(NotificationService notifications) : LmsPageModel
{
    public List<Notification> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await notifications.RecentAsync(UserId, 100, Ct);

    public async Task<IActionResult> OnPostReadAllAsync()
    {
        await notifications.MarkReadAsync(UserId, null, Ct);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostOpenAsync(Guid id)
    {
        var item = (await notifications.RecentAsync(UserId, 200, Ct)).FirstOrDefault(n => n.Id == id);
        await notifications.MarkReadAsync(UserId, id, Ct);
        return item?.Link is { } link && Url.IsLocalUrl(link) ? LocalRedirect(link) : RedirectToPage();
    }
}
