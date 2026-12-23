using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Packages;

/// <summary>Định danh agent và các activity/agent liên quan của statement (xAPI §2.1.3, §7.2.3) — dùng cho lọc agent / related_*. Thuần C# — xem tests.</summary>
public static class XapiIndex
{
    /// <summary>Định danh duy nhất (IFI) của Agent: mbox, mbox_sha1sum, openid hoặc account (homePage + name). Không có → null.</summary>
    public static string? AgentKey(JsonElement agent)
    {
        if (agent.ValueKind != JsonValueKind.Object) return null;
        if (Str(agent, "mbox") is { Length: > 0 } mbox) return "mbox:" + mbox.Trim().ToLowerInvariant();
        if (Str(agent, "mbox_sha1sum") is { Length: > 0 } sha) return "sha1:" + sha.Trim().ToLowerInvariant();
        if (Str(agent, "openid") is { Length: > 0 } openid) return "openid:" + openid.Trim();
        if (agent.TryGetProperty("account", out var acc) && acc.ValueKind == JsonValueKind.Object && Str(acc, "homePage") is { } home && Str(acc, "name") is { } name)
            return "account:" + home.Trim().TrimEnd('/') + "|" + name.Trim();
        return null;
    }

    /// <summary>Tham số agent của truy vấn (JSON) → định danh; JSON sai hoặc không có IFI → null.</summary>
    public static string? AgentKeyFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { using var d = JsonDocument.Parse(json); return AgentKey(d.RootElement); }
        catch (JsonException) { return null; }
    }

    public static (string? Actor, List<string> Activities, List<string> Agents) Related(JsonElement statement)
    {
        var activities = new List<string>();
        var agents = new List<string>();
        string? actor = statement.TryGetProperty("actor", out var a) ? AgentKey(a) : null;
        Collect(statement, activities, agents, top: true);
        return (actor, activities.Distinct().ToList(), agents.Distinct().ToList());
    }

    /// <summary>Danh sách → chuỗi lưu trữ "\nA\nB\n" (tìm bằng Contains("\n" + id + "\n")).</summary>
    public static string Pack(IEnumerable<string> items) => items.Any() ? "\n" + string.Join("\n", items) + "\n" : "";

    public static string Needle(string item) => "\n" + item + "\n";

    private static void Collect(JsonElement s, List<string> activities, List<string> agents, bool top)
    {
        if (s.TryGetProperty("actor", out var actor)) AddAgent(actor, agents);
        if (top && s.TryGetProperty("authority", out var auth)) AddAgent(auth, agents);
        if (s.TryGetProperty("object", out var obj) && obj.ValueKind == JsonValueKind.Object)
        {
            var type = Str(obj, "objectType") ?? "Activity";
            if (type == "Activity" && Str(obj, "id") is { Length: > 0 } id) activities.Add(id);
            else if (type is "Agent" or "Group") AddAgent(obj, agents);
            else if (type == "SubStatement") Collect(obj, activities, agents, top: false);
        }
        if (s.TryGetProperty("context", out var ctx) && ctx.ValueKind == JsonValueKind.Object)
        {
            if (ctx.TryGetProperty("instructor", out var ins)) AddAgent(ins, agents);
            if (ctx.TryGetProperty("team", out var team)) AddAgent(team, agents);
            if (ctx.TryGetProperty("contextActivities", out var ca) && ca.ValueKind == JsonValueKind.Object)
                foreach (var kind in ca.EnumerateObject())
                {
                    var list = kind.Value.ValueKind == JsonValueKind.Array ? kind.Value.EnumerateArray().ToList() : [kind.Value];
                    foreach (var act in list) if (act.ValueKind == JsonValueKind.Object && Str(act, "id") is { Length: > 0 } cid) activities.Add(cid);
                }
        }
    }

    private static void AddAgent(JsonElement agent, List<string> agents)
    {
        if (AgentKey(agent) is { } k) agents.Add(k);
        if (agent.ValueKind == JsonValueKind.Object && agent.TryGetProperty("member", out var members) && members.ValueKind == JsonValueKind.Array)
            foreach (var m in members.EnumerateArray()) if (AgentKey(m) is { } mk) agents.Add(mk);
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Định dạng trả về của GET statements (xAPI §7.2.3 format): exact (như đã lưu), ids (chỉ định danh), canonical (chỉ một ngôn ngữ). Thuần C# — xem tests.</summary>
public static class XapiFormat
{
    public static readonly string[] All = ["exact", "ids", "canonical"];

    public static string Apply(string json, string format, IReadOnlyList<string> languages)
    {
        if (format == "exact" || JsonNode.Parse(json) is not JsonObject o) return json;
        if (format == "ids") IdsOnly(o); else Canonical(o, languages);
        return o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static readonly string[] AgentIfi = ["objectType", "mbox", "mbox_sha1sum", "openid", "account"];

    private static void IdsOnly(JsonObject s)
    {
        if (s["actor"] is JsonObject actor) s["actor"] = AgentIds(actor);
        if (s["authority"] is JsonObject auth) s["authority"] = AgentIds(auth);
        if (s["verb"] is JsonObject verb && verb["id"] is { } vid) s["verb"] = new JsonObject { ["id"] = vid.DeepClone() };
        if (s["object"] is JsonObject obj)
        {
            var type = obj["objectType"]?.GetValue<string>() ?? "Activity";
            if (type == "Activity") s["object"] = new JsonObject { ["objectType"] = "Activity", ["id"] = obj["id"]?.DeepClone() };
            else if (type is "Agent" or "Group") s["object"] = AgentIds(obj);
            else if (type == "SubStatement") IdsOnly(obj);
        }
        if (s["context"] is JsonObject ctx)
        {
            if (ctx["instructor"] is JsonObject ins) ctx["instructor"] = AgentIds(ins);
            if (ctx["team"] is JsonObject team) ctx["team"] = AgentIds(team);
            if (ctx["contextActivities"] is JsonObject ca)
                foreach (var key in ca.Select(p => p.Key).ToList())
                    ca[key] = new JsonArray((ca[key] is JsonArray arr ? arr : new JsonArray(ca[key]!.DeepClone()))
                        .OfType<JsonObject>().Select(x => (JsonNode)new JsonObject { ["id"] = x["id"]?.DeepClone() }).ToArray());
        }
    }

    /// <summary>Agent/Group: chỉ giữ định danh; Group không định danh (anonymous) giữ member đã rút gọn.</summary>
    private static JsonObject AgentIds(JsonObject a)
    {
        var r = new JsonObject();
        foreach (var k in AgentIfi) if (a[k] is { } v) r[k] = v.DeepClone();
        if (r.Count <= 1 && a["member"] is JsonArray members) r["member"] = new JsonArray(members.OfType<JsonObject>().Select(m => (JsonNode)AgentIds(m)).ToArray());
        return r;
    }

    /// <summary>Bản đồ ngôn ngữ (display, name, description...) chỉ giữ một ngôn ngữ: theo Accept-Language, không có thì "en-US"/"en", rồi tới mục đầu tiên.</summary>
    private static void Canonical(JsonNode node, IReadOnlyList<string> languages)
    {
        if (node is JsonObject o)
        {
            foreach (var key in o.Select(p => p.Key).ToList())
            {
                if (key is "display" or "name" or "description" && o[key] is JsonObject map && IsLanguageMap(map))
                {
                    var pick = Pick(map, languages);
                    o[key] = pick is null ? new JsonObject() : new JsonObject { [pick] = map[pick]!.DeepClone() };
                }
                else if (o[key] is { } child) Canonical(child, languages);
            }
        }
        else if (node is JsonArray arr) foreach (var c in arr) if (c is not null) Canonical(c, languages);
    }

    private static bool IsLanguageMap(JsonObject map) => map.Count > 0 && map.All(p => p.Value is JsonValue v && v.TryGetValue<string>(out _));

    private static string? Pick(JsonObject map, IReadOnlyList<string> languages)
    {
        foreach (var l in languages.Concat(["en-US", "en"]))
        {
            var exact = map.FirstOrDefault(p => string.Equals(p.Key, l, StringComparison.OrdinalIgnoreCase)).Key;
            if (exact is not null) return exact;
            var prefix = map.FirstOrDefault(p => p.Key.Split('-')[0].Equals(l.Split('-')[0], StringComparison.OrdinalIgnoreCase)).Key;
            if (prefix is not null) return prefix;
        }
        return map.FirstOrDefault().Key;
    }
}

/// <summary>Một AU (assignable unit) của gói cmi5 đọc từ cmi5.xml.</summary>
public sealed record Cmi5Au(string Id, string Url, string? Title, string MoveOn, decimal? MasteryScore, string LaunchMethod, string? LaunchParameters, string? Block = null);

/// <summary>cmi5 (xAPI profile cho LMS): đọc cmi5.xml, quy tắc moveOn, động từ chuẩn. Thuần C# — xem tests.</summary>
public static class Cmi5Rules
{
    public const string Launched = "http://adlnet.gov/expapi/verbs/launched";
    public const string Initialized = "http://adlnet.gov/expapi/verbs/initialized";
    public const string Completed = "http://adlnet.gov/expapi/verbs/completed";
    public const string Passed = "http://adlnet.gov/expapi/verbs/passed";
    public const string Satisfied = "https://w3id.org/xapi/adl/verbs/satisfied";
    public const string CategoryActivity = "https://w3id.org/xapi/cmi5/context/categories/cmi5";
    public const string MoveOnCategory = "https://w3id.org/xapi/cmi5/context/categories/moveon";
    public const string SessionIdExtension = "https://w3id.org/xapi/cmi5/context/extensions/sessionid";
    public const string MasteryScoreExtension = "https://w3id.org/xapi/cmi5/context/extensions/masteryscore";
    public const string LaunchModeExtension = "https://w3id.org/xapi/cmi5/context/extensions/launchmode";
    public const string MoveOnExtension = "https://w3id.org/xapi/cmi5/context/extensions/moveon";
    public const string LaunchDataStateId = "LMS.LaunchData";

    public static readonly string[] MoveOnValues = ["Passed", "Completed", "CompletedAndPassed", "CompletedOrPassed", "NotApplicable"];

    /// <summary>Đọc cmi5.xml, lấy AU đầu tiên. Gói nhiều AU dùng <see cref="ParseAll"/>.</summary>
    public static Cmi5Au Parse(string xml) => ParseAll(xml)[0];

    private static string? LangTitle(XElement? parent) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "langstring")?.Value.Trim();

    /// <summary>Tên khoá học trong cmi5.xml (course/title).</summary>
    public static string? CourseTitle(string xml) => LangTitle(XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "course"));

    /// <summary>
    /// Đọc mọi AU trong cmi5.xml theo thứ tự xuất hiện (kể cả AU trong block, block lồng nhau); Block = tên block chứa AU gần nhất.
    /// url tương đối với vị trí cmi5.xml; url tuyệt đối (AU chạy ở máy chủ khác) chưa hỗ trợ. moveOn mặc định NotApplicable theo chuẩn.
    /// </summary>
    public static List<Cmi5Au> ParseAll(string xml)
    {
        var doc = XDocument.Parse(xml);
        var list = doc.Descendants().Where(e => e.Name.LocalName == "au").Select(ParseAu).ToList();
        if (list.Count == 0) throw new ValidationException("cmi5.xml không có AU nào.");
        if (list.GroupBy(a => a.Id).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new ValidationException($"cmi5.xml có hai AU trùng id: {dup.Key}.");
        return list;
    }

    private static Cmi5Au ParseAu(XElement au)
    {
        var id = au.Attribute("id")?.Value.Trim();
        if (string.IsNullOrEmpty(id)) throw new ValidationException("AU trong cmi5.xml thiếu id.");
        var url = au.Elements().FirstOrDefault(e => e.Name.LocalName == "url")?.Value.Trim();
        if (string.IsNullOrEmpty(url)) throw new ValidationException("AU trong cmi5.xml thiếu url.");
        if (Uri.TryCreate(url, UriKind.Absolute, out var abs) && abs.Scheme is "http" or "https")
            throw new ValidationException("AU chạy ở máy chủ ngoài (url tuyệt đối) chưa được hỗ trợ — cần gói có nội dung bên trong file zip.");
        var title = LangTitle(au);
        var moveOn = au.Attribute("moveOn")?.Value.Trim() is { Length: > 0 } m ? m : "NotApplicable";
        if (!MoveOnValues.Contains(moveOn)) throw new ValidationException($"moveOn không hợp lệ: {moveOn}.");
        decimal? mastery = decimal.TryParse(au.Attribute("masteryScore")?.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms) && ms is >= 0 and <= 1 ? ms : null;
        var launchParams = au.Elements().FirstOrDefault(e => e.Name.LocalName == "launchParameters")?.Value.Trim();
        var block = LangTitle(au.Ancestors().FirstOrDefault(e => e.Name.LocalName == "block"));
        return new Cmi5Au(id, url, title, moveOn, mastery, au.Attribute("launchMethod")?.Value ?? "AnyWindow", string.IsNullOrEmpty(launchParams) ? null : launchParams, block);
    }

    /// <summary>AU coi là đã thoả điều kiện (học viên hoàn thành bài) khi đáp ứng moveOn.</summary>
    public static bool IsSatisfied(string? moveOn, bool completed, bool passed) => moveOn switch
    {
        "Passed" => passed,
        "Completed" => completed,
        "CompletedAndPassed" => completed && passed,
        "CompletedOrPassed" => completed || passed,
        "NotApplicable" => true,
        _ => completed || passed,
    };
}

/// <summary>
/// Khởi chạy AU cmi5 (chuẩn cmi5 §8, §10): ghi tài liệu State "LMS.LaunchData" (contextTemplate, launchMode, moveOn, masteryScore, returnURL)
/// và statement "launched" do LMS ghi. registration = Id bài học (như gói xAPI). AU moveOn = NotApplicable → hoàn thành ngay khi khởi chạy.
/// </summary>
public sealed class Cmi5LaunchService(XapiDocumentService documents, XapiService statements, Lms.SharedKernel.Abstractions.IClock clock)
{
    public async Task<Guid> PrepareAsync(Guid userId, Guid lessonId, ContentPackage pkg, string actorJson, string returnUrl, CancellationToken ct = default)
    {
        if (pkg.Standard != PackageStandard.Cmi5 || pkg.ActivityId is not { Length: > 0 } auId) throw new ValidationException("Gói không phải cmi5.");
        var sessionId = Guid.NewGuid();
        var ser = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var contextTemplate = new JsonObject
        {
            ["contextActivities"] = new JsonObject { ["grouping"] = new JsonArray(new JsonObject { ["id"] = auId }) },
            ["extensions"] = new JsonObject { [Cmi5Rules.SessionIdExtension] = sessionId.ToString() },
        };
        var launchData = new JsonObject
        {
            ["contextTemplate"] = contextTemplate.DeepClone(), ["launchMode"] = "Normal", ["moveOn"] = pkg.MoveOn ?? "NotApplicable", ["returnURL"] = returnUrl,
        };
        if (pkg.MasteryScore is { } ms) launchData["masteryScore"] = ms;
        await documents.WriteAsync(new XapiDocKey(XapiDocumentKind.State, userId, auId, lessonId), Cmi5Rules.LaunchDataStateId,
            System.Text.Encoding.UTF8.GetBytes(launchData.ToJsonString(ser)), "application/json", merge: false, null, null, ct);

        var ext = new JsonObject
        {
            [Cmi5Rules.SessionIdExtension] = sessionId.ToString(), [Cmi5Rules.LaunchModeExtension] = "Normal", [Cmi5Rules.MoveOnExtension] = pkg.MoveOn ?? "NotApplicable",
        };
        if (pkg.MasteryScore is { } m) ext[Cmi5Rules.MasteryScoreExtension] = m;
        var launched = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(), ["actor"] = JsonNode.Parse(actorJson),
            ["verb"] = new JsonObject { ["id"] = Cmi5Rules.Launched, ["display"] = new JsonObject { ["en-US"] = "launched" } },
            ["object"] = new JsonObject { ["objectType"] = "Activity", ["id"] = auId },
            ["context"] = new JsonObject
            {
                ["registration"] = lessonId.ToString(),
                ["contextActivities"] = new JsonObject { ["category"] = new JsonArray(new JsonObject { ["id"] = Cmi5Rules.CategoryActivity }), ["grouping"] = new JsonArray(new JsonObject { ["id"] = auId }) },
                ["extensions"] = ext,
            },
            ["timestamp"] = clock.UtcNow.ToString("O"),
        };
        using (var d = JsonDocument.Parse(launched.ToJsonString(ser))) await statements.StoreAsync(userId, d.RootElement, null, ct);
        if (pkg.MoveOn == "NotApplicable") await statements.MarkSatisfiedAsync(userId, lessonId, pkg, ct);
        return sessionId;
    }
}

/// <summary>Mã fetch cmi5 lưu database (băm SHA-256, dùng một lần, hết hạn sau 2 giờ) — chạy được khi có nhiều máy chủ.</summary>
public sealed class Cmi5TokenService(DbContext db, Lms.SharedKernel.Abstractions.IClock clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    public static string Hash(string token) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public async Task<string> IssueAsync(Guid userId, CancellationToken ct = default)
    {
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var now = clock.UtcNow;
        await db.Set<Cmi5FetchToken>().Where(t => t.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);   // dọn mã cũ của doanh nghiệp
        db.Add(new Cmi5FetchToken { TokenHash = Hash(token), UserId = userId, ExpiresAt = now + Lifetime });
        await db.SaveChangesAsync(ct);
        return token;
    }

    /// <summary>Đúng người, chưa dùng, còn hạn → auth-token (Base64); ngược lại null. Đánh dấu đã dùng một cách nguyên tử (hai yêu cầu cùng lúc chỉ một thắng).</summary>
    public async Task<string?> RedeemAsync(string? token, Guid userId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var hash = Hash(token);
        var now = clock.UtcNow;
        var updated = await db.Set<Cmi5FetchToken>().Where(t => t.TokenHash == hash && t.UserId == userId && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        return updated == 1 ? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)) : null;
    }
}
