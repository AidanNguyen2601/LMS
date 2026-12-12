using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SuccessionPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "succession_plans",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    JobTitleId = table.Column<Guid>(type: "uuid", nullable: false),
                    IncumbentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Criticality = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_succession_plans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "succession_candidates",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Readiness = table.Column<int>(type: "integer", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_succession_candidates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_succession_candidates_succession_plans_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "training",
                        principalTable: "succession_plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_succession_candidates_PlanId",
                schema: "training",
                table: "succession_candidates",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_succession_candidates_TenantId",
                schema: "training",
                table: "succession_candidates",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_succession_candidates_TenantId_PlanId_UserId",
                schema: "training",
                table: "succession_candidates",
                columns: new[] { "TenantId", "PlanId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_succession_plans_TenantId",
                schema: "training",
                table: "succession_plans",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_succession_plans_TenantId_Criticality",
                schema: "training",
                table: "succession_plans",
                columns: new[] { "TenantId", "Criticality" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "succession_candidates",
                schema: "training");

            migrationBuilder.DropTable(
                name: "succession_plans",
                schema: "training");
        }
    }
}
