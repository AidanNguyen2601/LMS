using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Lms.Infrastructure.Persistence;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lms.Infrastructure.Export;

/// <summary>Quy tắc đọc lại file xuất (thuần C#, có unit test): CSV đúng RFC 4180 không cắt khoảng trắng, đổi giá trị về dạng COPY của PostgreSQL.</summary>
public static class TenantImportRules
{
    /// <summary>Đọc CSV do <see cref="TenantExportService"/> ghi: dấu phẩy, ngoặc kép, xuống dòng trong ô; giữ nguyên khoảng trắng; bỏ BOM.</summary>
    public static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>();
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false, any = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; } else inQuotes = false; }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inQuotes = true; any = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); any = true; break;
                case '\r': break;
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    if (any || row.Count > 1 || row[0].Length > 0) rows.Add([.. row]);
                    row = []; any = false;
                    break;
                default: field.Append(c); any = true; break;
            }
        }
        if (any || field.Length > 0) { row.Add(field.ToString()); rows.Add([.. row]); }
        return rows;
    }

    /// <summary>
    /// Giá trị CSV xuất → ô COPY (FORMAT csv): null = ô trống không ngoặc; còn lại đặt trong ngoặc kép.
    /// Ô trống ở cột không cho null → chuỗi rỗng; bỏ dấu ' chống công thức Excel đã thêm khi xuất; bytea base64 → \x hex.
    /// </summary>
    public static string? ToCopy(string value, string dataType, bool nullable)
    {
        var isText = dataType is "text" or "character varying";
        if (value.Length == 0) return nullable || !isText ? null : "";
        if (isText && value.Length > 1 && value[0] == '\'' && "=+-@".Contains(value[1])) return value[1..];
        if (dataType == "bytea") return "\\x" + Convert.ToHexString(Convert.FromBase64String(value)).ToLowerInvariant();
        return value;
    }

    /// <summary>Giá trị cho cột bắt buộc không có trong file (cột bí mật bị bỏ khi xuất, hoặc cột mới thêm sau khi xuất).</summary>
    public static string FillFor(string dataType, DateTime now) => dataType switch
    {
        "uuid" => Guid.NewGuid().ToString(),
        "boolean" => "false",
        "integer" or "bigint" or "numeric" or "smallint" => "0",
        "timestamp with time zone" => now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
        "date" => now.ToString("yyyy-MM-dd"),
        "jsonb" => "{}",
        "bytea" => "\\x",
        _ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),   // chuỗi ngẫu nhiên (mã bí mật sinh lại)
    };

    public static string Quote(string? v) => v is null ? "" : "\"" + v.Replace("\"", "\"\"") + "\"";
}

public sealed record TenantImportResult(Guid TenantId, string Code, int Tables, long Rows, int Files, List<string> Warnings);

/// <summary>
/// Nhập lại một doanh nghiệp từ file zip do <see cref="TenantExportService"/> tạo (chuyển doanh nghiệp sang máy chủ khác, khôi phục riêng một doanh nghiệp).
/// Giữ nguyên Id (Guid không trùng giữa máy chủ). Từ chối nếu đã có doanh nghiệp cùng Id hoặc cùng mã. Một giao dịch: lỗi thì không nhập gì.
/// Sau khi nhập: không có mật khẩu (người dùng dùng SSO hoặc "Quên mật khẩu"; có thể đặt mật khẩu cho một quản trị), 2FA tắt,
/// khoá ký webhook/token SCIM sinh lại hoặc trống, email/webhook đang chờ không gửi lại. Cần quyền superuser PostgreSQL (tạm tắt kiểm tra khoá ngoại khi chép).
/// </summary>
public sealed class TenantImportService(LmsDbContext db, IFileStorage storage, IPasswordHasher hasher, IClock clock)
{
    private static readonly string[] Schemas = ["org", "learning", "assessment", "training", "engagement", "audit"];

    public async Task<TenantImportResult> ImportAsync(string zipPath, string? adminEmail = null, string? adminPassword = null, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        string Read(ZipArchiveEntry e) { using var r = new StreamReader(e.Open(), Encoding.UTF8); return r.ReadToEnd(); }
        var tenantEntry = zip.GetEntry("data/org.tenants.csv") ?? throw new ValidationException("File không phải file xuất dữ liệu doanh nghiệp (thiếu data/org.tenants.csv).");
        var tenantRows = TenantImportRules.ParseCsv(Read(tenantEntry));
        if (tenantRows.Count != 2) throw new ValidationException("File xuất phải chứa đúng một doanh nghiệp.");
        string Col(string name) => tenantRows[1][Array.IndexOf(tenantRows[0], name)];
        var tenantId = Guid.Parse(Col("Id"));
        var code = Col("Code");
        if (await db.Set<Lms.Modules.Organization.Domain.Tenant>().IgnoreQueryFilters().AnyAsync(t => t.Id == tenantId || t.Code == code, ct))
            throw new ValidationException($"Đã có doanh nghiệp mã {code} (hoặc cùng Id) trên máy chủ này.");

        var warnings = new List<string>();
        long totalRows = 0; var tables = 0;
        var now = clock.UtcNow;
        db.Database.SetCommandTimeout(1800);
        await db.Database.OpenConnectionAsync(ct);
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            try { await Exec(conn, tx, "SET LOCAL session_replication_role = replica", ct); }   // chép theo bất kỳ thứ tự nào; khoá ngoại tự khớp vì giữ nguyên Id
            catch (PostgresException ex) when (ex.SqlState == "42501") { throw new ValidationException("Cần tài khoản PostgreSQL có quyền superuser để nhập dữ liệu doanh nghiệp."); }
            var dbColumns = await ColumnsAsync(conn, tx, ct);
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("data/") && e.FullName.EndsWith(".csv")).OrderBy(e => e.FullName))
            {
                var table = entry.FullName[5..^4];
                if (!dbColumns.TryGetValue(table, out var cols)) { warnings.Add($"Bỏ qua bảng {table} (máy chủ này không có)."); continue; }
                var rows = TenantImportRules.ParseCsv(Read(entry));
                if (rows.Count == 0) continue;
                var header = rows[0];
                var used = header.Select((h, i) => (Name: h, Index: i)).Where(h => cols.TryGetValue(h.Name, out var ci) && !ci.Identity).ToList();   // cột tự tăng (Id nhật ký kiểm toán): để máy chủ mới tự sinh
                foreach (var extra in header.Where(h => !cols.ContainsKey(h))) warnings.Add($"Bỏ qua cột {table}.{extra} (máy chủ này không có).");
                var fill = cols.Where(c => !header.Contains(c.Key) && !c.Value.Nullable && !c.Value.HasDefault).Select(c => c.Key).ToList();
                var names = used.Select(u => u.Name).Concat(fill).Select(n => "\"" + n.Replace("\"", "\"\"") + "\"");
                var parts = table.Split('.');
                await using (var writer = await conn.BeginTextImportAsync($"COPY \"{parts[0]}\".\"{parts[1]}\" ({string.Join(",", names)}) FROM STDIN (FORMAT csv)", ct))
                {
                    foreach (var row in rows.Skip(1))
                    {
                        if (row.Length != header.Length) throw new ValidationException($"File hỏng: bảng {table} có dòng sai số cột.");
                        var values = used.Select(u => TenantImportRules.Quote(TenantImportRules.ToCopy(row[u.Index], cols[u.Name].DataType, cols[u.Name].Nullable)))
                            .Concat(fill.Select(f => TenantImportRules.Quote(TenantImportRules.FillFor(cols[f].DataType, now))));
                        await writer.WriteLineAsync(string.Join(",", values));
                        totalRows++;
                    }
                }
                tables++;
            }
            if (!await ScalarExistsAsync(conn, tx, "SELECT 1 FROM org.tenants WHERE \"Id\" = @t", tenantId, ct)) throw new ValidationException("File xuất thiếu dòng doanh nghiệp.");

            // Không gửi lại email/webhook đang chờ của máy chủ cũ; 2FA tắt khi không có khoá bí mật; lần xuất cũ không tải được
            await Exec(conn, tx, """
                UPDATE engagement.email_messages SET "Status" = 2, "LastError" = 'Nhập từ file xuất: không gửi lại' WHERE "TenantId" = @t AND "Status" = 0;
                UPDATE org.webhook_deliveries SET "Status" = 2, "LastError" = 'Nhập từ file xuất: không gửi lại' WHERE "TenantId" = @t AND "Status" = 0;
                UPDATE org.data_exports SET "Status" = 4, "FileKey" = NULL WHERE "TenantId" = @t;
                UPDATE org.users SET "TwoFactorEnabled" = false WHERE "TenantId" = @t AND "TwoFactorSecret" IS NULL;
                """, ct, tenantId);
            if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrEmpty(adminPassword))
            {
                await using var cmd = new NpgsqlCommand("""UPDATE org.users SET "PasswordHash" = @h, "MustChangePassword" = true WHERE "TenantId" = @t AND "NormalizedEmail" = @e""", conn, tx);
                cmd.Parameters.AddWithValue("h", hasher.Hash(adminPassword));
                cmd.Parameters.AddWithValue("t", tenantId);
                cmd.Parameters.AddWithValue("e", Lms.SharedKernel.Text.TextUtil.NormalizeEmail(adminEmail));
                if (await cmd.ExecuteNonQueryAsync(ct) == 0) warnings.Add($"Không thấy người dùng {adminEmail} để đặt mật khẩu.");
            }
            await tx.CommitAsync(ct);
        }

        // File đã tải lên: giải nén vào thư mục của doanh nghiệp (chặn đường dẫn ra ngoài)
        var files = 0;
        var root = storage.GetPhysicalPath(tenantId.ToString());
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("files/") && !e.FullName.EndsWith('/')))
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName[6..]));
            if (!SafeZipPath.IsInside(root, target)) { warnings.Add($"Bỏ qua file có đường dẫn không hợp lệ: {entry.FullName}"); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            files++;
        }

        db.Add(new AuditLog { TenantId = tenantId, Action = "Import", EntityType = "Tenant", EntityId = tenantId.ToString(), At = now,
            Changes = $$"""{"tables":{{tables}},"rows":{{totalRows}},"files":{{files}}}""" });
        await db.SaveChangesAsync(ct);
        return new(tenantId, code, tables, totalRows, files, warnings);
    }

    private sealed record ColumnInfo(string DataType, bool Nullable, bool HasDefault, bool Identity);

    private static async Task<Dictionary<string, Dictionary<string, ColumnInfo>>> ColumnsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT c.table_schema || '.' || c.table_name, c.column_name, c.data_type, c.is_nullable = 'YES', c.column_default IS NOT NULL OR c.is_identity = 'YES', c.is_identity = 'YES'
            FROM information_schema.columns c JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
            WHERE c.table_schema = ANY(@s)
            """, conn, tx);
        cmd.Parameters.AddWithValue("s", Schemas);
        var map = new Dictionary<string, Dictionary<string, ColumnInfo>>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            if (!map.TryGetValue(r.GetString(0), out var cols)) map[r.GetString(0)] = cols = [];
            cols[r.GetString(1)] = new ColumnInfo(r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), r.GetBoolean(5));
        }
        return map;
    }

    private static async Task Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct, Guid? tenantId = null)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        if (tenantId is { } t) cmd.Parameters.AddWithValue("t", t);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> ScalarExistsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, Guid tenantId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("t", tenantId);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }
}

/// <summary>Kiểm tra đường dẫn nằm trong thư mục gốc (chống path traversal khi giải nén).</summary>
internal static class SafeZipPath
{
    public static bool IsInside(string root, string candidate) =>
        Path.GetFullPath(candidate).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
