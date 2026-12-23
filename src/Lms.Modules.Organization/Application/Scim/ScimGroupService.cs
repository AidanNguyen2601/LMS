using System.Text.Json;
using System.Text.RegularExpressions;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application.Scim;

/// <summary>Một thay đổi nhóm đọc từ PATCH SCIM. DisplayName != null: đổi tên; Members: thêm / bỏ / thay toàn bộ danh sách thành viên.</summary>
public sealed record ScimGroupChange(string? DisplayName, IReadOnlyList<Guid> Add, IReadOnlyList<Guid> Remove, IReadOnlyList<Guid>? ReplaceMembers);

/// <summary>Đọc thân yêu cầu nhóm SCIM (Entra ID, Okta). Thuần C# — xem tests.</summary>
public static partial class ScimGroupParser
{
    [GeneratedRegex("""^\s*members\s*\[\s*value\s+eq\s+"([^"]+)"\s*\]\s*$""", RegexOptions.IgnoreCase)]
    private static partial Regex MemberFilter();

    [GeneratedRegex("""^\s*displayName\s+eq\s+"((?:[^"\\]|\\.)*)"\s*$""", RegexOptions.IgnoreCase)]
    private static partial Regex DisplayNameFilter();

    /// <summary>filter=displayName eq "X" → "X"; không có filter → null; filter khác → ScimException 400.</summary>
    public static string? DisplayNameFrom(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return null;
        var m = DisplayNameFilter().Match(filter);
        if (!m.Success) throw new ScimException(400, "invalidFilter", "Chỉ hỗ trợ lọc nhóm theo displayName eq \"...\".");
        return m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    public static string? DisplayName(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("displayName", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;

    /// <summary>Danh sách thành viên [{ "value": "&lt;id người dùng&gt;" }] (null nếu không gửi).</summary>
    public static List<Guid>? Members(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("members", out var v) ? MemberIds(v) : null;

    private static List<Guid> MemberIds(JsonElement v)
    {
        var list = new List<Guid>();
        if (v.ValueKind == JsonValueKind.Object) v = JsonDocument.Parse($"[{v.GetRawText()}]").RootElement;
        if (v.ValueKind != JsonValueKind.Array) throw new ScimException(400, "invalidValue", "members phải là danh sách.");
        foreach (var m in v.EnumerateArray())
        {
            var raw = m.ValueKind == JsonValueKind.Object && m.TryGetProperty("value", out var id) ? id.GetString() : m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            if (!Guid.TryParse(raw, out var g)) throw new ScimException(400, "invalidValue", $"Thành viên không hợp lệ: {raw}.");
            list.Add(g);
        }
        return list;
    }

    /// <summary>PATCH (RFC 7644 §3.5.2): add/remove/replace thành viên hoặc displayName; op không phân biệt hoa thường (Entra gửi "Add").</summary>
    public static ScimGroupChange Patch(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("Operations", out var ops) || ops.ValueKind != JsonValueKind.Array)
            throw new ScimException(400, "invalidSyntax", "Thiếu Operations.");
        string? name = null; var add = new List<Guid>(); var remove = new List<Guid>(); List<Guid>? replace = null;
        foreach (var op in ops.EnumerateArray())
        {
            var kind = (op.TryGetProperty("op", out var o) ? o.GetString() : null)?.Trim().ToLowerInvariant();
            var path = op.TryGetProperty("path", out var p) ? p.GetString()?.Trim() : null;
            var hasValue = op.TryGetProperty("value", out var value);
            if (path is not null && MemberFilter().Match(path) is { Success: true } mf)
            {
                if (kind != "remove") throw new ScimException(400, "invalidPath", "Chỉ hỗ trợ remove với members[value eq \"...\"].");
                if (!Guid.TryParse(mf.Groups[1].Value, out var id)) throw new ScimException(400, "invalidValue", "Thành viên không hợp lệ.");
                remove.Add(id);
                continue;
            }
            switch (kind, path?.ToLowerInvariant())
            {
                case ("add" or "replace", "displayname"):
                    name = hasValue && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : throw new ScimException(400, "invalidValue", "displayName không hợp lệ.");
                    break;
                case ("add", "members"):
                    add.AddRange(hasValue ? MemberIds(value) : []);
                    break;
                case ("remove", "members"):
                    if (hasValue) remove.AddRange(MemberIds(value)); else replace = [];   // bỏ hết thành viên
                    break;
                case ("replace", "members"):
                    replace = hasValue ? MemberIds(value) : [];
                    break;
                case ("add" or "replace", null) when hasValue && value.ValueKind == JsonValueKind.Object:
                    if (DisplayName(value) is { } n) name = n;
                    if (Members(value) is { } ms) { if (kind == "add") add.AddRange(ms); else replace = ms; }
                    break;
                default:
                    throw new ScimException(400, "invalidPath", $"Thao tác PATCH nhóm không được hỗ trợ: {kind} {path}.");
            }
        }
        return new ScimGroupChange(name, add, remove, replace);
    }
}

/// <summary>
/// SCIM Groups ↔ nhóm người dùng (UserGroup, nguồn SCIM): một người thuộc được nhiều nhóm; nhóm dùng làm đối tượng giao đào tạo.
/// Phòng ban vẫn đồng bộ qua thuộc tính department của từng người dùng. Nhóm trùng tên với nhóm đã có (kể cả nhóm tạo tay) được dùng lại.
/// Xoá nhóm = ngưng dùng (giữ dữ liệu); IdP tạo lại cùng tên thì nhóm được bật lại.
/// </summary>
public sealed class ScimGroupService(DbContext db, UserGroupService groups, IAppUrls urls)
{
    public const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    public async Task<ScimListResult> ListAsync(string? filter, int startIndex, int count, bool includeMembers, CancellationToken ct = default)
    {
        var name = ScimGroupParser.DisplayNameFrom(filter);
        var q = db.Set<UserGroup>().AsNoTracking().Where(g => g.IsActive);
        if (name is not null) { var key = name.ToLower(); q = q.Where(g => g.Name.ToLower() == key); }
        var total = await q.CountAsync(ct);
        startIndex = Math.Max(1, startIndex);
        count = Math.Clamp(count, 0, ScimService.MaxCount);
        var page = await q.OrderBy(g => g.Name).ThenBy(g => g.Id).Skip(startIndex - 1).Take(count).ToListAsync(ct);
        var list = new List<Dictionary<string, object?>>();
        foreach (var g in page) list.Add(await ToResourceAsync(g, includeMembers, ct));
        return new ScimListResult(total, startIndex, list);
    }

    public async Task<Dictionary<string, object?>> GetAsync(Guid id, bool includeMembers = true, CancellationToken ct = default) =>
        await ToResourceAsync(await FindAsync(id, ct), includeMembers, ct);

    public async Task<Dictionary<string, object?>> CreateAsync(JsonElement body, CancellationToken ct = default)
    {
        var name = ScimGroupParser.DisplayName(body) is { Length: > 0 } n ? n : throw new ScimException(400, "invalidValue", "Thiếu displayName.");
        if (name.Length > UserGroupService.NameMax) throw new ScimException(400, "invalidValue", "displayName tối đa 200 ký tự.");
        var existing = await groups.FindByNameAsync(name, ct);
        if (existing is { IsActive: true }) throw new ScimException(409, "uniqueness", $"Nhóm \"{name}\" đã tồn tại.");
        Guid id;
        if (existing is not null) { await groups.SetActiveAsync(existing.Id, true, ct); id = existing.Id; }   // nhóm bị xoá trước đó: dùng lại
        else id = (await groups.SaveAsync(null, name, null, ct, UserGroupSource.Scim, allowScim: true)).Id;
        if (ScimGroupParser.Members(body) is { } members) await groups.SetMembersAsync(id, members, replace: false, ct);
        return await GetAsync(id, true, ct);
    }

    /// <summary>PUT: thay tên và toàn bộ danh sách thành viên.</summary>
    public async Task<Dictionary<string, object?>> ReplaceAsync(Guid id, JsonElement body, CancellationToken ct = default)
    {
        var g = await FindAsync(id, ct);
        if (ScimGroupParser.DisplayName(body) is { Length: > 0 } name) await RenameAsync(g, name, ct);
        await groups.SetMembersAsync(id, ScimGroupParser.Members(body) ?? [], replace: true, ct);
        return await GetAsync(id, true, ct);
    }

    public async Task<Dictionary<string, object?>?> PatchAsync(Guid id, JsonElement body, CancellationToken ct = default)
    {
        var g = await FindAsync(id, ct);
        var change = ScimGroupParser.Patch(body);
        if (change.DisplayName is { Length: > 0 } name) await RenameAsync(g, name, ct);
        if (change.ReplaceMembers is { } all) await groups.SetMembersAsync(id, all, replace: true, ct);
        if (change.Add.Count > 0) await groups.SetMembersAsync(id, change.Add, replace: false, ct);
        if (change.Remove.Count > 0) await groups.RemoveMembersAsync(id, change.Remove, ct);
        return await GetAsync(id, true, ct);
    }

    public async Task DeactivateAsync(Guid id, CancellationToken ct = default)
    {
        await FindAsync(id, ct);
        await groups.SetActiveAsync(id, false, ct);
    }

    private async Task<UserGroup> FindAsync(Guid id, CancellationToken ct) =>
        await db.Set<UserGroup>().AsNoTracking().FirstOrDefaultAsync(g => g.Id == id && g.IsActive, ct) ?? throw new ScimException(404, "", "Không tìm thấy nhóm.");

    private async Task RenameAsync(UserGroup g, string name, CancellationToken ct)
    {
        if (name == g.Name) return;
        if (name.Length > UserGroupService.NameMax) throw new ScimException(400, "invalidValue", "displayName tối đa 200 ký tự.");
        try { await groups.SaveAsync(g.Id, name, g.Description, ct, allowScim: true); }
        catch (Lms.SharedKernel.Errors.ValidationException) { throw new ScimException(409, "uniqueness", $"Nhóm \"{name}\" đã tồn tại."); }
    }

    private async Task<Dictionary<string, object?>> ToResourceAsync(UserGroup g, bool includeMembers, CancellationToken ct)
    {
        var r = new Dictionary<string, object?>
        {
            ["schemas"] = new[] { GroupSchema },
            ["id"] = g.Id.ToString(),
            ["displayName"] = g.Name,
            ["meta"] = new Dictionary<string, object?>
            {
                ["resourceType"] = "Group", ["created"] = DateTime.SpecifyKind(g.CreatedAt, DateTimeKind.Utc),
                ["lastModified"] = DateTime.SpecifyKind(g.UpdatedAt ?? g.CreatedAt, DateTimeKind.Utc), ["location"] = urls.Absolute($"/scim/v2/Groups/{g.Id}"),
            },
        };
        if (includeMembers)
            r["members"] = (await groups.MembersAsync(g.Id, ct))
                .Select(u => new Dictionary<string, object?> { ["value"] = u.UserId.ToString(), ["display"] = u.FullName, ["$ref"] = urls.Absolute($"/scim/v2/Users/{u.UserId}") }).ToList();
        return r;
    }
}
