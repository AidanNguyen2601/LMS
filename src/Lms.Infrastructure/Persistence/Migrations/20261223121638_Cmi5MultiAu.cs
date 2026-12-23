using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Cmi5MultiAu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                schema: "learning",
                table: "content_packages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "UnitTitle",
                schema: "learning",
                table: "content_packages",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_packages_StorageFolder",
                schema: "learning",
                table: "content_packages",
                column: "StorageFolder");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_content_packages_StorageFolder",
                schema: "learning",
                table: "content_packages");

            migrationBuilder.DropColumn(
                name: "SortOrder",
                schema: "learning",
                table: "content_packages");

            migrationBuilder.DropColumn(
                name: "UnitTitle",
                schema: "learning",
                table: "content_packages");
        }
    }
}
