using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Instructors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InstructorExpenseId",
                schema: "training",
                table: "virtual_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "InstructorProfileId",
                schema: "training",
                table: "virtual_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "instructors",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    FullName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Organization = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Expertise = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    HourlyRate = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Bio = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instructors", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_virtual_sessions_TenantId_InstructorProfileId_StartAt",
                schema: "training",
                table: "virtual_sessions",
                columns: new[] { "TenantId", "InstructorProfileId", "StartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_instructors_TenantId",
                schema: "training",
                table: "instructors",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_instructors_TenantId_UserId",
                schema: "training",
                table: "instructors",
                columns: new[] { "TenantId", "UserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "instructors",
                schema: "training");

            migrationBuilder.DropIndex(
                name: "IX_virtual_sessions_TenantId_InstructorProfileId_StartAt",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "InstructorExpenseId",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "InstructorProfileId",
                schema: "training",
                table: "virtual_sessions");
        }
    }
}
