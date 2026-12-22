using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public static class IncidentKinds
{
    public const string EmailFailed = "email";
    public const string JobFailed = "job";

    public static string Label(string kind) => kind switch
    {
        EmailFailed => "Gửi email thất bại",
        JobFailed => "Job nền lỗi",
        _ => kind,
    };
}

/// <summary>Ghi sự cố hệ thống của doanh nghiệp (gửi email lỗi, job nền lỗi). Cùng loại trong 15 phút gộp thành một dòng (tăng Count) để không ghi tràn.</summary>
public sealed class IncidentService(DbContext db, IClock clock)
{
    public static readonly TimeSpan MergeWindow = TimeSpan.FromMinutes(15);
    public const int RetentionDays = 30;

    public async Task RecordAsync(string kind, string message, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var since = now - MergeWindow;
        message = message.Length > 1000 ? message[..1000] : message;
        var row = await db.Set<SystemIncident>().FirstOrDefaultAsync(i => i.Kind == kind && i.LastSeenAt >= since, ct);
        if (row is null) db.Add(new SystemIncident { Kind = kind, Message = message, Count = 1, LastSeenAt = now });
        else { row.Count++; row.LastSeenAt = now; row.Message = message; }
        await db.SaveChangesAsync(ct);
    }

    public Task<List<SystemIncident>> RecentAsync(int take = 100, CancellationToken ct = default) =>
        db.Set<SystemIncident>().AsNoTracking().OrderByDescending(i => i.LastSeenAt).Take(take).ToListAsync(ct);

    public Task<int> PurgeAsync(CancellationToken ct = default)
    {
        var limit = clock.UtcNow.AddDays(-RetentionDays);
        return db.Set<SystemIncident>().Where(i => i.LastSeenAt < limit).ExecuteDeleteAsync(ct);
    }
}

public sealed record IncidentSummary(string Kind, int Count, string LastMessage);

public sealed record AlertSnapshot(int DeadEvents, int StuckEvents, int DisabledWebhooks, IReadOnlyList<IncidentSummary> Incidents);

/// <summary>Luật gửi cảnh báo hệ thống (thuần).</summary>
public static class SystemAlertRules
{
    /// <summary>Hai lần cảnh báo cách nhau ít nhất chừng này (tránh dồn thông báo khi sự cố kéo dài).</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromHours(3);
    /// <summary>Sự kiện chờ chạy lại quá lâu thì coi là kẹt.</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromHours(1);
    /// <summary>Nhắc lại sự kiện kẹt tối đa mỗi ngày một lần.</summary>
    public static readonly TimeSpan StuckRepeat = TimeSpan.FromHours(24);
    /// <summary>Lần chạy đầu (chưa gửi bao giờ): chỉ xét sự cố trong chừng này.</summary>
    public static readonly TimeSpan FirstLookback = TimeSpan.FromHours(24);

    public static bool CanSend(DateTime? lastSentAt, DateTime now) => lastSentAt is null || now - lastSentAt >= MinInterval;

    public static bool IncludeStuck(DateTime? stuckSentAt, DateTime now) => stuckSentAt is null || now - stuckSentAt >= StuckRepeat;

    /// <summary>Nội dung cảnh báo; null khi không có gì cần báo.</summary>
    public static string? Compose(AlertSnapshot s)
    {
        var lines = new List<string>();
        if (s.DeadEvents > 0) lines.Add($"{s.DeadEvents} sự kiện đã hết số lần chạy lại, cần xử lý bằng tay.");
        if (s.StuckEvents > 0) lines.Add($"{s.StuckEvents} sự kiện chờ chạy lại quá 1 giờ.");
        if (s.DisabledWebhooks > 0) lines.Add($"{s.DisabledWebhooks} webhook đã tự tắt do gửi thất bại liên tiếp.");
        foreach (var i in s.Incidents.Where(i => i.Count > 0).OrderBy(i => i.Kind))
            lines.Add($"{IncidentKinds.Label(i.Kind)}: {i.Count} lần (gần nhất: {i.LastMessage}).");
        return lines.Count == 0 ? null : string.Join("\n", lines);   // mỗi ý một dòng: dễ đọc và dịch được từng dòng
    }
}
