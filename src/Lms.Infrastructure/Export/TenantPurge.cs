using Lms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Lms.Infrastructure.Export;

/// <summary>
/// Xoá toàn bộ dữ liệu của một doanh nghiệp trong database (mọi bảng có TenantId + bảng con user_roles/role_permissions + dòng doanh nghiệp).
/// Dùng cho dữ liệu kiểm thử tải và khi nhập lại doanh nghiệp bị lỗi giữa chừng. Không xoá file. Cần quyền superuser (session_replication_role).
/// </summary>
public static class TenantPurge
{
    public static async Task PurgeAsync(LmsDbContext db, Guid tenantId, CancellationToken ct = default)
    {
        db.Database.SetCommandTimeout(600);
        // Chỉ chèn Guid của doanh nghiệp (không phải dữ liệu người dùng nhập)
        var sql = $"""
            DO $$
            DECLARE r record;
            BEGIN
              SET LOCAL session_replication_role = replica;   -- tạm bỏ qua khoá ngoại/trigger trong giao dịch này
              FOR r IN SELECT c.table_schema, c.table_name FROM information_schema.columns c
                       JOIN information_schema.tables tb ON tb.table_schema = c.table_schema AND tb.table_name = c.table_name AND tb.table_type = 'BASE TABLE'
                       WHERE c.column_name = 'TenantId' AND c.table_schema NOT IN ('pg_catalog','information_schema') LOOP
                EXECUTE format('DELETE FROM %I.%I WHERE "TenantId" = %L', r.table_schema, r.table_name, '{tenantId}');
              END LOOP;
              DELETE FROM org.user_roles ur WHERE NOT EXISTS (SELECT 1 FROM org.users u WHERE u."Id" = ur."UserId");
              DELETE FROM org.role_permissions rp WHERE NOT EXISTS (SELECT 1 FROM org.roles r2 WHERE r2."Id" = rp."RoleId");
              DELETE FROM org.tenants WHERE "Id" = '{tenantId}';
            END $$;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
