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
/// SCIM Groups ↔ phòng ban: mỗi nhóm của IdP là một phòng ban (tên nhóm = tên phòng ban), thành viên nhóm = nhân viên thuộc phòng ban đó.
/// Nhóm khớp phòng ban đã có theo tên (không phân biệt hoa thường); người thuộc nhiều nhóm sẽ ở phòng ban của lần cập nhật sau cùng.
/// Xoá nhóm = ngưng dùng phòng ban (không xoá, nhân viên giữ nguyên phòng ban cho lịch sử/báo cáo).
/// </summary>
public sealed class ScimGroupService(DbContext db, OrgService org, UserService users, IAppUrls urls)
{
    public const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    public async Task<ScimListResult> ListAsync(string? filter, int startIndex, int count, bool includeMembers, CancellationToken ct = default)
    {
        var name = ScimGroupParser.DisplayNameFrom(filter);
        var q = db.Set<Department>().AsNoTracking().Where(d => d.IsActive);
        if (name is not null) { var key = name.ToLower(); q = q.Where(d => d.Name.ToLower() == key); }
        var total = await q.CountAsync(ct);
        startIndex = Math.Max(1, startIndex);
        count = Math.Clamp(count, 0, ScimService.MaxCount);
        var page = await q.OrderBy(d => d.Name).ThenBy(d => d.Id).Skip(startIndex - 1).Take(count).ToListAsync(ct);
        var list = new List<Dictionary<string, object?>>();
        foreach (var d in page) list.Add(await ToResourceAsync(d, includeMembers, ct));
        return new ScimListResult(total, startIndex, list);
    }

    public async Task<Dictionary<string, object?>> GetAsync(Guid id, bool includeMembers = true, CancellationToken ct = default) =>
        await ToResourceAsync(await FindAsync(id, ct), includeMembers, ct);

    public async Task<Dictionary<string, object?>> CreateAsync(JsonElement body, CancellationToken ct = default)
    {
        var name = ScimGroupParser.DisplayName(body) is { Length: > 0 } n ? n : throw new ScimException(400, "invalidValue", "Thiếu displayName.");
        if (name.Length > 200) throw new ScimException(400, "invalidValue", "displayName tối đa 200 ký tự.");
        var key = name.ToLower();
        var existing = await db.Set<Department>().FirstOrDefaultAsync(d => d.Name.ToLower() == key, ct);
        if (existing is { IsActive: true }) throw new ScimException(409, "uniqueness", $"Nhóm \"{name}\" đã tồn tại.");
        var dept = existing is not null
            ? await org.SaveDepartmentAsync(existing.Id, existing.Code, existing.Name, existing.ParentId, existing.ManagerId, true, existing.SortOrder, ct)   // nhóm bị xoá trước đó: dùng lại
            : await org.SaveDepartmentAsync(null, await NewCodeAsync(name, ct), name, null, null, true, 0, ct);
        if (ScimGroupParser.Members(body) is { } members) await SetMembersAsync(dept.Id, members, replace: false, ct);
        return await GetAsync(dept.Id, true, ct);
    }

    /// <summary>PUT: thay tên và toàn bộ danh sách thành viên (thành viên không còn trong danh sách được bỏ khỏi phòng ban).</summary>
    public async Task<Dictionary<string, object?>> ReplaceAsync(Guid id, JsonElement body, CancellationToken ct = default)
    {
        var dept = await FindAsync(id, ct);
        if (ScimGroupParser.DisplayName(body) is { Length: > 0 } name) await RenameAsync(dept, name, ct);
        await SetMembersAsync(id, ScimGroupParser.Members(body) ?? [], replace: true, ct);
        return await GetAsync(id, true, ct);
    }

    public async Task<Dictionary<string, object?>?> PatchAsync(Guid id, JsonElement body, CancellationToken ct = default)
    {
        var dept = await FindAsync(id, ct);
        var change = ScimGroupParser.Patch(body);
        if (change.DisplayName is { Length: > 0 } name) await RenameAsync(dept, name, ct);
        if (change.ReplaceMembers is { } all) await SetMembersAsync(id, all, replace: true, ct);
        if (change.Add.Count > 0) await SetMembersAsync(id, change.Add, replace: false, ct);
        if (change.Remove.Count > 0) await RemoveMembersAsync(id, change.Remove, ct);
        return await GetAsync(id, true, ct);
    }

    /// <summary>DELETE: ngưng dùng phòng ban (giữ dữ liệu); IdP tạo lại nhóm cùng tên thì phòng ban được bật lại.</summary>
    public async Task DeactivateAsync(Guid id, CancellationToken ct = default)
    {
        var d = await FindAsync(id, ct);
        await org.SaveDepartmentAsync(d.Id, d.Code, d.Name, d.ParentId, d.ManagerId, false, d.SortOrder, ct);
    }

    private async Task<Department> FindAsync(Guid id, CancellationToken ct) =>
        await db.Set<Department>().AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.IsActive, ct) ?? throw new ScimException(404, "", "Không tìm thấy nhóm.");

    private async Task RenameAsync(Department d, string name, CancellationToken ct)
    {
        if (name.Length > 200) throw new ScimException(400, "invalidValue", "displayName tối đa 200 ký tự.");
        if (name == d.Name) return;
        var key = name.ToLower();
        if (await db.Set<Department>().AnyAsync(x => x.Id != d.Id && x.IsActive && x.Name.ToLower() == key, ct)) throw new ScimException(409, "uniqueness", $"Nhóm \"{name}\" đã tồn tại.");
        await org.SaveDepartmentAsync(d.Id, d.Code, name, d.ParentId, d.ManagerId, d.IsActive, d.SortOrder, ct);
    }

    /// <summary>Đưa người dùng vào phòng ban; replace = true thì người đang thuộc phòng ban mà không có trong danh sách bị bỏ ra. Id lạ (không thuộc doanh nghiệp) bị bỏ qua.</summary>
    private async Task SetMembersAsync(Guid deptId, IReadOnlyCollection<Guid> memberIds, bool replace, CancellationToken ct)
    {
        var ids = memberIds.Distinct().ToList();
        foreach (var u in await db.Set<User>().Include(u => u.Roles).Where(u => ids.Contains(u.Id) && u.DepartmentId != deptId).ToListAsync(ct))
            await MoveAsync(u, deptId, ct);
        if (replace)
            foreach (var u in await db.Set<User>().Include(u => u.Roles).Where(u => u.DepartmentId == deptId && !ids.Contains(u.Id)).ToListAsync(ct))
                await MoveAsync(u, null, ct);
    }

    private async Task RemoveMembersAsync(Guid deptId, IReadOnlyCollection<Guid> memberIds, CancellationToken ct)
    {
        var ids = memberIds.Distinct().ToList();
        foreach (var u in await db.Set<User>().Include(u => u.Roles).Where(u => ids.Contains(u.Id) && u.DepartmentId == deptId).ToListAsync(ct))
            await MoveAsync(u, null, ct);
    }

    /// <summary>Đổi phòng ban qua UserService (cùng kiểm tra, nhật ký và sự kiện như sửa người dùng; đối tượng giao đào tạo theo phòng ban tự cập nhật).</summary>
    private Task MoveAsync(User u, Guid? deptId, CancellationToken ct) => users.UpdateAsync(u.Id, new UserInput
    {
        FullName = u.FullName, Email = u.Email, EmployeeCode = u.EmployeeCode, Phone = u.Phone, DepartmentId = deptId, JobTitleId = u.JobTitleId,
        ManagerId = u.ManagerId, HireDate = u.HireDate, Status = u.Status, RoleIds = u.Roles.Select(r => r.RoleId).ToList(),
    }, ct);

    private async Task<string> NewCodeAsync(string name, CancellationToken ct)
    {
        var stem = TextUtil.Slugify(name, 40).ToUpperInvariant();
        if (stem.Length == 0) stem = "SCIM";
        var code = stem;
        for (var i = 2; await db.Set<Department>().AnyAsync(d => d.Code == code, ct); i++) code = $"{stem}-{i}";
        return code;
    }

    private async Task<Dictionary<string, object?>> ToResourceAsync(Department d, bool includeMembers, CancellationToken ct)
    {
        var r = new Dictionary<string, object?>
        {
            ["schemas"] = new[] { GroupSchema },
            ["id"] = d.Id.ToString(),
            ["displayName"] = d.Name,
            ["meta"] = new Dictionary<string, object?>
            {
                ["resourceType"] = "Group", ["created"] = DateTime.SpecifyKind(d.CreatedAt, DateTimeKind.Utc),
                ["lastModified"] = DateTime.SpecifyKind(d.UpdatedAt ?? d.CreatedAt, DateTimeKind.Utc), ["location"] = urls.Absolute($"/scim/v2/Groups/{d.Id}"),
            },
        };
        if (includeMembers)
            r["members"] = (await db.Set<User>().AsNoTracking().Where(u => u.DepartmentId == d.Id).OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName }).ToListAsync(ct))
                .Select(u => new Dictionary<string, object?> { ["value"] = u.Id.ToString(), ["display"] = u.FullName, ["$ref"] = urls.Absolute($"/scim/v2/Users/{u.Id}") }).ToList();
        return r;
    }
}
