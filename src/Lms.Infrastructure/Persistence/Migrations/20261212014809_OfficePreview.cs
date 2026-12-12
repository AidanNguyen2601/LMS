using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfficePreview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PreviewError",
                schema: "learning",
                table: "lessons",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewKey",
                schema: "learning",
                table: "lessons",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreviewStatus",
                schema: "learning",
                table: "lessons",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_lessons_PreviewStatus",
                schema: "learning",
                table: "lessons",
                column: "PreviewStatus",
                filter: "\"PreviewStatus\" IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_lessons_PreviewStatus",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "PreviewError",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "PreviewKey",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "PreviewStatus",
                schema: "learning",
                table: "lessons");
        }
    }
}
