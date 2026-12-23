using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DynamicUserGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RefreshedAt",
                schema: "org",
                table: "user_groups",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RuleDepartmentId",
                schema: "org",
                table: "user_groups",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RuleHiredWithinDays",
                schema: "org",
                table: "user_groups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RuleIncludeSubDepartments",
                schema: "org",
                table: "user_groups",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "RuleJobTitleId",
                schema: "org",
                table: "user_groups",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RefreshedAt",
                schema: "org",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "RuleDepartmentId",
                schema: "org",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "RuleHiredWithinDays",
                schema: "org",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "RuleIncludeSubDepartments",
                schema: "org",
                table: "user_groups");

            migrationBuilder.DropColumn(
                name: "RuleJobTitleId",
                schema: "org",
                table: "user_groups");
        }
    }
}
