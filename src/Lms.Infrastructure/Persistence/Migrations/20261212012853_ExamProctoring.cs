using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExamProctoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CameraSnapshots",
                schema: "assessment",
                table: "exams",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "MaxViolations",
                schema: "assessment",
                table: "exams",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "ProctorEnabled",
                schema: "assessment",
                table: "exams",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RequireFullscreen",
                schema: "assessment",
                table: "exams",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProctorConsentAt",
                schema: "assessment",
                table: "exam_attempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ViolationCount",
                schema: "assessment",
                table: "exam_attempts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "attempt_events",
                schema: "assessment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Counted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attempt_events_exam_attempts_AttemptId",
                        column: x => x.AttemptId,
                        principalSchema: "assessment",
                        principalTable: "exam_attempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attempt_snapshots",
                schema: "assessment",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CapturedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SizeBytes = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attempt_snapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_attempt_snapshots_exam_attempts_AttemptId",
                        column: x => x.AttemptId,
                        principalSchema: "assessment",
                        principalTable: "exam_attempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_attempt_events_AttemptId_At",
                schema: "assessment",
                table: "attempt_events",
                columns: new[] { "AttemptId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_attempt_events_TenantId",
                schema: "assessment",
                table: "attempt_events",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_attempt_snapshots_AttemptId_CapturedAt",
                schema: "assessment",
                table: "attempt_snapshots",
                columns: new[] { "AttemptId", "CapturedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_attempt_snapshots_CapturedAt",
                schema: "assessment",
                table: "attempt_snapshots",
                column: "CapturedAt");

            migrationBuilder.CreateIndex(
                name: "IX_attempt_snapshots_TenantId",
                schema: "assessment",
                table: "attempt_snapshots",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempt_events",
                schema: "assessment");

            migrationBuilder.DropTable(
                name: "attempt_snapshots",
                schema: "assessment");

            migrationBuilder.DropColumn(
                name: "CameraSnapshots",
                schema: "assessment",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "MaxViolations",
                schema: "assessment",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "ProctorEnabled",
                schema: "assessment",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "RequireFullscreen",
                schema: "assessment",
                table: "exams");

            migrationBuilder.DropColumn(
                name: "ProctorConsentAt",
                schema: "assessment",
                table: "exam_attempts");

            migrationBuilder.DropColumn(
                name: "ViolationCount",
                schema: "assessment",
                table: "exam_attempts");
        }
    }
}
