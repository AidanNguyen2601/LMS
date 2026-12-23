using System.Globalization;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Jobs;

public sealed record BackupStatus(BackupCheck? LastBackup, BackupCheck? LastOkBackup, BackupCheck? LastVerify, BackupCheck? LastOkVerify);

/// <summary>Quy tắc cảnh báo sao lưu (thuần C#, có unit test).</summary>
public static class BackupRules
{
    /// <summary>Cho phép trễ thêm so với chu kỳ (pg_dump database lớn, container khởi động lại).</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(2);

    /// <summary>
    /// Các vấn đề cần báo. Chưa từng có bản ghi = chưa chạy container backup (VD máy phát triển) → không báo.
    /// </summary>
    public static List<string> Problems(BackupStatus s, DateTime now)
    {
        var list = new List<string>();
        if (s.LastBackup is null) return list;
        if (!s.LastBackup.Ok) list.Add($"Lần sao lưu gần nhất thất bại: {s.LastBackup.Message}");
        var interval = TimeSpan.FromHours(Math.Max(1, s.LastBackup.IntervalHours));
        var lastOk = s.LastOkBackup?.CreatedAt;
        if (lastOk is null || lastOk < now - interval * 2 - Grace)
            list.Add(lastOk is null ? "Chưa có bản sao lưu thành công nào." : $"Sao lưu đã ngừng: bản thành công gần nhất lúc {lastOk:yyyy-MM-dd HH:mm} UTC.");
        var verifyDays = s.LastBackup.VerifyDays;
        if (verifyDays > 0)
        {
            if (s.LastVerify is { Ok: false } v) list.Add($"Kiểm tra khôi phục bản sao lưu thất bại: {v.Message}");
            else if (s.LastOkVerify?.CreatedAt is { } okAt ? okAt < now.AddDays(-verifyDays * 2) - Grace
                     : s.LastOkBackup is { } b && b.CreatedAt < now - Grace)   // script kiểm tra ngay sau lần sao lưu đầu tiên
                list.Add($"Chưa kiểm tra khôi phục bản sao lưu thành công trong {verifyDays * 2} ngày.");
        }
        return list;
    }
}

/// <summary>
/// Theo dõi sao lưu: đọc bảng org.backup_checks (container backup ghi), báo quản trị nền tảng (chuông + email) và đội vận hành (Alerts:Email)
/// khi sao lưu lỗi/ngừng hoặc khôi phục thử thất bại; tối đa 6 giờ một lần. Chạy trong job nền ở scope doanh nghiệp nền tảng.
/// </summary>
public sealed class BackupMonitorService(DbContext db, IClock clock, ITenantSettings settings, INotificationService notifications, IEmailSender email,
    IConfiguration config, ILogger<BackupMonitorService> logger)
{
    public const string LastAlertKey = "alerts.backup_sent_at";
    public static readonly TimeSpan AlertEvery = TimeSpan.FromHours(6);

    public async Task<BackupStatus> StatusAsync(CancellationToken ct = default)
    {
        var q = db.Set<BackupCheck>().AsNoTracking();
        Task<BackupCheck?> Last(string kind, bool okOnly) =>
            q.Where(b => b.Kind == kind && (!okOnly || b.Ok)).OrderByDescending(b => b.CreatedAt).FirstOrDefaultAsync(ct);
        return new(await Last("backup", false), await Last("backup", true), await Last("verify", false), await Last("verify", true));
    }

    public async Task<bool> RunAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await db.Set<BackupCheck>().Where(b => b.CreatedAt < now.AddDays(-90)).ExecuteDeleteAsync(ct);
        var problems = BackupRules.Problems(await StatusAsync(ct), now);
        if (problems.Count == 0) return false;
        var last = DateTime.TryParse(await settings.GetAsync(LastAlertKey, ct), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null;
        if (last is { } l && now - l < AlertEvery) return false;
        await settings.SetAsync(LastAlertKey, now.ToString("O", CultureInfo.InvariantCulture), ct);

        var text = string.Join(" ", problems);
        const string title = "Cảnh báo sao lưu";
        var admins = await db.Set<User>().Where(u => u.IsPlatformAdmin && u.Status == UserStatus.Active).Select(u => u.Id).ToListAsync(ct);
        foreach (var uid in admins) await notifications.NotifyAsync(uid, title, text, "/Platform/Monitor", true, ct);
        if (config["Alerts:Email"] is { Length: > 0 } ops && email.IsConfigured)
        {
            try { await email.SendAsync(ops, $"[LMS] {title}", $"<p>{System.Net.WebUtility.HtmlEncode(text)}</p>", ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Không gửi được email cảnh báo sao lưu cho đội vận hành"); }
        }
        logger.LogWarning("Cảnh báo sao lưu: {Text}", text);
        return true;
    }
}
