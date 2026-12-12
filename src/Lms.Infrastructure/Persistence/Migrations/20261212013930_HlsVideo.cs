using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HlsVideo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HlsError",
                schema: "learning",
                table: "lessons",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HlsKey",
                schema: "learning",
                table: "lessons",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HlsStatus",
                schema: "learning",
                table: "lessons",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_lessons_HlsStatus",
                schema: "learning",
                table: "lessons",
                column: "HlsStatus",
                filter: "\"HlsStatus\" IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_lessons_HlsStatus",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "HlsError",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "HlsKey",
                schema: "learning",
                table: "lessons");

            migrationBuilder.DropColumn(
                name: "HlsStatus",
                schema: "learning",
                table: "lessons");
        }
    }
}
