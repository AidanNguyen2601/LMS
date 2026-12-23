using Lms.Infrastructure.Jobs;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Platform;

/// <summary>Theo dõi vận hành toàn nền tảng: job nền, hàng đợi, sự cố theo từng doanh nghiệp (chỉ quản trị nền tảng).</summary>
[PlatformAdmin]
public sealed class MonitorModel(PlatformMonitorService monitor, JobHeartbeat heartbeat, LmsBackgroundWorker worker, Microsoft.EntityFrameworkCore.DbContext db,
    BackupMonitorService backups) : LmsPageModel
{
    public List<TenantHealth> Tenants { get; private set; } = [];
    public IReadOnlyList<JobBeat> Jobs { get; private set; } = [];
    public bool JobsEnabled => worker.Enabled;
    public TimeSpan Interval => worker.Interval;
    public bool MainJobStale { get; private set; }
    public DateTime StartedAt => heartbeat.StartedAt;
    public BackupStatus Backup { get; private set; } = new(null, null, null, null);
    public List<string> BackupProblems { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var now = DateTime.UtcNow;
        Tenants = await monitor.TenantsAsync(now, Ct);
        Jobs = await JobHeartbeat.AllAsync(db, now, Ct);   // mọi máy chủ
        // Đứng = không máy chủ nào chạy xong job chính trong 3 chu kỳ
        var latest = Jobs.Where(j => j.Name == JobHeartbeat.MainJob).OrderByDescending(j => j.LastFinishedAt).FirstOrDefault();
        MainJobStale = JobsEnabled && MonitorRules.IsStale(latest, Interval, now, heartbeat.StartedAt);
        Backup = await backups.StatusAsync(Ct);
        BackupProblems = BackupRules.Problems(Backup, now);
    }
}
