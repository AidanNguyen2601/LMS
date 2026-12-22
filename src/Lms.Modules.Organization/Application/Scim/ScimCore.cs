using System.Text.Json;
using System.Text.RegularExpressions;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;

namespace Lms.Modules.Organization.Application.Scim;

/// <summary>Lỗi theo chuẩn SCIM (RFC 7644 §3.12): status HTTP + scimType + mô tả.</summary>
public sealed class ScimException(int status, string scimType, string detail) : Exception(detail)
{
    public int Status { get; } = status;
    public string ScimType { get; } = scimType;
}

/// <summary>Dữ liệu người dùng theo SCIM (đã phẳng hoá). Thuộc tính null = không có/không đổi.</summary>
public sealed class ScimUserData
{
    public string? UserName { get; set; }
    /// <summary>null = không gửi/không đổi; chuỗi rỗng = xoá.</summary>
    public string? ExternalId { get; set; }
    public string? GivenName { get; set; }
    public string? FamilyName { get; set; }
    public string? DisplayName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Title { get; set; }
    public string? Department { get; set; }
    public string? EmployeeNumber { get; set; }
    public string? ManagerId { get; set; }
    public bool? Active { get; set; }
    /// <summary>preferredLanguage của SCIM (VD "en-US", "vi") — chỉ nhận ngôn ngữ hệ thống hỗ trợ.</summary>
    public string? PreferredLanguage { get; set; }

    public string? Language => PreferredLanguage is { Length: >= 2 } p ? UiLanguages.Normalize(p[..2]) : null;

    public string? LoginEmail => TextUtil.IsValidEmail(Email ?? "") ? Email!.Trim() : TextUtil.IsValidEmail(UserName ?? "") ? UserName!.Trim() : null;

    public string? FullName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DisplayName)) return DisplayName.Trim();
            var n = $"{GivenName} {FamilyName}".Trim();
            return n.Length > 0 ? n : null;
        }
    }
}

/// <summary>Đọc payload SCIM và áp dụng PATCH (thuần C# — xem tests). Lenient: thuộc tính lạ bị bỏ qua để IdP (Entra, Okta) không bị lỗi.</summary>
public static partial class ScimParser
{
    public const string EnterpriseSchema = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    public static ScimUserData ParseUser(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new ScimException(400, "invalidSyntax", "Nội dung phải là một đối tượng JSON.");
        var d = new ScimUserData();
        foreach (var p in root.EnumerateObject()) Apply(d, p.Name, p.Value);
        return d;
    }

    /// <summary>Áp một thuộc tính (có thể là đối tượng lồng) vào dữ liệu — dùng chung cho tạo/PUT và PATCH không có path.</summary>
    private static void Apply(ScimUserData d, string name, JsonElement v)
    {
        switch (name.ToLowerInvariant())
        {
            case "username": d.UserName = Str(v); break;
            case "externalid": d.ExternalId = Str(v) ?? ""; break;
            case "displayname": d.DisplayName = Str(v); break;
            case "title": d.Title = Str(v); break;
            case "preferredlanguage": d.PreferredLanguage = Str(v); break;
            case "active": d.Active = Bool(v); break;
            case "name":
                if (v.ValueKind == JsonValueKind.Object)
                    foreach (var n in v.EnumerateObject())
                        switch (n.Name.ToLowerInvariant())
                        {
                            case "givenname": d.GivenName = Str(n.Value); break;
                            case "familyname": d.FamilyName = Str(n.Value); break;
                            case "formatted": d.DisplayName ??= Str(n.Value); break;
                        }
                break;
            case "emails": d.Email = Primary(v) ?? d.Email; break;
            case "phonenumbers": d.Phone = Primary(v) ?? d.Phone; break;
            case "employeenumber": d.EmployeeNumber = Str(v); break;
            case "department": d.Department = Str(v); break;
            case "manager": d.ManagerId = v.ValueKind == JsonValueKind.Object && v.TryGetProperty("value", out var m) ? Str(m) : Str(v); break;
            default:
                if (name.Equals(EnterpriseSchema, StringComparison.OrdinalIgnoreCase) && v.ValueKind == JsonValueKind.Object)
                    foreach (var e in v.EnumerateObject()) Apply(d, e.Name, e.Value);
                break;
        }
    }

    /// <summary>PATCH: Operations[] với op Add/Replace/Remove, path tuỳ chọn (không path → value là đối tượng nhiều thuộc tính).</summary>
    public static void ApplyPatch(JsonElement patch, ScimUserData d)
    {
        if (!patch.TryGetProperty("Operations", out var ops) && !patch.TryGetProperty("operations", out ops) || ops.ValueKind != JsonValueKind.Array)
            throw new ScimException(400, "invalidSyntax", "Thiếu danh sách Operations.");
        foreach (var op in ops.EnumerateArray())
        {
            var kind = (op.TryGetProperty("op", out var o) ? Str(o) : null)?.ToLowerInvariant();
            if (kind is not ("add" or "replace" or "remove")) throw new ScimException(400, "invalidValue", $"Thao tác '{kind}' không hợp lệ.");
            var path = op.TryGetProperty("path", out var pe) ? Str(pe) : null;
            var hasValue = op.TryGetProperty("value", out var value);
            if (string.IsNullOrWhiteSpace(path))
            {
                if (!hasValue || value.ValueKind != JsonValueKind.Object) throw new ScimException(400, "invalidSyntax", "Thao tác không path cần value là đối tượng.");
                foreach (var p in value.EnumerateObject()) Apply(d, p.Name, p.Value);
                continue;
            }
            var attr = NormalizePath(path);
            if (kind == "remove") { Clear(d, attr); continue; }
            if (!hasValue) throw new ScimException(400, "invalidSyntax", $"Thao tác {kind} thiếu value.");
            Set(d, attr, value);
        }
    }

    /// <summary>Chuẩn hoá path: bỏ tiền tố schema, bộ lọc [type eq "work"], về chữ thường. VD emails[type eq "work"].value → emails.</summary>
    public static string NormalizePath(string path)
    {
        var p = path.Trim();
        if (p.StartsWith(EnterpriseSchema + ":", StringComparison.OrdinalIgnoreCase)) p = p[(EnterpriseSchema.Length + 1)..];
        p = Filter().Replace(p, "");
        p = p.ToLowerInvariant();
        return p switch { "emails.value" => "emails", "phonenumbers.value" => "phonenumbers", "manager.value" => "manager", _ => p };
    }

    private static void Set(ScimUserData d, string attr, JsonElement v)
    {
        switch (attr)
        {
            case "username": d.UserName = Str(v); break;
            case "externalid": d.ExternalId = Str(v) ?? ""; break;
            case "displayname": d.DisplayName = Str(v); break;
            case "title": d.Title = Str(v); break;
            case "preferredlanguage": d.PreferredLanguage = Str(v); break;
            case "active": d.Active = Bool(v); break;
            case "name.givenname": d.GivenName = Str(v); break;
            case "name.familyname": d.FamilyName = Str(v); break;
            case "name.formatted": d.DisplayName ??= Str(v); break;
            case "name": Apply(d, "name", v); break;
            case "emails": d.Email = v.ValueKind == JsonValueKind.Array ? Primary(v) ?? d.Email : Str(v) ?? d.Email; break;
            case "phonenumbers": d.Phone = v.ValueKind == JsonValueKind.Array ? Primary(v) ?? d.Phone : Str(v) ?? d.Phone; break;
            case "employeenumber": d.EmployeeNumber = Str(v); break;
            case "department": d.Department = Str(v); break;
            case "manager": d.ManagerId = v.ValueKind == JsonValueKind.Object && v.TryGetProperty("value", out var m) ? Str(m) : Str(v); break;
            // thuộc tính khác (groups, roles...): bỏ qua
        }
    }

    private static void Clear(ScimUserData d, string attr)
    {
        switch (attr)
        {
            case "title": d.Title = null; break;
            case "externalid": d.ExternalId = ""; break;
            case "department": d.Department = null; break;
            case "employeenumber": d.EmployeeNumber = null; break;
            case "manager": d.ManagerId = ""; break;           // rỗng = bỏ quản lý
            case "phonenumbers": d.Phone = ""; break;
            case "displayname": d.DisplayName = null; break;
        }
    }

    /// <summary>Entra gửi "True"/"False" dạng chuỗi nên chấp nhận cả bool lẫn chuỗi.</summary>
    private static bool? Bool(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => bool.TryParse(v.GetString(), out var b) ? b : null,
        _ => null,
    };

    private static string? Str(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null,
    };

    /// <summary>Giá trị của phần tử primary (hoặc phần tử đầu) trong mảng emails/phoneNumbers.</summary>
    private static string? Primary(JsonElement arr)
    {
        if (arr.ValueKind == JsonValueKind.String) return arr.GetString();
        if (arr.ValueKind != JsonValueKind.Array) return null;
        string? first = null;
        foreach (var e in arr.EnumerateArray())
        {
            var val = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("value", out var x) ? Str(x) : null;
            first ??= val;
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("primary", out var pr) && Bool(pr) == true && val is not null) return val;
        }
        return first;
    }

    [GeneratedRegex(@"\[[^\]]*\]")]
    private static partial Regex Filter();

    /// <summary>Bộ lọc danh sách: chỉ hỗ trợ "thuộc_tính eq "giá_trị"" (đủ cho Entra/Okta tìm theo userName/emails.value). Trả (attr, value) hoặc null nếu rỗng.</summary>
    public static (string Attr, string Value)? ParseFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return null;
        var m = Eq().Match(filter);
        if (!m.Success) throw new ScimException(400, "invalidFilter", "Chỉ hỗ trợ bộ lọc dạng: userName eq \"giá trị\" (hoặc emails.value, externalId).");
        return (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Replace("\\\"", "\""));
    }

    [GeneratedRegex(@"^\s*([A-Za-z][\w.]*)\s+eq\s+""((?:[^""\\]|\\.)*)""\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Eq();
}
