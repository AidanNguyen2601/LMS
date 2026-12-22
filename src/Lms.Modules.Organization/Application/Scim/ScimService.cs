using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application.Scim;

public sealed record ScimListResult(int Total, int StartIndex, IReadOnlyList<Dictionary<string, object?>> Resources);

/// <summary>
/// SCIM 2.0 cho đồng bộ nhân sự từ IdP/HRM (Entra ID, Okta...): người dùng được tạo/sửa/ngưng hoạt động qua UserService
/// nên mọi ràng buộc (giới hạn gói, trùng email, giao đào tạo cho nhân viên mới) vẫn đúng.
/// Xác thực bằng token riêng của từng doanh nghiệp (chỉ lưu bản băm SHA-256). DELETE = ngưng hoạt động, không xoá dữ liệu (lịch sử đào tạo).
/// Giới hạn: chỉ có Users (chưa có Groups); phòng ban/chức danh khớp theo tên hoặc mã có sẵn (không tự tạo).
/// </summary>
public sealed class ScimService(DbContext db, UserService users, ITenantSettings settings, IAppUrls urls)
{
    public const string TokenKey = "scim.token_hash";
    public const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    public const int MaxCount = 100;

    // ---------- Token ----------
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Tạo token mới (thay token cũ). Trả về token dạng chữ — chỉ hiện một lần.</summary>
    public async Task<string> GenerateTokenAsync(CancellationToken ct = default)
    {
        var token = "scim_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        await settings.SetAsync(TokenKey, HashToken(token), ct);
        return token;
    }

    public Task RevokeTokenAsync(CancellationToken ct = default) => settings.SetAsync(TokenKey, null, ct);

    public async Task<bool> IsEnabledAsync(CancellationToken ct = default) => !string.IsNullOrEmpty(await settings.GetAsync(TokenKey, ct));

    /// <summary>Tìm doanh nghiệp theo token (truy vấn liên tenant có chủ đích — token duy nhất toàn hệ thống do sinh ngẫu nhiên 256 bit). Null nếu sai/tắt.</summary>
    public async Task<Guid?> AuthenticateAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200) return null;
        var hash = HashToken(token);
        var tenantId = await db.Set<TenantSetting>().IgnoreQueryFilters().Where(s => s.Key == TokenKey && s.Value == hash)
            .Select(s => (Guid?)s.TenantId).FirstOrDefaultAsync(ct);
        if (tenantId is null) return null;
        return await db.Set<Tenant>().AnyAsync(t => t.Id == tenantId && t.IsActive, ct) ? tenantId : null;
    }

    // ---------- Users ----------
    public async Task<ScimListResult> ListAsync(string? filter, int startIndex, int count, CancellationToken ct = default)
    {
        startIndex = Math.Max(1, startIndex);
        count = Math.Clamp(count, 0, MaxCount);
        var query = db.Set<User>().AsNoTracking().AsQueryable();
        if (ScimParser.ParseFilter(filter) is { } f)
        {
            if (f.Attr is "username" or "emails.value" or "emails") { var norm = TextUtil.NormalizeEmail(f.Value); query = query.Where(u => u.NormalizedEmail == norm); }
            else if (f.Attr == "externalid") { var ext = f.Value; query = query.Where(u => u.ScimExternalId == ext); }
            else throw new ScimException(400, "invalidFilter", $"Không lọc được theo '{f.Attr}'.");
        }
        var total = await query.CountAsync(ct);
        var page = await query.OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).Skip(startIndex - 1).Take(count).ToListAsync(ct);
        var lookups = await LookupsAsync(ct);
        return new ScimListResult(total, startIndex, page.Select(u => ToResource(u, lookups)).ToList());
    }

    public async Task<Dictionary<string, object?>> GetAsync(Guid id, CancellationToken ct = default) =>
        ToResource(await FindAsync(id, ct), await LookupsAsync(ct));

    public async Task<Dictionary<string, object?>> CreateAsync(JsonElement body, CancellationToken ct = default)
    {
        var data = ScimParser.ParseUser(body);
        var email = data.LoginEmail ?? throw new ScimException(400, "invalidValue", "userName hoặc emails.value phải là địa chỉ email hợp lệ.");
        var norm = TextUtil.NormalizeEmail(email);
        if (await db.Set<User>().AnyAsync(u => u.NormalizedEmail == norm, ct)) throw new ScimException(409, "uniqueness", $"Email {email} đã tồn tại.");
        var learner = await db.Set<Role>().FirstOrDefaultAsync(r => r.Name == DefaultRoles.Learner, ct);
        var input = new UserInput { FullName = data.FullName ?? email.Split('@')[0], Email = email, Status = data.Active == false ? UserStatus.Inactive : UserStatus.Active, RoleIds = learner is null ? [] : [learner.Id] };
        await ApplyDataAsync(input, data, ct);
        var (user, _) = await Guard(() => users.CreateAsync(input, ct));
        if (data.ExternalId is { Length: > 0 } ext) await SetExternalIdAsync(user.Id, ext, ct);
        if (data.Language is { } lang) await users.SetLanguageAsync(user.Id, lang, ct);
        return await GetAsync(user.Id, ct);
    }

    /// <summary>PUT: thay thế. Thuộc tính tuỳ chọn vắng mặt được giữ nguyên (lenient, tránh IdP vô tình xoá dữ liệu); vai trò không bao giờ đổi qua SCIM.</summary>
    public async Task<Dictionary<string, object?>> ReplaceAsync(Guid id, JsonElement body, CancellationToken ct = default)
    {
        await UpdateFromAsync(id, ScimParser.ParseUser(body), ct);
        return await GetAsync(id, ct);
    }

    public async Task<Dictionary<string, object?>> PatchAsync(Guid id, JsonElement patch, CancellationToken ct = default)
    {
        var data = new ScimUserData();
        ScimParser.ApplyPatch(patch, data);
        await UpdateFromAsync(id, data, ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DELETE = ngưng hoạt động (giữ toàn bộ lịch sử đào tạo).</summary>
    public async Task DeactivateAsync(Guid id, CancellationToken ct = default) =>
        await UpdateFromAsync(id, new ScimUserData { Active = false }, ct);

    private async Task UpdateFromAsync(Guid id, ScimUserData data, CancellationToken ct)
    {
        var user = await FindAsync(id, ct);
        var input = new UserInput
        {
            FullName = user.FullName, Email = user.Email, EmployeeCode = user.EmployeeCode, Phone = user.Phone, DepartmentId = user.DepartmentId, JobTitleId = user.JobTitleId,
            ManagerId = user.ManagerId, HireDate = user.HireDate, Status = user.Status, RoleIds = user.Roles.Select(r => r.RoleId).ToList(),
        };
        if (data.LoginEmail is { } email && !string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            var norm = TextUtil.NormalizeEmail(email);
            if (await db.Set<User>().AnyAsync(u => u.NormalizedEmail == norm && u.Id != id, ct)) throw new ScimException(409, "uniqueness", $"Email {email} đã tồn tại.");
            input.Email = email;
        }
        else if (data.UserName is { Length: > 0 } && data.LoginEmail is null && data.Email is null)
            throw new ScimException(400, "invalidValue", "userName phải là địa chỉ email hợp lệ.");
        if (data.FullName is { } name) input.FullName = name;
        if (data.Active is { } active) input.Status = active ? UserStatus.Active : UserStatus.Inactive;
        await ApplyDataAsync(input, data, ct);
        if (input.ManagerId == id) throw new ScimException(400, "invalidValue", "Người dùng không thể là quản lý của chính mình.");
        await Guard(async () => { await users.UpdateAsync(id, input, ct); return 0; });
        if (data.ExternalId is { } extId) await SetExternalIdAsync(id, extId, ct);
        if (data.Language is { } lang) await users.SetLanguageAsync(id, lang, ct);
    }

    /// <summary>Phần chung tạo/sửa: mã nhân viên, điện thoại, phòng ban, chức danh, quản lý (khớp tên hoặc mã; không khớp thì bỏ qua).</summary>
    private async Task ApplyDataAsync(UserInput input, ScimUserData d, CancellationToken ct)
    {
        if (d.EmployeeNumber is { } en) input.EmployeeCode = string.IsNullOrWhiteSpace(en) ? null : en.Trim();
        if (d.Phone is { } ph) input.Phone = string.IsNullOrWhiteSpace(ph) ? null : ph.Trim();
        if (d.Department is { Length: > 0 } dep)
        {
            var key = dep.Trim().ToLower();
            var found = await db.Set<Department>().Where(x => x.Name.ToLower() == key || x.Code.ToLower() == key).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
            if (found is not null) input.DepartmentId = found;
        }
        else if (d.Department is not null) input.DepartmentId = null;
        if (d.Title is { Length: > 0 } title)
        {
            var key = title.Trim().ToLower();
            var found = await db.Set<JobTitle>().Where(x => x.Name.ToLower() == key || x.Code.ToLower() == key).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
            if (found is not null) input.JobTitleId = found;
        }
        if (d.ManagerId is not null)
        {
            if (d.ManagerId.Length == 0) input.ManagerId = null;
            else if (Guid.TryParse(d.ManagerId, out var mid) && await db.Set<User>().AnyAsync(u => u.Id == mid, ct)) input.ManagerId = mid;
        }
    }

    private async Task<User> FindAsync(Guid id, CancellationToken ct) =>
        await db.Set<User>().Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new ScimException(404, "", "Không tìm thấy người dùng.");

    private static async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (ValidationException ex) { throw new ScimException(400, "invalidValue", ex.Message); }
    }

    // ---------- Biểu diễn ----------
    private sealed record Lookups(Dictionary<Guid, string> Departments, Dictionary<Guid, string> Titles, Dictionary<Guid, string> Names);

    private async Task<Lookups> LookupsAsync(CancellationToken ct) => new(
        await db.Set<Department>().AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct),
        await db.Set<JobTitle>().AsNoTracking().ToDictionaryAsync(j => j.Id, j => j.Name, ct),
        []);

    private async Task SetExternalIdAsync(Guid id, string value, CancellationToken ct)
    {
        value = value.Trim();
        if (value.Length > 200) throw new ScimException(400, "invalidValue", "externalId tối đa 200 ký tự.");
        var u = await db.Set<User>().FirstAsync(x => x.Id == id, ct);
        u.ScimExternalId = value.Length == 0 ? null : value;
        await db.SaveChangesAsync(ct);
    }

    private Dictionary<string, object?> ToResource(User u, Lookups l)
    {
        var enterprise = new Dictionary<string, object?>();
        if (u.EmployeeCode is not null) enterprise["employeeNumber"] = u.EmployeeCode;
        if (u.DepartmentId is { } d && l.Departments.TryGetValue(d, out var dn)) enterprise["department"] = dn;
        if (u.ManagerId is { } m) enterprise["manager"] = new Dictionary<string, object?> { ["value"] = m.ToString() };
        var r = new Dictionary<string, object?>
        {
            ["schemas"] = enterprise.Count > 0 ? new[] { UserSchema, ScimParser.EnterpriseSchema } : new[] { UserSchema },
            ["id"] = u.Id.ToString(),
            ["userName"] = u.Email,
            ["name"] = new Dictionary<string, object?> { ["formatted"] = u.FullName },
            ["displayName"] = u.FullName,
            ["emails"] = new[] { new Dictionary<string, object?> { ["value"] = u.Email, ["type"] = "work", ["primary"] = true } },
            ["active"] = u.Status == UserStatus.Active,
            ["meta"] = new Dictionary<string, object?>
            {
                ["resourceType"] = "User", ["created"] = DateTime.SpecifyKind(u.CreatedAt, DateTimeKind.Utc), ["lastModified"] = DateTime.SpecifyKind(u.UpdatedAt ?? u.CreatedAt, DateTimeKind.Utc),
                ["location"] = urls.Absolute($"/scim/v2/Users/{u.Id}"),
            },
        };
        if (!string.IsNullOrEmpty(u.ScimExternalId)) r["externalId"] = u.ScimExternalId;
        if (!string.IsNullOrEmpty(u.PreferredLanguage)) r["preferredLanguage"] = u.PreferredLanguage;
        if (u.JobTitleId is { } j && l.Titles.TryGetValue(j, out var jt)) r["title"] = jt;
        if (!string.IsNullOrEmpty(u.Phone)) r["phoneNumbers"] = new[] { new Dictionary<string, object?> { ["value"] = u.Phone, ["type"] = "work" } };
        if (enterprise.Count > 0) r[ScimParser.EnterpriseSchema] = enterprise;
        return r;
    }
}
