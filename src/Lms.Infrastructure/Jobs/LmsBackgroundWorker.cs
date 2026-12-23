using Lms.SharedKernel.Abstractions;
using Lms.Infrastructure.Context;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Jobs;

/// <summary>
/// Job nền chạy định kỳ (Jobs:IntervalSeconds, mặc định 300s) cho từng doanh nghiệp:
/// tự giao đào tạo cho nhân viên mới, mở chu kỳ đào tạo lại, gửi nhắc hạn/quá hạn, nhắc lớp học, nộp bài thi quá giờ.
/// Chạy nhiều instance: khoá phân tán bảo đảm mỗi lượt chỉ một instance chạy job.
/// </summary>
public sealed class LmsBackgroundWorker(IServiceScopeFactory scopes, IDistributedLock distributed, IConfiguration config, ILogger<LmsBackgroundWorker> logger, JobHeartbeat heartbeat) : BackgroundService
{
    /// <summary>Chu kỳ chạy (Jobs:IntervalSeconds, mặc định 300 giây, tối thiểu 30).</summary>
    public TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(30, int.TryParse(config["Jobs:IntervalSeconds"], out var s) ? s : 300));
    public bool Enabled => !string.Equals(config["Jobs:Enabled"], "false", StringComparison.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled) return;
        var interval = Interval;
        try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try { await Task.Delay(interval, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        // Nhiều instance: mỗi lượt chỉ một nơi chạy job (tránh gửi nhắc, báo cáo trùng)
        await using var jobLock = await distributed.TryAcquireAsync("jobs", ct);
        if (jobLock is null) return;
        heartbeat.Started(JobHeartbeat.MainJob, DateTime.UtcNow);
        try { await RunTenantsAsync(ct); }
        finally
        {
            heartbeat.Finished(JobHeartbeat.MainJob, DateTime.UtcNow);
            await heartbeat.PersistAsync(JobHeartbeat.MainJob, CancellationToken.None);
        }
    }

    private async Task RunTenantsAsync(CancellationToken ct)
    {
        List<Guid> tenantIds;
        Guid? platformId = null;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            tenantIds = await db.Set<Tenant>().Where(t => t.IsActive).Select(t => t.Id).ToListAsync(ct);
            platformId = await db.Set<Tenant>().Where(t => t.IsPlatform).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Job nền: không đọc được danh sách doanh nghiệp");
            heartbeat.Failed(JobHeartbeat.MainJob, $"Không đọc được danh sách doanh nghiệp: {ex.GetType().Name}", DateTime.UtcNow);
            return;
        }
        foreach (var tenantId in tenantIds)
        {
            try
            {
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tenantId);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                void Lap(string step) { if (clock.Elapsed.TotalSeconds > 1) logger.Log(clock.Elapsed.TotalSeconds > 5 ? LogLevel.Warning : LogLevel.Information, "Job nền: bước {Step} ở tenant {Tenant} mất {Seconds:0.0} giây", step, tenantId, clock.Elapsed.TotalSeconds); clock.Restart(); }
                var submitted = await scope.ServiceProvider.GetRequiredService<AttemptService>().AutoSubmitExpiredAsync(ct); Lap("tự nộp bài");
                await scope.ServiceProvider.GetRequiredService<CertificateService>().NotifyExpiringAsync(ct); Lap("nhắc chứng chỉ hết hạn");
                await scope.ServiceProvider.GetRequiredService<Lms.Infrastructure.Events.EventRetryService>().RunDueAsync(tenantId, ct); Lap("chạy lại sự kiện");
                await scope.ServiceProvider.GetRequiredService<Lms.Modules.Training.Application.ReportSubscriptionService>().SendDueAsync(ct); Lap("báo cáo định kỳ");
                await scope.ServiceProvider.GetRequiredService<Lms.Modules.Training.Application.CustomReportService>().SendDueAsync(ct); Lap("báo cáo tự dựng");
                // Bảo vệ dữ liệu cá nhân: xoá ảnh camera giám sát thi quá thời hạn lưu (mặc định 90 ngày)
                var retention = int.TryParse(config["Exams:ProctorRetentionDays"], out var days) ? days : 90;
                await scope.ServiceProvider.GetRequiredService<ProctoringService>().PurgeOldSnapshotsAsync(retention, ct);
                // Dọn file tạm của lượt tải lên bị bỏ dở quá 24 giờ
                scope.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.ChunkedUploadService>().CleanupStale(DateTime.UtcNow);
                // Dọn ảnh trình soạn thảo không còn nội dung nào dùng (quá 7 ngày)
                await Lms.Modules.Learning.Application.EditorImageCleanup.RunAsync(scope.ServiceProvider.GetRequiredService<DbContext>(), scope.ServiceProvider.GetRequiredService<Lms.SharedKernel.Abstractions.IFileStorage>(), tenantId, DateTime.UtcNow, ct);
                await scope.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.SurveyService>().CloseExpiredAsync(ct); Lap("dọn dẹp, khảo sát");
                var anonymized = await scope.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserAnonymizer>().AnonymizeDueAsync(ct); Lap("ẩn danh hoá");
                await scope.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.LoginSessionService>().PurgeAsync(ct); Lap("dọn phiên đăng nhập");
                var archived = await scope.ServiceProvider.GetRequiredService<Lms.Infrastructure.Persistence.AuditRetentionService>().RunAsync(ct); Lap("lưu kho nhật ký kiểm toán");
                if (archived > 0) logger.LogInformation("Job nền: lưu kho và xoá {Count} dòng nhật ký kiểm toán quá hạn ở tenant {Tenant}", archived, tenantId);
                if (anonymized > 0) logger.LogInformation("Job nền: tự ẩn danh hoá {Count} người dùng nghỉ việc ở tenant {Tenant}", anonymized, tenantId);
                // Nhóm động (VD nhân viên mới 90 ngày) tính lại trước khi đồng bộ đợt giao → người mới vào nhóm được giao ngay lượt này
                var tz = await Lms.Modules.Training.Application.TenantZones.FindAsync(scope.ServiceProvider.GetRequiredService<DbContext>(), tenantId, ct);
                await scope.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserGroupService>()
                    .RefreshDynamicAsync(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz)), null, ct); Lap("nhóm động");
                var summary = await scope.ServiceProvider.GetRequiredService<TrainingJobs>().RunAsync(ct); Lap("đào tạo (đồng bộ đợt giao, nhắc hạn, lớp học)");
                if (submitted + summary.Synced + summary.Renewed + summary.Reminders + summary.SessionReminders > 0)
                    logger.LogInformation("Tenant {Tenant}: giao mới {Synced}, đào tạo lại {Renewed}, nhắc {Reminders}, nhắc lớp {Sessions}, tự nộp bài {Submitted}",
                        tenantId, summary.Synced, summary.Renewed, summary.Reminders, summary.SessionReminders, submitted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Job nền lỗi ở tenant {Tenant}", tenantId);
                heartbeat.Failed(JobHeartbeat.MainJob, $"{ex.GetType().Name} — {ex.Message}", DateTime.UtcNow);
                await TenantStepAsync(tenantId, "ghi sự cố job nền", sp => sp.GetRequiredService<Lms.Modules.Organization.Application.IncidentService>()
                    .RecordAsync(Lms.Modules.Organization.Application.IncidentKinds.JobFailed, $"{ex.GetType().Name} — {ex.Message}", ct), ct);
            }
            // Cảnh báo chạy riêng: job chính lỗi vẫn báo được cho quản trị
            await TenantStepAsync(tenantId, "cảnh báo hệ thống", sp => sp.GetRequiredService<SystemAlertService>().RunAsync(ct), ct);
        }
        // Sao lưu (toàn hệ thống): chạy trong scope doanh nghiệp nền tảng để báo quản trị nền tảng
        if (platformId is { } pid)
            await TenantStepAsync(pid, "kiểm tra sao lưu", sp => sp.GetRequiredService<BackupMonitorService>().RunAsync(ct), ct);
    }

    /// <summary>Chạy một bước trong scope riêng của doanh nghiệp; lỗi chỉ ghi log (không làm dừng các doanh nghiệp khác).</summary>
    private async Task TenantStepAsync(Guid tenantId, string name, Func<IServiceProvider, Task> step, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tenantId);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await step(scope.ServiceProvider);
            if (sw.Elapsed.TotalSeconds > 1) logger.Log(sw.Elapsed.TotalSeconds > 5 ? LogLevel.Warning : LogLevel.Information, "Job nền: bước {Step} ở tenant {Tenant} mất {Seconds:0.0} giây", name, tenantId, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Job nền: {Step} lỗi ở tenant {Tenant}", name, tenantId);
        }
    }
}
