using Lms.Infrastructure.Jobs;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Platform;

/// <summary>Theo dõi vận hành toàn nền tảng: job nền, hàng đợi, sự cố theo từng doanh nghiệp (chỉ quản trị nền tảng).</summary>
[PlatformAdmin]
public sealed class MonitorModel(PlatformMonitorService monitor, JobHeartbeat heartbeat, LmsBackgroundWorker worker) : LmsPageModel
{
    public List<TenantHealth> Tenants { get; private set; } = [];
    public IReadOnlyList<JobBeat> Jobs { get; private set; } = [];
    public bool JobsEnabled => worker.Enabled;
    public TimeSpan Interval => worker.Interval;
    public bool MainJobStale { get; private set; }
    public DateTime StartedAt => heartbeat.StartedAt;

    public async Task OnGetAsync()
    {
        var now = DateTime.UtcNow;
        Tenants = await monitor.TenantsAsync(now, Ct);
        Jobs = heartbeat.Snapshot();
        MainJobStale = JobsEnabled && MonitorRules.IsStale(Jobs.FirstOrDefault(j => j.Name == JobHeartbeat.MainJob), Interval, now, heartbeat.StartedAt);
    }
}
