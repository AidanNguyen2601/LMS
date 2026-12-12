using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CourseIntakes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IntakeId",
                schema: "learning",
                table: "enrollments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "course_intakes",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OpenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CloseAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Capacity = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_intakes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_course_intakes_courses_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "learning",
                        principalTable: "courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_enrollments_IntakeId",
                schema: "learning",
                table: "enrollments",
                column: "IntakeId");

            migrationBuilder.CreateIndex(
                name: "IX_course_intakes_CourseId",
                schema: "learning",
                table: "course_intakes",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_course_intakes_TenantId",
                schema: "learning",
                table: "course_intakes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_course_intakes_TenantId_CourseId",
                schema: "learning",
                table: "course_intakes",
                columns: new[] { "TenantId", "CourseId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_intakes",
                schema: "learning");

            migrationBuilder.DropIndex(
                name: "IX_enrollments_IntakeId",
                schema: "learning",
                table: "enrollments");

            migrationBuilder.DropColumn(
                name: "IntakeId",
                schema: "learning",
                table: "enrollments");
        }
    }
}
