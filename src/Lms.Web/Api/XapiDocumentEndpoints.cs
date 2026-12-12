using System.Text.Json;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;
using Lms.SharedKernel.Abstractions;

namespace Lms.Web.Api;

/// <summary>
/// xAPI 1.0.3 Document APIs: State (/activities/state), Activity Profile (/activities/profile), Agent Profile (/agents/profile),
/// kèm /activities và /agents. Tài liệu State/Agent Profile thuộc về người học đang đăng nhập (tham số agent chỉ được kiểm tra, không dùng để truy cập người khác);
/// Activity Profile dùng chung trong doanh nghiệp.
/// </summary>
public static class XapiDocumentEndpoints
{
    private const string Version = "1.0.3";

    public static void MapDocuments(this RouteGroupBuilder x)
    {
        x.MapMethods("/activities/state", ["GET", "PUT", "POST", "DELETE"], (HttpContext http, ICurrentUser u, XapiDocumentService s, CancellationToken ct) =>
            Handle(http, XapiDocumentKind.State, "stateId", u, s, ct));
        x.MapMethods("/activities/profile", ["GET", "PUT", "POST", "DELETE"], (HttpContext http, ICurrentUser u, XapiDocumentService s, CancellationToken ct) =>
            Handle(http, XapiDocumentKind.ActivityProfile, "profileId", u, s, ct));
        x.MapMethods("/agents/profile", ["GET", "PUT", "POST", "DELETE"], (HttpContext http, ICurrentUser u, XapiDocumentService s, CancellationToken ct) =>
            Handle(http, XapiDocumentKind.AgentProfile, "profileId", u, s, ct));

        x.MapGet("/activities", (HttpContext http, string? activityId) =>
        {
            http.Response.Headers["X-Experience-API-Version"] = Version;
            return string.IsNullOrWhiteSpace(activityId) ? Results.BadRequest("Thiếu activityId.") : Results.Json(new { objectType = "Activity", id = activityId });
        });
        x.MapGet("/agents", (HttpContext http, string? agent, ICurrentUser u) =>
        {
            http.Response.Headers["X-Experience-API-Version"] = Version;
            return CheckAgent(agent, u) is { } err ? err : Results.Json(new { objectType = "Person", name = new[] { u.FullName }, mbox = new[] { "mailto:" + u.Email } });
        });
    }

    private static async Task<IResult> Handle(HttpContext http, XapiDocumentKind kind, string idParam, ICurrentUser user, XapiDocumentService docs, CancellationToken ct)
    {
        http.Response.Headers["X-Experience-API-Version"] = Version;
        var q = http.Request.Query;
        var userId = user.RequireUserId();
        string? activityId = q["activityId"];
        if (kind != XapiDocumentKind.AgentProfile && string.IsNullOrWhiteSpace(activityId)) return Results.BadRequest("Thiếu activityId.");
        if (kind != XapiDocumentKind.ActivityProfile && CheckAgent(q["agent"], user) is { } denied) return denied;
        Guid registration = Guid.Empty;
        if (kind == XapiDocumentKind.State && q.TryGetValue("registration", out var reg) && !string.IsNullOrEmpty(reg) && !Guid.TryParse(reg, out registration)) return Results.BadRequest("registration không hợp lệ.");
        var key = new XapiDocKey(kind, kind == XapiDocumentKind.ActivityProfile ? Guid.Empty : userId, kind == XapiDocumentKind.AgentProfile ? "" : activityId!.Trim(), registration);
        string? docId = q[idParam];
        string? ifMatch = http.Request.Headers.IfMatch.ToString().NullIfEmpty(), ifNoneMatch = http.Request.Headers.IfNoneMatch.ToString().NullIfEmpty();

        try
        {
            switch (http.Request.Method)
            {
                case "GET":
                    if (docId is null)
                    {
                        DateTime? since = q.TryGetValue("since", out var sv) && DateTimeOffset.TryParse(sv, out var d) ? d.UtcDateTime : null;
                        return Results.Json(await docs.ListIdsAsync(key, since, ct));
                    }
                    if (await docs.GetAsync(key, docId, ct) is not { } doc) return Results.NotFound();
                    http.Response.Headers.ETag = $"\"{doc.ETag}\"";
                    http.Response.Headers.LastModified = (doc.UpdatedAt ?? doc.CreatedAt).ToString("R");
                    return Results.Bytes(doc.Content, doc.ContentType);
                case "PUT" or "POST":
                    if (docId is null) return Results.BadRequest($"Thiếu {idParam}.");
                    var content = await ReadBodyAsync(http.Request, ct);
                    var saved = await docs.WriteAsync(key, docId, content, http.Request.ContentType, http.Request.Method == "POST", ifMatch, ifNoneMatch, ct);
                    http.Response.Headers.ETag = $"\"{saved.ETag}\"";
                    return Results.NoContent();
                default: // DELETE
                    if (docId is null && kind != XapiDocumentKind.State) return Results.BadRequest($"Thiếu {idParam}.");
                    await docs.DeleteAsync(key, docId, ifMatch, ct);
                    return Results.NoContent();
            }
        }
        catch (XapiException ex) { return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: ex.Status); }
    }

    private static async Task<byte[]> ReadBodyAsync(HttpRequest req, CancellationToken ct)
    {
        if (req.ContentLength > XapiDocumentRules.MaxBytes) throw new XapiException(413, "Tài liệu vượt quá 5 MB.");
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await req.Body.ReadAsync(buffer, ct)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > XapiDocumentRules.MaxBytes) throw new XapiException(413, "Tài liệu vượt quá 5 MB.");
        }
        return ms.ToArray();
    }

    /// <summary>Tham số agent (JSON): nếu có mbox thì phải là email của chính người đang đăng nhập (không đọc/ghi dữ liệu của người khác).</summary>
    private static IResult? CheckAgent(string? agentJson, ICurrentUser user)
    {
        if (string.IsNullOrWhiteSpace(agentJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(agentJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("mbox", out var m) && m.GetString() is { } mbox
                && !string.Equals(mbox, "mailto:" + user.Email, StringComparison.OrdinalIgnoreCase))
                return Results.Text("agent không phải người đang học.", "text/plain; charset=utf-8", statusCode: 403);
            return null;
        }
        catch (JsonException) { return Results.BadRequest("agent không phải JSON hợp lệ."); }
    }

    private static string? NullIfEmpty(this string s) => string.IsNullOrEmpty(s) ? null : s;
}
