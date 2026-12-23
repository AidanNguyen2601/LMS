using System.Collections.Concurrent;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Infrastructure.Jobs;

public sealed record JobBeat(string Name, DateTime? LastStartedAt, DateTime? LastFinishedAt, TimeSpan? LastDuration, int Runs, string? LastError, DateTime? LastErrorAt,
    string Machine = "", DateTime? FirstSeen = null);

/// <summary>
/// Nhịp chạy job nền: giữ trong bộ nhớ và ghi xuống bảng org.job_heartbeats (mỗi máy chủ một dòng) để trang Theo dõi hệ thống thấy mọi máy chủ.
/// Lỗi ghi database không làm hỏng job.
/// </summary>
public sealed class JobHeartbeat(IServiceScopeFactory? scopes = null)
{
    public static string MachineName => Environment.MachineName;
    public const string MainJob = "Job nền chính (nhắc hạn, đồng bộ đợt giao, báo cáo định kỳ...)";
    private readonly ConcurrentDictionary<string, JobBeat> _beats = new();

    /// <summary>Thời điểm ứng dụng khởi động (để biết job "chưa từng chạy" là bình thường hay đã đứng).</summary>
    public DateTime StartedAt { get; } = DateTime.UtcNow;

    public void Started(string name, DateTime now) =>
        _beats.AddOrUpdate(name, _ => new JobBeat(name, now, null, null, 0, null, null), (_, b) => b with { LastStartedAt = now });

    public void Finished(string name, DateTime now) =>
        _beats.AddOrUpdate(name, _ => new JobBeat(name, null, now, null, 1, null, null),
            (_, b) => b with { LastFinishedAt = now, LastDuration = b.LastStartedAt is { } s ? now - s : null, Runs = b.Runs + 1 });

    public void Failed(string name, string error, DateTime now) =>
        _beats.AddOrUpdate(name, _ => new JobBeat(name, null, null, null, 0, error, now), (_, b) => b with { LastError = error, LastErrorAt = now });

    public IReadOnlyList<JobBeat> Snapshot() => _beats.Values.OrderBy(b => b.Name).ToList();

    /// <summary>Ghi nhịp hiện tại của job xuống database (dòng của máy chủ này).</summary>
    public async Task PersistAsync(string name, CancellationToken ct = default)
    {
        if (scopes is null || !_beats.TryGetValue(name, out var b)) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var row = await db.Set<JobHeartbeatRecord>().FirstOrDefaultAsync(r => r.Name == name && r.Machine == MachineName, ct);
            if (row is null) { row = new JobHeartbeatRecord { Name = name, Machine = MachineName }; db.Add(row); }
            row.LastStartedAt = b.LastStartedAt; row.LastFinishedAt = b.LastFinishedAt; row.LastDurationMs = (long?)b.LastDuration?.TotalMilliseconds;
            row.Runs = b.Runs; row.LastError = b.LastError is { Length: > 1000 } e ? e[..1000] : b.LastError; row.LastErrorAt = b.LastErrorAt;
            await db.SaveChangesAsync(ct);
            // Dọn dòng của máy chủ đã gỡ từ lâu
            var old = DateTime.UtcNow - DeleteAfter;
            await db.Set<JobHeartbeatRecord>().Where(r => (r.LastFinishedAt ?? r.LastStartedAt ?? r.CreatedAt) < old).ExecuteDeleteAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* không làm hỏng job vì không ghi được nhịp */ }
    }

    /// <summary>Nhịp của mọi máy chủ đang chạy (đọc database), đã ẩn máy chủ cũ — xem <see cref="Visible"/>.</summary>
    public static async Task<List<JobBeat>> AllAsync(DbContext db, DateTime now, CancellationToken ct = default) =>
        Visible((await db.Set<JobHeartbeatRecord>().AsNoTracking().Where(r => (r.LastFinishedAt ?? r.LastStartedAt) > now - HideAfter).ToListAsync(ct))
            .Select(r => new JobBeat(r.Name, r.LastStartedAt, r.LastFinishedAt, r.LastDurationMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null, r.Runs, r.LastError, r.LastErrorAt, r.Machine, r.CreatedAt)), now);

    /// <summary>Không hiện máy chủ im lặng quá 7 ngày; dòng quá 30 ngày bị xoá khi ghi nhịp.</summary>
    public static readonly TimeSpan HideAfter = TimeSpan.FromDays(7);
    public static readonly TimeSpan DeleteAfter = TimeSpan.FromDays(30);
    /// <summary>Máy không phải mới nhất mà im lặng quá 1 ngày thì ẩn (máy đã gỡ).</summary>
    public static readonly TimeSpan SilentAfter = TimeSpan.FromDays(1);

    /// <summary>
    /// Lọc nhịp cần hiện (thuần C#, có unit test): mỗi job luôn hiện máy chạy gần nhất (để thấy job bị đứng). Máy khác bị ẩn khi
    /// đã bị thay — có máy bắt đầu chạy job sau lần chạy cuối của nó (build lại container, tên máy mới) — hoặc im lặng quá 1 ngày.
    /// Nhiều máy chủ chạy cùng lúc thì đều hiện.
    /// </summary>
    public static List<JobBeat> Visible(IEnumerable<JobBeat> beats, DateTime now)
    {
        static DateTime Seen(JobBeat b) => b.LastFinishedAt ?? b.LastStartedAt ?? DateTime.MinValue;
        return beats.GroupBy(b => b.Name).SelectMany(g =>
        {
            var newest = g.Max(Seen);
            return g.Where(b => Seen(b) == newest
                || Seen(b) > now - SilentAfter && !g.Any(o => o.Machine != b.Machine && o.FirstSeen is { } first && first > Seen(b)));
        }).OrderBy(b => b.Name).ThenBy(b => b.Machine).ToList();
    }
}

public enum MonitorLevel { Ok = 0, Warning = 1, Error = 2 }

/// <summary>Số liệu vận hành của một doanh nghiệp (sự cố trong 24 giờ gần nhất, hàng đợi hiện tại).</summary>
public sealed record TenantHealth(Guid TenantId, string Code, string Name, bool IsActive,
    int PendingEvents, int DeadEvents, int StuckOutbox, int WebhookPending, int WebhookFailed24h, int DisabledWebhooks,
    int EmailFailures24h, int JobFailures24h, int MediaQueued, int MediaFailed, string? LastIncident, int EmailPending = 0, int EmailStuck = 0)
{
    public MonitorLevel Level => MonitorRules.Level(this);
}

/// <summary>Xếp mức cảnh báo. Thuần C# — xem tests.</summary>
public static class MonitorRules
{
    public static readonly TimeSpan OutboxStuckAfter = TimeSpan.FromMinutes(10);
    /// <summary>Email chờ quá lâu (worker gửi email ngừng chạy hoặc máy chủ email lỗi kéo dài).</summary>
    public static readonly TimeSpan EmailStuckAfter = TimeSpan.FromMinutes(15);

    /// <summary>Lỗi: sự kiện hết lượt chạy lại, outbox kẹt (nghiệp vụ chưa được xử lý), job nền lỗi. Cần xem: có thứ đang chờ thử lại hoặc đã thất bại một phần.</summary>
    public static MonitorLevel Level(TenantHealth h) =>
        h.DeadEvents > 0 || h.StuckOutbox > 0 || h.JobFailures24h > 0 ? MonitorLevel.Error
        : h.PendingEvents > 0 || h.WebhookFailed24h > 0 || h.DisabledWebhooks > 0 || h.EmailFailures24h > 0 || h.EmailStuck > 0 || h.MediaFailed > 0 ? MonitorLevel.Warning
        : MonitorLevel.Ok;

    /// <summary>Job nền coi là đứng khi lần chạy xong gần nhất cũ hơn 3 chu kỳ (hoặc chưa từng chạy xong sau 3 chu kỳ kể từ khi khởi động).</summary>
    public static bool IsStale(JobBeat? beat, TimeSpan interval, DateTime now, DateTime appStartedAt) =>
        (beat?.LastFinishedAt ?? appStartedAt) < now - 3 * interval - TimeSpan.FromSeconds(30);

    public static string Label(MonitorLevel l) => l switch { MonitorLevel.Error => "Lỗi", MonitorLevel.Warning => "Cần xem", _ => "Ổn" };
}

/// <summary>Tổng hợp tình trạng vận hành của mọi doanh nghiệp cho quản trị nền tảng (truy vấn liên tenant có chủ đích, chỉ đếm — không đọc nội dung).</summary>
public sealed class PlatformMonitorService(DbContext db)
{
    public async Task<List<TenantHealth>> TenantsAsync(DateTime now, CancellationToken ct = default)
    {
        var since = now.AddHours(-24);
        var outboxBefore = now - MonitorRules.OutboxStuckAfter;
        var tenants = await db.Set<Tenant>().AsNoTracking().Where(t => !t.IsPlatform).OrderBy(t => t.Name).Select(t => new { t.Id, t.Code, t.Name, t.IsActive }).ToListAsync(ct);

        static async Task<Dictionary<Guid, int>> Count<T>(IQueryable<T> q, CancellationToken ct) where T : Lms.SharedKernel.Domain.TenantEntity =>
            await q.GroupBy(x => x.TenantId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var events = db.Set<FailedEvent>().IgnoreQueryFilters().AsNoTracking();
        var pending = await Count(events.Where(e => e.Status == FailedEventStatus.Pending), ct);
        var dead = await Count(events.Where(e => e.Status == FailedEventStatus.Dead), ct);
        var outbox = await Count(db.Set<OutboxMessage>().IgnoreQueryFilters().AsNoTracking().Where(o => o.CreatedAt < outboxBefore), ct);
        var deliveries = db.Set<WebhookDelivery>().IgnoreQueryFilters().AsNoTracking();
        var hookPending = await Count(deliveries.Where(d => d.Status == WebhookDeliveryStatus.Pending), ct);
        var hookFailed = await Count(deliveries.Where(d => d.Status == WebhookDeliveryStatus.Failed && (d.UpdatedAt ?? d.CreatedAt) > since), ct);
        var hookDisabled = await Count(db.Set<WebhookEndpoint>().IgnoreQueryFilters().AsNoTracking().Where(w => !w.IsActive && w.DisabledReason != null), ct);
        var incidents = await db.Set<SystemIncident>().IgnoreQueryFilters().AsNoTracking().Where(i => i.LastSeenAt > since)
            .Select(i => new { i.TenantId, i.Kind, i.Count, i.Message, i.LastSeenAt }).ToListAsync(ct);
        var lessons = db.Set<Lesson>().IgnoreQueryFilters().AsNoTracking();
        var mediaQueued = await Count(lessons.Where(l => l.HlsStatus == HlsStatus.Pending || l.HlsStatus == HlsStatus.Processing
                                                          || l.PreviewStatus == PreviewStatus.Pending || l.PreviewStatus == PreviewStatus.Processing), ct);
        var mediaFailed = await Count(lessons.Where(l => l.HlsStatus == HlsStatus.Failed || l.PreviewStatus == PreviewStatus.Failed), ct);
        var emails = db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().IgnoreQueryFilters().AsNoTracking().Where(m => m.Status == Lms.Modules.Engagement.Domain.EmailStatus.Pending);
        var emailPending = await Count(emails, ct);
        var emailBefore = now - MonitorRules.EmailStuckAfter;
        var emailStuck = await Count(emails.Where(m => m.CreatedAt < emailBefore), ct);

        return tenants.Select(t =>
        {
            var inc = incidents.Where(i => i.TenantId == t.Id).ToList();
            var last = inc.OrderByDescending(i => i.LastSeenAt).FirstOrDefault();
            return new TenantHealth(t.Id, t.Code, t.Name, t.IsActive,
                pending.GetValueOrDefault(t.Id), dead.GetValueOrDefault(t.Id), outbox.GetValueOrDefault(t.Id),
                hookPending.GetValueOrDefault(t.Id), hookFailed.GetValueOrDefault(t.Id), hookDisabled.GetValueOrDefault(t.Id),
                inc.Where(i => i.Kind == IncidentKinds.EmailFailed).Sum(i => i.Count), inc.Where(i => i.Kind == IncidentKinds.JobFailed).Sum(i => i.Count),
                mediaQueued.GetValueOrDefault(t.Id), mediaFailed.GetValueOrDefault(t.Id),
                last is null ? null : $"{IncidentKinds.Label(last.Kind)}: {last.Message}",
                emailPending.GetValueOrDefault(t.Id), emailStuck.GetValueOrDefault(t.Id));
        }).OrderByDescending(h => h.Level).ThenBy(h => h.Name).ToList();
    }
}
