using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompetencyFramework : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "competencies",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_competencies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "competency_courses",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantsLevel = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_competency_courses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "job_title_competencies",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobTitleId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequiredLevel = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_title_competencies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "user_competencies",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    AssessedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_competencies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_competencies_TenantId",
                schema: "training",
                table: "competencies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_competencies_TenantId_Code",
                schema: "training",
                table: "competencies",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_competency_courses_TenantId",
                schema: "training",
                table: "competency_courses",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_competency_courses_TenantId_CompetencyId_CourseId",
                schema: "training",
                table: "competency_courses",
                columns: new[] { "TenantId", "CompetencyId", "CourseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_job_title_competencies_TenantId",
                schema: "training",
                table: "job_title_competencies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_job_title_competencies_TenantId_JobTitleId_CompetencyId",
                schema: "training",
                table: "job_title_competencies",
                columns: new[] { "TenantId", "JobTitleId", "CompetencyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_user_competencies_TenantId",
                schema: "training",
                table: "user_competencies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_user_competencies_TenantId_UserId_CompetencyId",
                schema: "training",
                table: "user_competencies",
                columns: new[] { "TenantId", "UserId", "CompetencyId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "competencies",
                schema: "training");

            migrationBuilder.DropTable(
                name: "competency_courses",
                schema: "training");

            migrationBuilder.DropTable(
                name: "job_title_competencies",
                schema: "training");

            migrationBuilder.DropTable(
                name: "user_competencies",
                schema: "training");
        }
    }
}
