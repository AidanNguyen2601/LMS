using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Export;

/// <summary>
/// Xuất dữ liệu doanh nghiệp chạy nền: quản trị gửi yêu cầu, job nền tạo file zip (<see cref="TenantExportService"/>) vào kho file,
/// báo người yêu cầu (chuông + email), cho tải trong <see cref="KeepFor"/> rồi xoá file.
/// </summary>
public sealed class DataExportService(DbContext db, TenantExportService export, IFileStorage storage, INotificationService notifications, IClock clock,
    ILogger<DataExportService> logger)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(24);
    /// <summary>Lần xuất "đang chạy" quá lâu (máy chủ khởi động lại giữa chừng) thì chạy lại.</summary>
    public static readonly TimeSpan RunningTimeout = TimeSpan.FromHours(6);

    public async Task<DataExport> RequestAsync(Guid userId, bool includeFiles, CancellationToken ct = default)
    {
        if (await db.Set<DataExport>().AnyAsync(x => x.Status == DataExportStatus.Pending || x.Status == DataExportStatus.Running, ct))
            throw new ValidationException("Đang có một lần xuất dữ liệu chưa xong, vui lòng chờ.");
        var row = new DataExport { RequestedBy = userId, IncludeFiles = includeFiles, Status = DataExportStatus.Pending };
        db.Add(row);
        await db.SaveChangesAsync(ct);
        return row;
    }

    public Task<List<DataExport>> RecentAsync(int take = 10, CancellationToken ct = default) =>
        db.Set<DataExport>().AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(take).ToListAsync(ct);

    /// <summary>Đường dẫn file để tải (chỉ khi đã sẵn sàng và chưa hết hạn); tăng số lần tải.</summary>
    public async Task<(string Path, string FileName)> OpenAsync(Guid id, CancellationToken ct = default)
    {
        var row = await db.Set<DataExport>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("lần xuất dữ liệu");
        if (row.Status != DataExportStatus.Ready || row.FileKey is null || row.ExpiresAt <= clock.UtcNow)
            throw new ValidationException("File xuất dữ liệu đã hết hạn hoặc chưa sẵn sàng.");
        var path = storage.GetPhysicalPath(row.FileKey);
        if (!File.Exists(path)) throw new ValidationException("File xuất dữ liệu đã hết hạn hoặc chưa sẵn sàng.");
        row.Downloads++;
        await db.SaveChangesAsync(ct);
        var tenantCode = await db.Set<Tenant>().IgnoreQueryFilters().Where(t => t.Id == row.TenantId).Select(t => t.Code).FirstAsync(ct);
        return (path, $"du-lieu-{tenantCode}-{row.CreatedAt:yyyyMMdd-HHmm}.zip");
    }

    /// <summary>Tạo file cho một yêu cầu của doanh nghiệp hiện tại (worker nền gọi trong scope đã đặt doanh nghiệp).</summary>
    public async Task RunAsync(Guid id, CancellationToken ct = default)
    {
        var row = await db.Set<DataExport>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("lần xuất dữ liệu");
        row.Status = DataExportStatus.Running;
        row.StartedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        var key = $"exports/{row.TenantId}/{row.Id:N}.zip";
        var path = storage.GetPhysicalPath(key);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            TenantExportResult result;
            await using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                result = await export.WriteAsync(row.TenantId, fs, row.IncludeFiles, ct, row.RequestedBy);
            row.Status = DataExportStatus.Ready;
            row.FileKey = key;
            row.SizeBytes = new FileInfo(path).Length;
            row.Tables = result.Tables.Count;
            row.Files = result.Files;
            row.FinishedAt = clock.UtcNow;
            row.ExpiresAt = row.FinishedAt + KeepFor;
            row.Error = null;
            await db.SaveChangesAsync(ct);
            await notifications.NotifyAsync(row.RequestedBy, "Dữ liệu doanh nghiệp đã sẵn sàng để tải",
                "File xuất dữ liệu doanh nghiệp đã tạo xong. Vui lòng tải trong 24 giờ, sau đó file tự xoá.", "/Admin/Export", true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Xuất dữ liệu {ExportId} thất bại", row.Id);
            try { File.Delete(path); } catch (IOException) { }
            db.ChangeTracker.Clear();
            await db.Set<DataExport>().Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, DataExportStatus.Failed)
                .SetProperty(x => x.FinishedAt, clock.UtcNow).SetProperty(x => x.Error, (ex.GetType().Name + ": " + ex.Message).Substring(0, Math.Min(1000, ex.GetType().Name.Length + 2 + ex.Message.Length))), ct);
            await notifications.NotifyAsync(row.RequestedBy, "Xuất dữ liệu doanh nghiệp thất bại",
                "Không tạo được file xuất dữ liệu. Vui lòng thử lại hoặc báo quản trị hệ thống.", "/Admin/Export", true, ct);
        }
    }

    /// <summary>Lần xuất tiếp theo cần chạy của mọi doanh nghiệp (worker nền; chỉ lấy mã, không đọc dữ liệu).</summary>
    public static async Task<(Guid Id, Guid TenantId)?> NextAsync(DbContext db, DateTime now, CancellationToken ct)
    {
        var stale = now - RunningTimeout;
        var next = await db.Set<DataExport>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Status == DataExportStatus.Pending || x.Status == DataExportStatus.Running && x.StartedAt < stale)
            .OrderBy(x => x.CreatedAt).Select(x => new { x.Id, x.TenantId }).FirstOrDefaultAsync(ct);
        return next is null ? null : (next.Id, next.TenantId);
    }

    /// <summary>Xoá file đã hết hạn của mọi doanh nghiệp (dòng giữ lại, trạng thái Hết hạn).</summary>
    public static async Task<int> ExpireAsync(DbContext db, IFileStorage storage, DateTime now, CancellationToken ct)
    {
        var rows = await db.Set<DataExport>().IgnoreQueryFilters().Where(x => x.Status == DataExportStatus.Ready && x.ExpiresAt <= now).ToListAsync(ct);
        foreach (var r in rows)
        {
            if (r.FileKey is { } key) await storage.DeleteAsync(key, ct);
            r.Status = DataExportStatus.Expired;
            r.FileKey = null;
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}
