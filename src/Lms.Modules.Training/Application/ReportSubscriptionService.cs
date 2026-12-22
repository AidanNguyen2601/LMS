using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

/// <summary>Luật lịch gửi báo cáo định kỳ (thuần).</summary>
public static class ReportScheduleRules
{
    /// <summary>Đầu kỳ hiện tại (UTC): thứ Hai của tuần hoặc ngày 1 của tháng.</summary>
    public static DateTime PeriodStart(ReportFrequency f, DateTime now)
    {
        var day = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc);
        return f == ReportFrequency.Monthly
            ? new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc)
            : day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }

    /// <summary>Đến hạn gửi: chưa gửi lần nào hoặc lần gửi cuối trước đầu kỳ hiện tại (mỗi kỳ gửi đúng một lần).</summary>
    public static bool IsDue(ReportFrequency f, DateTime? lastSentAt, DateTime now) =>
        lastSentAt is null || lastSentAt < PeriodStart(f, now);
}

public sealed record SubscriptionRow(Guid Id, ReportScope Scope, ReportFrequency Frequency, bool Active, DateTime? LastSentAt);

public sealed class ReportSubscriptionService(DbContext db, IClock clock, ITenantContext tenant, ComplianceReportService compliance, DashboardService dashboard, UserDirectory directory, INotificationService notifications,
    IUiTranslator translator)
{
    public async Task<List<SubscriptionRow>> MineAsync(Guid userId, CancellationToken ct = default) =>
        await db.Set<ReportSubscription>().AsNoTracking().Where(s => s.UserId == userId).OrderBy(s => s.Scope)
            .Select(s => new SubscriptionRow(s.Id, s.Scope, s.Frequency, s.Active, s.LastSentAt)).ToListAsync(ct);

    /// <summary>Đăng ký/cập nhật (mỗi người một đăng ký cho mỗi phạm vi). Phạm vi toàn doanh nghiệp cần quyền xem báo cáo; phạm vi nhóm cần quyền báo cáo nhóm.</summary>
    public async Task SaveAsync(ICurrentUser perms, Guid userId, ReportScope scope, ReportFrequency frequency, bool active, CancellationToken ct = default)
    {
        if (scope == ReportScope.Organization && !perms.HasPermission(Permissions.ReportsView)) throw new ForbiddenException("Bạn không có quyền nhận báo cáo toàn doanh nghiệp.");
        if (scope == ReportScope.Team && !perms.HasPermission(Permissions.ReportsTeam)) throw new ForbiddenException("Bạn không có quyền nhận báo cáo nhân viên cấp dưới.");
        var s = await db.Set<ReportSubscription>().FirstOrDefaultAsync(x => x.UserId == userId && x.Scope == scope, ct);
        if (s is null) db.Add(s = new ReportSubscription { UserId = userId, Scope = scope });
        s.Frequency = frequency; s.Active = active;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Gửi các báo cáo đến hạn (job nền, mỗi doanh nghiệp). Trả về số báo cáo đã gửi.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var subs = await db.Set<ReportSubscription>().Where(s => s.Active).ToListAsync(ct);
        var sent = 0;
        // Kiểm tra lại quyền lúc gửi: người đã mất quyền (hoặc bị khoá) không được nhận danh sách nhân viên nữa
        var orgViewers = (await directory.UsersWithPermissionAsync(Permissions.ReportsView, ct)).ToHashSet();
        var teamViewers = (await directory.UsersWithPermissionAsync(Permissions.ReportsTeam, ct)).ToHashSet();
        subs = subs.Where(s => (s.Scope == ReportScope.Team ? teamViewers : orgViewers).Contains(s.UserId)).ToList();
        var tz = await TenantZones.FindAsync(db, tenant.TenantId, ct);
        foreach (var s in subs.Where(s => ReportScheduleRules.IsDue(s.Frequency, s.LastSentAt, now)))
        {
            var report = s.Scope == ReportScope.Team ? await compliance.TeamAsync(s.UserId, ct) : await compliance.BuildAsync(new ComplianceFilter(null, null), ct);
            var extra = s.Scope == ReportScope.Organization ? (await dashboard.BuildAsync(ct)).AtRisk : (int?)null;
            var (title, message, link) = Compose(s, report, extra);
            s.LastSentAt = now;
            await db.SaveChangesAsync(ct);
            var csv = new EmailAttachment($"tuan-thu-dao-tao-{now:yyyyMMdd}.csv", ComplianceReportService.ToCsv(report, tz, translator.LookupFor(await directory.LanguageAsync(s.UserId, ct))), "text/csv");
            await notifications.NotifyAsync(s.UserId, title, message, link, true, new EmailTemplateData(EmailKinds.General, new Dictionary<string, string?>(), csv), ct);
            sent++;
        }
        return sent;
    }

    public static (string Title, string Message, string Link) Compose(ReportSubscription s, ComplianceReport r, int? atRisk)
    {
        var t = r.Totals;
        var period = s.Frequency == ReportFrequency.Monthly ? "tháng" : "tuần";
        var scope = s.Scope == ReportScope.Team ? "nhân viên của bạn" : "toàn doanh nghiệp";
        var lines = new List<string>
        {
            $"Tuân thủ đào tạo {scope}: {t.Rate:0.#}% ({t.CompletedOnTime + t.CompletedLate}/{t.Total - t.Exempt} đã hoàn thành).",
            $"Đang học: {t.InProgress}; chưa bắt đầu: {t.NotStarted}; quá hạn: {t.Overdue}."
        };
        if (atRisk is { } n) lines.Add($"Nguy cơ quá hạn trong 14 ngày tới: {n}.");
        var worst = r.ByDepartment.Where(d => d.Total > 0).OrderBy(d => d.Rate).Take(3).ToList();
        if (worst.Count > 1) lines.Add("Phòng ban cần chú ý: " + string.Join("; ", worst.Select(d => $"{d.Name} {d.Rate:0.#}%")) + ".");
        return ($"Báo cáo đào tạo {period} này", string.Join("\n", lines), s.Scope == ReportScope.Team ? "/Reports/Team" : "/Reports/Dashboard");   // mỗi ý một dòng: dễ đọc, dịch được từng dòng
    }
}
