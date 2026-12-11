using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Evaluations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evaluation_forms",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    Intro = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_forms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "result_metrics",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Baseline = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Target = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Actual = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    MeasuredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_result_metrics", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "course_evaluation_settings",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReactionFormId = table.Column<Guid>(type: "uuid", nullable: true),
                    BehaviorFormId = table.Column<Guid>(type: "uuid", nullable: true),
                    BehaviorDelayDays = table.Column<int>(type: "integer", nullable: false),
                    PreTestExamId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_course_evaluation_settings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_course_evaluation_settings_evaluation_forms_BehaviorFormId",
                        column: x => x.BehaviorFormId,
                        principalSchema: "training",
                        principalTable: "evaluation_forms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_course_evaluation_settings_evaluation_forms_ReactionFormId",
                        column: x => x.ReactionFormId,
                        principalSchema: "training",
                        principalTable: "evaluation_forms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_questions",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FormId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_questions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_evaluation_questions_evaluation_forms_FormId",
                        column: x => x.FormId,
                        principalSchema: "training",
                        principalTable: "evaluation_forms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_requests",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FormId = table.Column<Guid>(type: "uuid", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompletionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubjectUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RespondentId = table.Column<Guid>(type: "uuid", nullable: false),
                    AvailableAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Notified = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_requests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_evaluation_requests_evaluation_forms_FormId",
                        column: x => x.FormId,
                        principalSchema: "training",
                        principalTable: "evaluation_forms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_answers",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    QuestionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Rating = table.Column<int>(type: "integer", nullable: true),
                    Text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_answers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_evaluation_answers_evaluation_questions_QuestionId",
                        column: x => x.QuestionId,
                        principalSchema: "training",
                        principalTable: "evaluation_questions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_evaluation_answers_evaluation_requests_RequestId",
                        column: x => x.RequestId,
                        principalSchema: "training",
                        principalTable: "evaluation_requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_course_evaluation_settings_BehaviorFormId",
                schema: "training",
                table: "course_evaluation_settings",
                column: "BehaviorFormId");

            migrationBuilder.CreateIndex(
                name: "IX_course_evaluation_settings_ReactionFormId",
                schema: "training",
                table: "course_evaluation_settings",
                column: "ReactionFormId");

            migrationBuilder.CreateIndex(
                name: "IX_course_evaluation_settings_TenantId",
                schema: "training",
                table: "course_evaluation_settings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_course_evaluation_settings_TenantId_CourseId",
                schema: "training",
                table: "course_evaluation_settings",
                columns: new[] { "TenantId", "CourseId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_answers_QuestionId",
                schema: "training",
                table: "evaluation_answers",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_answers_RequestId_QuestionId",
                schema: "training",
                table: "evaluation_answers",
                columns: new[] { "RequestId", "QuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_answers_TenantId",
                schema: "training",
                table: "evaluation_answers",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_forms_TenantId",
                schema: "training",
                table: "evaluation_forms",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_questions_FormId",
                schema: "training",
                table: "evaluation_questions",
                column: "FormId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_questions_TenantId",
                schema: "training",
                table: "evaluation_questions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_requests_CompletionId_Level",
                schema: "training",
                table: "evaluation_requests",
                columns: new[] { "CompletionId", "Level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_requests_FormId",
                schema: "training",
                table: "evaluation_requests",
                column: "FormId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_requests_TenantId",
                schema: "training",
                table: "evaluation_requests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_requests_TenantId_CourseId_Level",
                schema: "training",
                table: "evaluation_requests",
                columns: new[] { "TenantId", "CourseId", "Level" });

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_requests_TenantId_RespondentId_Status",
                schema: "training",
                table: "evaluation_requests",
                columns: new[] { "TenantId", "RespondentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_result_metrics_TenantId",
                schema: "training",
                table: "result_metrics",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_result_metrics_TenantId_CourseId",
                schema: "training",
                table: "result_metrics",
                columns: new[] { "TenantId", "CourseId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_evaluation_settings",
                schema: "training");

            migrationBuilder.DropTable(
                name: "evaluation_answers",
                schema: "training");

            migrationBuilder.DropTable(
                name: "result_metrics",
                schema: "training");

            migrationBuilder.DropTable(
                name: "evaluation_questions",
                schema: "training");

            migrationBuilder.DropTable(
                name: "evaluation_requests",
                schema: "training");

            migrationBuilder.DropTable(
                name: "evaluation_forms",
                schema: "training");
        }
    }
}
