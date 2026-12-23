using System.Text.Json;
using System.Text.Json.Nodes;
using Lms.Modules.Learning.Domain;

namespace Lms.Modules.Learning.Packages;

/// <summary>Bộ lọc truy vấn statement (GET /xapi/statements).</summary>
/// <summary>AgentKey: định danh agent (XapiIndex.AgentKey). RelatedActivities/RelatedAgents: mở rộng lọc activity/agent sang mọi vị trí liên quan (xAPI §7.2.3).</summary>
public sealed record StatementFilter(string? Activity = null, string? Verb = null, Guid? Registration = null, DateTime? Since = null, DateTime? Until = null,
    bool Ascending = false, int Limit = 50, string? Cursor = null, string? AgentKey = null, bool RelatedActivities = false, bool RelatedAgents = false);

/// <summary>Quy tắc xAPI thuần (kiểm thử được): vô hiệu hoá, so sánh statement trùng id, con trỏ phân trang.</summary>
public static class XapiRules
{
    public const string VoidedVerb = "http://adlnet.gov/expapi/verbs/voided";
    public const int MaxLimit = 200;

    /// <summary>Statement có phải là statement vô hiệu (verb voided)? Trả id statement bị vô hiệu nếu hợp lệ (object là StatementRef có id).</summary>
    public static bool TryGetVoidTarget(JsonElement statement, out Guid target)
    {
        target = Guid.Empty;
        if (!statement.TryGetProperty("verb", out var v) || !v.TryGetProperty("id", out var vid) || vid.GetString() != VoidedVerb) return false;
        return statement.TryGetProperty("object", out var o) && o.ValueKind == JsonValueKind.Object
               && o.TryGetProperty("objectType", out var ot) && ot.GetString() == "StatementRef"
               && o.TryGetProperty("id", out var oid) && Guid.TryParse(oid.GetString(), out target);
    }

    private static readonly string[] IgnoredForEquality = ["id", "timestamp", "stored", "authority", "version", "attachments"];

    /// <summary>Hai statement coi là giống nhau nếu khác nhau chỉ ở các trường do LRS tự đặt (xAPI §2.1.2: gửi lại cùng id khác nội dung → 409).</summary>
    public static bool SameContent(string storedRaw, JsonElement incoming)
    {
        try
        {
            var a = JsonNode.Parse(storedRaw) as JsonObject; var b = JsonNode.Parse(incoming.GetRawText()) as JsonObject;
            if (a is null || b is null) return false;
            foreach (var k in IgnoredForEquality) { a.Remove(k); b.Remove(k); }
            return JsonNode.DeepEquals(a, b);
        }
        catch (JsonException) { return false; }
    }

    public static string MakeCursor(DateTime timestampUtc, Guid id) => $"{timestampUtc.Ticks}.{id:N}";

    public static bool TryParseCursor(string? cursor, out DateTime timestampUtc, out Guid id)
    {
        timestampUtc = default; id = default;
        var parts = (cursor ?? "").Split('.');
        if (parts.Length != 2 || !long.TryParse(parts[0], out var ticks) || ticks is < 0 or > 3155378975999999999 || !Guid.TryParseExact(parts[1], "N", out id)) return false;
        timestampUtc = new DateTime(ticks, DateTimeKind.Utc);
        return true;
    }
}

public static class XapiOutput
{
    /// <summary>JSON statement trả về khách: bổ sung các trường do LRS đặt (id, stored, version) mà bản gốc có thể thiếu — chuẩn xAPI yêu cầu LRS trả đủ.</summary>
    public static string Render(XapiStatement s)
    {
        try
        {
            if (JsonNode.Parse(s.Raw) is not JsonObject o) return s.Raw;
            o["id"] = s.StatementId.ToString();
            o["stored"] = DateTime.SpecifyKind(s.CreatedAt, DateTimeKind.Utc).ToString("O");
            o["version"] = "1.0.3";
            o["timestamp"] ??= s.Timestamp.ToString("O");
            return o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        catch (JsonException) { return s.Raw; }
    }
}
