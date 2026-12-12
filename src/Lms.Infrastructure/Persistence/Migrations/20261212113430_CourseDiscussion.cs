using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CourseDiscussion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "course_threads",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    Resolved = table.Column<bool>(type: "boolean", nullable: false),
                    LastActivityAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_threads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_course_threads_courses_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "learning",
                        principalTable: "courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lesson_notes",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Bookmarked = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lesson_notes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_lesson_notes_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "learning",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "course_replies",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Body = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    Accepted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_replies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_course_replies_course_threads_ThreadId",
                        column: x => x.ThreadId,
                        principalSchema: "learning",
                        principalTable: "course_threads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_course_replies_TenantId",
                schema: "learning",
                table: "course_replies",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_course_replies_TenantId_ThreadId",
                schema: "learning",
                table: "course_replies",
                columns: new[] { "TenantId", "ThreadId" });

            migrationBuilder.CreateIndex(
                name: "IX_course_replies_ThreadId",
                schema: "learning",
                table: "course_replies",
                column: "ThreadId");

            migrationBuilder.CreateIndex(
                name: "IX_course_threads_CourseId",
                schema: "learning",
                table: "course_threads",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_course_threads_TenantId",
                schema: "learning",
                table: "course_threads",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_course_threads_TenantId_CourseId_LastActivityAt",
                schema: "learning",
                table: "course_threads",
                columns: new[] { "TenantId", "CourseId", "LastActivityAt" });

            migrationBuilder.CreateIndex(
                name: "IX_lesson_notes_LessonId",
                schema: "learning",
                table: "lesson_notes",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_lesson_notes_TenantId",
                schema: "learning",
                table: "lesson_notes",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_lesson_notes_TenantId_UserId_CourseId",
                schema: "learning",
                table: "lesson_notes",
                columns: new[] { "TenantId", "UserId", "CourseId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_replies",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "lesson_notes",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "course_threads",
                schema: "learning");
        }
    }
}
