using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClassroomSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CheckInSecret",
                schema: "training",
                table: "virtual_sessions",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "RequireApproval",
                schema: "training",
                table: "virtual_sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SelfRegistration",
                schema: "training",
                table: "virtual_sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Feedback",
                schema: "training",
                table: "session_attendees",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InstructorRating",
                schema: "training",
                table: "session_attendees",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Rating",
                schema: "training",
                table: "session_attendees",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                schema: "training",
                table: "session_attendees",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CheckInSecret",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "RequireApproval",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "SelfRegistration",
                schema: "training",
                table: "virtual_sessions");

            migrationBuilder.DropColumn(
                name: "Feedback",
                schema: "training",
                table: "session_attendees");

            migrationBuilder.DropColumn(
                name: "InstructorRating",
                schema: "training",
                table: "session_attendees");

            migrationBuilder.DropColumn(
                name: "Rating",
                schema: "training",
                table: "session_attendees");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "training",
                table: "session_attendees");
        }
    }
}
