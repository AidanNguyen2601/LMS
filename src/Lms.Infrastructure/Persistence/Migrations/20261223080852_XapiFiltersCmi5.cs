using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lms.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class XapiFiltersCmi5 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActorKey",
                schema: "learning",
                table: "xapi_statements",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RelatedActivities",
                schema: "learning",
                table: "xapi_statements",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "RelatedAgents",
                schema: "learning",
                table: "xapi_statements",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "MasteryScore",
                schema: "learning",
                table: "content_packages",
                type: "numeric(5,4)",
                precision: 5,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MoveOn",
                schema: "learning",
                table: "content_packages",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_xapi_statements_TenantId_ActorKey",
                schema: "learning",
                table: "xapi_statements",
                columns: new[] { "TenantId", "ActorKey" });
            // Statement đã có: điền định danh actor (mbox/sha1/openid/account) và activity/agent liên quan cơ bản (object + contextActivities, actor)
            migrationBuilder.Sql("""
                UPDATE learning.xapi_statements SET "ActorKey" = CASE
                    WHEN "Raw"->'actor'->>'mbox' IS NOT NULL THEN 'mbox:' || lower(trim("Raw"->'actor'->>'mbox'))
                    WHEN "Raw"->'actor'->>'mbox_sha1sum' IS NOT NULL THEN 'sha1:' || lower(trim("Raw"->'actor'->>'mbox_sha1sum'))
                    WHEN "Raw"->'actor'->>'openid' IS NOT NULL THEN 'openid:' || trim("Raw"->'actor'->>'openid')
                    WHEN "Raw"->'actor'->'account'->>'name' IS NOT NULL THEN 'account:' || rtrim(trim("Raw"->'actor'->'account'->>'homePage'), '/') || '|' || trim("Raw"->'actor'->'account'->>'name')
                    END;
                UPDATE learning.xapi_statements s SET "RelatedAgents" = CASE WHEN "ActorKey" IS NULL THEN '' ELSE E'\n' || "ActorKey" || E'\n' END,
                    "RelatedActivities" = E'\n' || array_to_string(ARRAY(
                        SELECT DISTINCT x FROM (
                            SELECT s."ActivityId" AS x
                            UNION ALL
                            SELECT a->>'id' FROM jsonb_each(CASE WHEN jsonb_typeof(s."Raw"->'context'->'contextActivities') = 'object' THEN s."Raw"->'context'->'contextActivities' ELSE '{}'::jsonb END) e(k, v),
                                 jsonb_array_elements(CASE WHEN jsonb_typeof(e.v) = 'array' THEN e.v ELSE jsonb_build_array(e.v) END) a
                        ) t WHERE x IS NOT NULL AND x <> ''), E'\n') || E'\n';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_xapi_statements_TenantId_ActorKey",
                schema: "learning",
                table: "xapi_statements");

            migrationBuilder.DropColumn(
                name: "ActorKey",
                schema: "learning",
                table: "xapi_statements");

            migrationBuilder.DropColumn(
                name: "RelatedActivities",
                schema: "learning",
                table: "xapi_statements");

            migrationBuilder.DropColumn(
                name: "RelatedAgents",
                schema: "learning",
                table: "xapi_statements");

            migrationBuilder.DropColumn(
                name: "MasteryScore",
                schema: "learning",
                table: "content_packages");

            migrationBuilder.DropColumn(
                name: "MoveOn",
                schema: "learning",
                table: "content_packages");
        }
    }
}
