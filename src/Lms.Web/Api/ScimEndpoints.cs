using System.Text.Json;
using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Application.Scim;

namespace Lms.Web.Api;

/// <summary>
/// SCIM 2.0 (RFC 7644) cho đồng bộ nhân sự từ Entra ID/Okta/HRM: /scim/v2/Users và /scim/v2/Groups (nhóm = phòng ban). Xác thực bằng token của doanh nghiệp (Cấu hình → Đồng bộ nhân sự SCIM).
/// Không dùng cookie nên không chịu CSRF; mọi lỗi trả theo định dạng SCIM.
/// </summary>
public static class ScimEndpoints
{
    private const string ErrorSchema = "urn:ietf:params:scim:api:messages:2.0:Error";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static void MapScim(this WebApplication app)
    {
        var g = app.MapGroup("/scim/v2").AllowAnonymous().AddEndpointFilter(ScimFilter).RequireRateLimiting("scim");

        g.MapGet("/ServiceProviderConfig", () => Ok(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { "urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig" },
            ["patch"] = new { supported = true }, ["bulk"] = new { supported = false, maxOperations = 0, maxPayloadSize = 0 },
            ["filter"] = new { supported = true, maxResults = ScimService.MaxCount }, ["changePassword"] = new { supported = false },
            ["sort"] = new { supported = false }, ["etag"] = new { supported = false },
            ["authenticationSchemes"] = new[] { new { type = "oauthbearertoken", name = "Bearer token", description = "Token tạo ở Cấu hình → Đồng bộ nhân sự SCIM" } },
        }));
        g.MapGet("/ResourceTypes", () => Ok(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:ListResponse" }, ["totalResults"] = 2, ["startIndex"] = 1, ["itemsPerPage"] = 2,
            ["Resources"] = new object[]
            {
                new { schemas = new[] { "urn:ietf:params:scim:schemas:core:2.0:ResourceType" }, id = "User", name = "User", endpoint = "/Users", schema = ScimService.UserSchema,
                    schemaExtensions = new[] { new { schema = ScimParser.EnterpriseSchema, required = false } } },
                new { schemas = new[] { "urn:ietf:params:scim:schemas:core:2.0:ResourceType" }, id = "Group", name = "Group", endpoint = "/Groups", schema = ScimGroupService.GroupSchema },
            },
        }));
        g.MapGet("/Schemas", () => Ok(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:ListResponse" }, ["totalResults"] = 3, ["startIndex"] = 1, ["itemsPerPage"] = 3,
            ["Resources"] = new[] { new { id = ScimService.UserSchema, name = "User" }, new { id = ScimParser.EnterpriseSchema, name = "EnterpriseUser" }, new { id = ScimGroupService.GroupSchema, name = "Group" } },
        }));

        g.MapGet("/Users", async (ScimService s, string? filter, int? startIndex, int? count, CancellationToken ct) =>
        {
            var r = await s.ListAsync(filter, startIndex ?? 1, count ?? ScimService.MaxCount, ct);
            return Ok(new Dictionary<string, object?>
            {
                ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:ListResponse" }, ["totalResults"] = r.Total, ["startIndex"] = r.StartIndex,
                ["itemsPerPage"] = r.Resources.Count, ["Resources"] = r.Resources,
            });
        });
        g.MapGet("/Users/{id:guid}", async (Guid id, ScimService s, CancellationToken ct) => Ok(await s.GetAsync(id, ct)));
        g.MapPost("/Users", async (HttpRequest req, ScimService s, CancellationToken ct) =>
        {
            var created = await s.CreateAsync(await BodyAsync(req, ct), ct);
            return Ok(created, 201, created["meta"] is Dictionary<string, object?> m ? m["location"]?.ToString() : null);
        });
        g.MapPut("/Users/{id:guid}", async (Guid id, HttpRequest req, ScimService s, CancellationToken ct) => Ok(await s.ReplaceAsync(id, await BodyAsync(req, ct), ct)));
        g.MapPatch("/Users/{id:guid}", async (Guid id, HttpRequest req, ScimService s, CancellationToken ct) => Ok(await s.PatchAsync(id, await BodyAsync(req, ct), ct)));
        g.MapDelete("/Users/{id:guid}", async (Guid id, ScimService s, CancellationToken ct) => { await s.DeactivateAsync(id, ct); return Results.NoContent(); });

        // Groups = phòng ban (tên nhóm = tên phòng ban, thành viên = nhân viên của phòng ban). excludedAttributes=members: Entra dùng khi dò nhóm
        g.MapGet("/Groups", async (ScimGroupService s, string? filter, int? startIndex, int? count, string? excludedAttributes, CancellationToken ct) =>
        {
            var r = await s.ListAsync(filter, startIndex ?? 1, count ?? ScimService.MaxCount, !Excludes(excludedAttributes, "members"), ct);
            return Ok(new Dictionary<string, object?>
            {
                ["schemas"] = new[] { "urn:ietf:params:scim:api:messages:2.0:ListResponse" }, ["totalResults"] = r.Total, ["startIndex"] = r.StartIndex,
                ["itemsPerPage"] = r.Resources.Count, ["Resources"] = r.Resources,
            });
        });
        g.MapGet("/Groups/{id:guid}", async (Guid id, ScimGroupService s, string? excludedAttributes, CancellationToken ct) =>
            Ok(await s.GetAsync(id, !Excludes(excludedAttributes, "members"), ct)));
        g.MapPost("/Groups", async (HttpRequest req, ScimGroupService s, CancellationToken ct) =>
        {
            var created = await s.CreateAsync(await BodyAsync(req, ct), ct);
            return Ok(created, 201, created["meta"] is Dictionary<string, object?> m ? m["location"]?.ToString() : null);
        });
        g.MapPut("/Groups/{id:guid}", async (Guid id, HttpRequest req, ScimGroupService s, CancellationToken ct) => Ok(await s.ReplaceAsync(id, await BodyAsync(req, ct), ct)));
        g.MapPatch("/Groups/{id:guid}", async (Guid id, HttpRequest req, ScimGroupService s, CancellationToken ct) => Ok((await s.PatchAsync(id, await BodyAsync(req, ct), ct))!));
        g.MapDelete("/Groups/{id:guid}", async (Guid id, ScimGroupService s, CancellationToken ct) => { await s.DeactivateAsync(id, ct); return Results.NoContent(); });
    }

    private static bool Excludes(string? excludedAttributes, string attribute) =>
        (excludedAttributes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(attribute, StringComparer.OrdinalIgnoreCase);

    private static async Task<JsonElement> BodyAsync(HttpRequest req, CancellationToken ct)
    {
        try { using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct); return doc.RootElement.Clone(); }
        catch (JsonException) { throw new ScimException(400, "invalidSyntax", "JSON không hợp lệ."); }
    }

    /// <summary>Xác thực token → đặt doanh nghiệp cho request → chạy → đổi mọi lỗi thành lỗi SCIM.</summary>
    private static async ValueTask<object?> ScimFilter(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var header = http.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        var scim = http.RequestServices.GetRequiredService<ScimService>();
        if (await scim.AuthenticateAsync(token, http.RequestAborted) is not { } tenantId)
        {
            http.Response.Headers.WWWAuthenticate = "Bearer";
            return Error(401, "", "Token SCIM không hợp lệ hoặc đã bị thu hồi.");
        }
        http.RequestServices.GetRequiredService<RequestContext>().SetTenant(tenantId);
        try { return await next(ctx); }
        catch (ScimException ex) { return Error(ex.Status, ex.ScimType, ex.Message); }
        catch (Lms.SharedKernel.Errors.NotFoundException ex) { return Error(404, "", ex.Message); }
        catch (Lms.SharedKernel.Errors.AppException ex) { return Error(400, "invalidValue", ex.Message); }
    }

    private static IResult Ok(object body, int status = 200, string? location = null) =>
        new ScimResult(JsonSerializer.Serialize(body, Json), status, location);

    private static IResult Error(int status, string scimType, string detail) =>
        new ScimResult(JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemas"] = new[] { ErrorSchema }, ["status"] = status.ToString(), ["scimType"] = string.IsNullOrEmpty(scimType) ? null : scimType, ["detail"] = detail,
        }, Json), status, null);

    private sealed class ScimResult(string json, int status, string? location) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            http.Response.StatusCode = status;
            http.Response.ContentType = "application/scim+json; charset=utf-8";
            if (location is not null) http.Response.Headers.Location = location;
            await http.Response.WriteAsync(json);
        }
    }
}
