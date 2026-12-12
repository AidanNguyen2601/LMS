using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScimExternalId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ScimExternalId",
                schema: "org",
                table: "users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_TenantId_ScimExternalId",
                schema: "org",
                table: "users",
                columns: new[] { "TenantId", "ScimExternalId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_users_TenantId_ScimExternalId",
                schema: "org",
                table: "users");

            migrationBuilder.DropColumn(
                name: "ScimExternalId",
                schema: "org",
                table: "users");
        }
    }
}
