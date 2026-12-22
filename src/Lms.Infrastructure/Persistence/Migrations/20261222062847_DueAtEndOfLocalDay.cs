using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sửa dữ liệu: hạn "N ngày sau ngày giao" trước đây lưu cuối ngày theo giờ UTC (23:59:59.999999 UTC = 06:59 sáng hôm sau giờ VN).
    /// Dời về cuối ngày (23:59) theo giờ doanh nghiệp của đúng ngày đang hiển thị — hạn chỉ lùi về sau, không ai bị rút ngắn thời gian.
    /// Hạn nhập tay trên form (đã đúng giờ địa phương) không khớp mẫu 23:59:59.999999 UTC nên không bị đổi.
    /// </summary>
    public partial class DueAtEndOfLocalDay : Migration
    {
        private static readonly string[] Tables = ["training.assignment_targets", "learning.enrollments", "learning.path_enrollments"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
                migrationBuilder.Sql($"""
                    UPDATE {table} AS x
                    SET "DueAt" = ((((x."DueAt" AT TIME ZONE tn."TimeZoneId")::date + 1)::timestamp - interval '1 microsecond') AT TIME ZONE tn."TimeZoneId")
                    FROM org.tenants tn
                    WHERE tn."Id" = x."TenantId"
                      AND x."DueAt" IS NOT NULL
                      AND (x."DueAt" AT TIME ZONE 'UTC')::time = time '23:59:59.999999'
                      AND tn."TimeZoneId" IN (SELECT name FROM pg_timezone_names);
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Không hoàn tác: chỉ là chỉnh dữ liệu theo đúng ý nghĩa "cuối ngày".
        }
    }
}
