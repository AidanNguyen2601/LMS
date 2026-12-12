using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SessionAttendanceImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AttendanceImportAttemptAt",
                schema: "training",
                table: "virtual_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AttendanceImportedAt",
                schema: "training",
                table: "virtual_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AttendedSeconds",
                schema: "training",
                table: "session_attendees",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttendanceImportAttemptAt",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "AttendanceImportedAt",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "AttendedSeconds",
                schema: "training",
                table: "session_attendees");
        }
    }
}
