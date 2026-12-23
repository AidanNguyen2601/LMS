using System.Globalization;
using System.IO.Compression;
using System.Text;
using Lms.Infrastructure.Export;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Infrastructure.Persistence;

/// <summary>Quy tắc thời hạn lưu nhật ký kiểm toán (thuần C#, có unit test).</summary>
public static class AuditRetentionRules
{
    public const string YearsKey = "audit.retention_years";
    public const string LastRunKey = "audit.retention_ran_at";
    public const int DefaultYears = 5;
    public const int MaxYears = 30;

    /// <summary>Số năm lưu theo cấu hình: trống = 5 năm; 0 = giữ vĩnh viễn; ngoài 0–30 = mặc định.</summary>
    public static int Years(string? setting) =>
        int.TryParse(setting, out var y) && y is >= 0 and <= MaxYears ? y : DefaultYears;

    /// <summary>Dòng ghi trước mốc này được lưu kho rồi xoá; null = giữ vĩnh viễn.</summary>
    public static DateTime? Cutoff(int years, DateTime now) => years <= 0 ? null : now.AddYears(-years);

    /// <summary>Chạy tối đa mỗi ngày một lần.</summary>
    public static bool Due(DateTime? lastRun, DateTime now) => lastRun is null || now - lastRun >= TimeSpan.FromHours(20);
}

public sealed record AuditArchiveFile(string Name, long SizeBytes, DateTime CreatedAt);

/// <summary>
/// Thời hạn lưu nhật ký kiểm toán theo doanh nghiệp: dòng cũ hơn N năm được ghi vào file nén CSV
/// (&lt;doanh nghiệp&gt;/audit-archive/audit-đến-yyyyMMdd-*.csv.gz trong kho file — có trong file xuất dữ liệu kèm file) rồi xoá khỏi database.
/// Job nền gọi theo từng doanh nghiệp, tối đa mỗi ngày một lần.
/// </summary>
public sealed class AuditRetentionService(LmsDbContext db, IFileStorage storage, ITenantSettings settings, ITenantContext tenant, IClock clock)
{
    private const int Batch = 20_000;
    private string Folder => $"{tenant.TenantId}/audit-archive";

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var last = DateTime.TryParse(await settings.GetAsync(AuditRetentionRules.LastRunKey, ct), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null;
        if (!AuditRetentionRules.Due(last, now)) return 0;
        await settings.SetAsync(AuditRetentionRules.LastRunKey, now.ToString("O", CultureInfo.InvariantCulture), ct);
        return await ArchiveAsync(now, ct);
    }

    /// <summary>Lưu kho + xoá dòng quá hạn ngay (không xét lần chạy trước). Trả về số dòng đã xoá.</summary>
    public async Task<int> ArchiveAsync(DateTime now, CancellationToken ct = default)
    {
        if (AuditRetentionRules.Cutoff(AuditRetentionRules.Years(await settings.GetAsync(AuditRetentionRules.YearsKey, ct)), now) is not { } cutoff) return 0;
        var tid = tenant.TenantId;
        var total = 0;
        while (true)
        {
            var rows = await db.Set<AuditLog>().AsNoTracking().Where(a => a.TenantId == tid && a.At < cutoff)
                .OrderBy(a => a.Id).Take(Batch).ToListAsync(ct);
            if (rows.Count == 0) return total;
            // Ghi file trước, xoá sau: lỗi giữa chừng thì không mất dòng nào (lần sau ghi lại vào file mới)
            var key = $"{Folder}/audit-den-{cutoff:yyyyMMdd}-{rows[0].Id}-{rows[^1].Id}.csv.gz";
            var path = storage.GetPhysicalPath(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            await using (var w = new StreamWriter(gz, new UTF8Encoding(true)))
            {
                await w.WriteLineAsync("Id,At,UserId,Action,EntityType,EntityId,Changes");
                foreach (var r in rows)
                    await w.WriteLineAsync(string.Join(",", new object?[] { r.Id, r.At, r.UserId, r.Action, r.EntityType, r.EntityId, r.Changes }
                        .Select(v => TenantExportRules.Escape(TenantExportRules.Format(v), v is string))));
            }
            var maxId = rows[^1].Id;
            total += await db.Set<AuditLog>().Where(a => a.TenantId == tid && a.At < cutoff && a.Id <= maxId).ExecuteDeleteAsync(ct);
        }
    }

    public List<AuditArchiveFile> Files()
    {
        var dir = storage.GetPhysicalPath(Folder);
        if (!Directory.Exists(dir)) return [];
        return new DirectoryInfo(dir).GetFiles("*.csv.gz").OrderByDescending(f => f.CreationTimeUtc)
            .Select(f => new AuditArchiveFile(f.Name, f.Length, f.CreationTimeUtc)).ToList();
    }

    /// <summary>Đường dẫn file lưu kho để tải (chỉ tên file trong thư mục lưu kho của doanh nghiệp hiện tại).</summary>
    public string? FilePath(string name)
    {
        if (name.Contains('/') || name.Contains('\\') || name.Contains("..") || !name.EndsWith(".csv.gz", StringComparison.Ordinal)) return null;
        var path = storage.GetPhysicalPath($"{Folder}/{name}");
        return File.Exists(path) ? path : null;
    }
}
