using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Lms.Infrastructure.Persistence;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Infrastructure.Export;

public sealed record TenantExportTable(string Name, int Rows);
public sealed record TenantExportResult(string TenantCode, List<TenantExportTable> Tables, int Files, long FileBytes);

/// <summary>
/// Quy tắc xuất dữ liệu doanh nghiệp (thuần C#, có unit test): bỏ bảng kỹ thuật, cột/thiết lập bí mật, định dạng giá trị CSV.
/// </summary>
public static partial class TenantExportRules
{
    /// <summary>Bảng kỹ thuật/tạm không thuộc dữ liệu nghiệp vụ hoặc chứa mã bí mật (mã thiết bị, mã fetch cmi5).</summary>
    public static readonly HashSet<string> SkippedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "org.job_heartbeats", "org.outbox_messages", "org.failed_events", "learning.cmi5_fetch_tokens", "engagement.device_tokens",
    };

    [GeneratedRegex("(secret|hash|securitystamp|recoverycodes|^token$)", RegexOptions.IgnoreCase)]
    private static partial Regex SecretColumn();

    [GeneratedRegex("(secret|token|password|hash)", RegexOptions.IgnoreCase)]
    private static partial Regex SecretSetting();

    /// <summary>Cột chứa mật khẩu băm, mã bí mật 2 lớp, khoá ký webhook... — không bao giờ xuất.</summary>
    public static bool IsSecretColumn(string column) => SecretColumn().IsMatch(column);

    /// <summary>Thiết lập doanh nghiệp chứa mã/khoá bí mật (VD scim.token_hash) — không xuất.</summary>
    public static bool IsSecretSetting(string key) => SecretSetting().IsMatch(key);

    /// <summary>Giá trị ô CSV: giờ UTC dạng ISO 8601, số theo dấu chấm, nhị phân base64, mảng nối bằng dấu |.</summary>
    public static string Format(object? v) => v switch
    {
        null or DBNull => "",
        DateTime d => (d.Kind == DateTimeKind.Unspecified ? d : d.ToUniversalTime()).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        byte[] bytes => Convert.ToBase64String(bytes),
        string s => s,
        System.Collections.IEnumerable list => string.Join("|", list.Cast<object?>().Select(Format)),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    /// <summary>Thoát ô CSV; chữ bắt đầu bằng = + - @ được thêm dấu ' (chống CSV injection khi mở bằng Excel).</summary>
    public static string Escape(string s, bool isText)
    {
        if (isText && s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}

/// <summary>
/// Xuất toàn bộ dữ liệu một doanh nghiệp thành file zip: mỗi bảng một file CSV (data/schema.bang.csv, UTF-8 có BOM) và,
/// tuỳ chọn, mọi file đã tải lên (files/...). Danh sách bảng đọc từ database nên bảng mới tự có trong file xuất.
/// Dùng khi doanh nghiệp chuyển hệ thống, lưu trữ khi ngừng dịch vụ hoặc yêu cầu cung cấp dữ liệu cá nhân.
/// </summary>
public sealed class TenantExportService(LmsDbContext db, IFileStorage storage, ICurrentUser user, IClock clock)
{
    private static readonly string[] Schemas = ["org", "learning", "assessment", "training", "engagement", "audit"];

    /// <summary>Ghi file zip vào <paramref name="output"/> (cần stream ghi đồng bộ được, VD file tạm). Ghi nhật ký kiểm toán.</summary>
    public async Task<TenantExportResult> WriteAsync(Guid tenantId, Stream output, bool includeFiles, CancellationToken ct = default, Guid? requestedBy = null)
    {
        var tenant = await db.Set<Lms.Modules.Organization.Domain.Tenant>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
                     ?? throw new NotFoundException("doanh nghiệp");
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        var tables = new List<TenantExportTable>();
        int files = 0; long fileBytes = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            // Đọc nhất quán: một giao dịch REPEATABLE READ cho mọi bảng
            await using var tx = await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
            foreach (var (schema, table) in await TablesAsync(conn, tx, ct))
            {
                var full = $"{schema}.{table}";
                if (TenantExportRules.SkippedTables.Contains(full)) continue;
                var columns = (await ColumnsAsync(conn, tx, schema, table, ct)).Where(c => !TenantExportRules.IsSecretColumn(c)).ToList();
                var where = WhereFor(full, columns);
                if (where is null) continue;   // bảng dùng chung toàn hệ thống
                var rows = await WriteTableAsync(zip, conn, tx, full, columns, where, tenantId, ct);
                tables.Add(new(full, rows));
            }
            await tx.CommitAsync(ct);

            if (includeFiles)
            {
                var root = storage.GetPhysicalPath(tenantId.ToString());
                if (Directory.Exists(root))
                    foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    {
                        ct.ThrowIfCancellationRequested();
                        var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                        zip.CreateEntryFromFile(path, "files/" + rel, CompressionLevel.Fastest);
                        files++;
                        fileBytes += new FileInfo(path).Length;
                    }
            }
            WriteReadme(zip, tenant.Code, tenant.Name, tables, includeFiles, files);
        }

        db.Add(new AuditLog
        {
            TenantId = tenantId, UserId = requestedBy ?? user.UserId, Action = "Export", EntityType = "Tenant", EntityId = tenantId.ToString(), At = clock.UtcNow,
            Changes = $$"""{"includeFiles":{{(includeFiles ? "true" : "false")}},"tables":{{tables.Count}},"files":{{files}}}""",
        });
        await db.SaveChangesAsync(ct);
        return new(tenant.Code, tables, files, fileBytes);
    }

    /// <summary>Điều kiện lọc theo doanh nghiệp. Bảng con không có TenantId đi qua bảng cha; null = không xuất.</summary>
    private static string? WhereFor(string table, List<string> columns) => table switch
    {
        "org.tenants" => "\"Id\" = @t",
        "org.user_roles" => "\"UserId\" IN (SELECT \"Id\" FROM org.users WHERE \"TenantId\" = @t)",
        "org.role_permissions" => "\"RoleId\" IN (SELECT \"Id\" FROM org.roles WHERE \"TenantId\" = @t)",
        "org.tenant_settings" => "\"TenantId\" = @t",
        _ => columns.Contains("TenantId") ? "\"TenantId\" = @t" : null,
    };

    private static async Task<List<(string Schema, string Table)>> TablesAsync(DbConnection conn, DbTransaction tx, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT table_schema, table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE' AND table_schema = ANY(@s) ORDER BY 1, 2";
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter("s", Schemas));
        var list = new List<(string, string)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    }

    private static async Task<List<string>> ColumnsAsync(DbConnection conn, DbTransaction tx, string schema, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT column_name FROM information_schema.columns WHERE table_schema = @s AND table_name = @t ORDER BY ordinal_position";
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter("s", schema));
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter("t", table));
        var list = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    private static async Task<int> WriteTableAsync(ZipArchive zip, DbConnection conn, DbTransaction tx, string table, List<string> columns, string where, Guid tenantId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        // Tên bảng/cột lấy từ information_schema (không do người dùng nhập), vẫn đặt trong dấu nháy kép
        var parts = table.Split('.');
        cmd.CommandText = $"SELECT {string.Join(", ", columns.Select(c => "\"" + c.Replace("\"", "\"\"") + "\""))} FROM \"{parts[0]}\".\"{parts[1]}\" WHERE {where}";
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter("t", tenantId));
        var keyIndex = table == "org.tenant_settings" ? columns.IndexOf("Key") : -1;
        var entry = zip.CreateEntry($"data/{table}.csv", CompressionLevel.Optimal);
        await using var w = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await w.WriteLineAsync(string.Join(",", columns.Select(c => TenantExportRules.Escape(c, true))));
        var rows = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var values = new object[columns.Count];
        while (await r.ReadAsync(ct))
        {
            r.GetValues(values);
            if (keyIndex >= 0 && values[keyIndex] is string key && TenantExportRules.IsSecretSetting(key)) continue;
            await w.WriteLineAsync(string.Join(",", values.Select(v => TenantExportRules.Escape(TenantExportRules.Format(v), v is string))));
            rows++;
        }
        return rows;
    }

    private void WriteReadme(ZipArchive zip, string code, string name, List<TenantExportTable> tables, bool includeFiles, int files)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Dữ liệu doanh nghiệp: {name} (mã {code})");
        sb.AppendLine($"Thời điểm xuất (UTC): {clock.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();
        sb.AppendLine("- data/<schema>.<bảng>.csv: mỗi bảng một file, UTF-8 có BOM, dòng đầu là tên cột. Thời gian theo UTC (ISO 8601), số dùng dấu chấm,");
        sb.AppendLine("  đúng/sai là true/false. Ô chữ bắt đầu bằng = + - @ được thêm dấu ' ở đầu để Excel không chạy như công thức.");
        sb.AppendLine("- Cột Id/...Id là khoá liên kết giữa các bảng (VD enrollments.UserId → users.Id).");
        sb.AppendLine("- Không xuất: mật khẩu băm, mã bí mật xác thực 2 lớp, khoá ký webhook, mã SCIM, mã thiết bị nhận thông báo, bảng kỹ thuật.");
        sb.AppendLine(includeFiles
            ? $"- files/: {files} file đã tải lên (bài giảng, gói SCORM, ảnh...), đường dẫn khớp các cột ...Key / StorageFolder (bỏ phần mã doanh nghiệp ở đầu)."
            : "- Không kèm file bài giảng (chọn \"Kèm file đã tải lên\" khi xuất nếu cần).");
        sb.AppendLine();
        sb.AppendLine("Số dòng từng bảng:");
        foreach (var t in tables) sb.AppendLine($"  {t.Name}: {t.Rows}");
        using var w = new StreamWriter(zip.CreateEntry("README.txt").Open(), new UTF8Encoding(true));
        w.Write(sb.ToString());
    }
}
