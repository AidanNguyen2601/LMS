using Lms.Infrastructure.Events;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Admin;

/// <summary>Sự kiện xử lý lỗi: xem lỗi, chạy lại ngay hoặc xoá (kể cả sự kiện đã hết số lần thử).</summary>
[HasPermission(Permissions.SettingsManage)]
public sealed class FailedEventsModel(LmsDbContext db, EventRetryService retry, Lms.Modules.Organization.Application.IncidentService incidents,
    Lms.Modules.Engagement.Application.EmailQueueService emails) : LmsPageModel
{
    public List<Lms.Modules.Engagement.Domain.EmailMessage> FailedEmails { get; private set; } = [];
    public Lms.Modules.Engagement.Application.EmailQueueStats EmailStats { get; private set; } = new(0, 0, null);

    public List<FailedEvent> Rows { get; private set; } = [];
    public List<SystemIncident> Incidents { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Rows = await db.Set<FailedEvent>().AsNoTracking().OrderByDescending(f => f.CreatedAt).Take(200).ToListAsync(Ct);
        Incidents = await incidents.RecentAsync(50, Ct);
        FailedEmails = await emails.RecentFailedAsync(50, Ct);
        EmailStats = await emails.StatsAsync(Ct);
    }

    public Task<IActionResult> OnPostRetryEmailAsync(Guid id) =>
        RunAndRedirectAsync(() => emails.RetryAsync(id, Ct), "Đã đưa email vào hàng đợi gửi lại.", () => RedirectToPage());

    public Task<IActionResult> OnPostRetryAllEmailsAsync() =>
        RunAndRedirectAsync(() => emails.RetryAsync(null, Ct), "Đã đưa mọi email lỗi vào hàng đợi gửi lại.", () => RedirectToPage());

    public Task<IActionResult> OnPostRetryAsync(Guid id) => RunAndRedirectAsync(async () =>
    {
        var row = await db.Set<FailedEvent>().FirstOrDefaultAsync(f => f.Id == id, Ct) ?? throw new NotFoundException("sự kiện");
        row.Status = FailedEventStatus.Pending; row.NextAttemptAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
        await retry.RunDueAsync(row.TenantId, Ct);
        if (await db.Set<FailedEvent>().AnyAsync(f => f.Id == id, Ct)) throw new ValidationException("Chạy lại vẫn lỗi, xem chi tiết lỗi trong bảng.");
    }, "Đã chạy lại thành công.", () => RedirectToPage());

    public Task<IActionResult> OnPostDeleteAsync(Guid id) => RunAndRedirectAsync(async () =>
    {
        var row = await db.Set<FailedEvent>().FirstOrDefaultAsync(f => f.Id == id, Ct) ?? throw new NotFoundException("sự kiện");
        db.Remove(row);
        await db.SaveChangesAsync(Ct);
    }, "Đã xoá sự kiện.", () => RedirectToPage());
}
