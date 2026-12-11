using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed record TenantListItem(Guid Id, string Code, string Name, bool IsActive, string? Hostname, int UserCount, int? MaxUsers, DateTime CreatedAt);

/// <summary>Quản trị nền tảng: tạo doanh nghiệp mới kèm vai trò mẫu và tài khoản quản trị đầu tiên.</summary>
public sealed class TenantService(DbContext db, IPasswordHasher hasher, IFileStorage files)
{
    public async Task<List<TenantListItem>> ListAsync(CancellationToken ct = default)
    {
        var tenants = await db.Set<Tenant>().AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var counts = await db.Set<User>().IgnoreQueryFilters().GroupBy(u => u.TenantId)
            .Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
        return tenants.Select(t => new TenantListItem(t.Id, t.Code, t.Name, t.IsActive, t.Hostname, counts.GetValueOrDefault(t.Id), t.MaxUsers, t.CreatedAt)).ToList();
    }

    public async Task<Tenant> CreateAsync(string code, string name, string adminEmail, string adminName, string adminPassword, int? maxUsers, CancellationToken ct = default)
    {
        code = TextUtil.Slugify(code, 50);
        new Guard()
            .Require(code.Length >= 2, "Code", "Mã doanh nghiệp tối thiểu 2 ký tự (chữ thường, số, gạch ngang).")
            .NotEmpty(name, "Name", "Tên doanh nghiệp")
            .Require(TextUtil.IsValidEmail(adminEmail), "AdminEmail", "Email quản trị không hợp lệ.")
            .NotEmpty(adminName, "AdminName", "Họ tên quản trị")
            .ThrowIfInvalid();
        if (PasswordPolicy.Validate(adminPassword) is { Count: > 0 } errs) throw new ValidationException(string.Join(" ", errs));
        if (await db.Set<Tenant>().AnyAsync(t => t.Code == code, ct)) throw new ValidationException($"Mã doanh nghiệp '{code}' đã tồn tại.");

        var tenant = new Tenant { Code = code, Name = name.Trim(), MaxUsers = maxUsers };
        db.Add(tenant);
        var roles = SeedRoles(tenant.Id);
        var admin = new User
        {
            TenantId = tenant.Id, Email = adminEmail.Trim(), NormalizedEmail = TextUtil.NormalizeEmail(adminEmail),
            FullName = adminName.Trim(), PasswordHash = hasher.Hash(adminPassword),
        };
        admin.Roles.Add(new UserRole { UserId = admin.Id, RoleId = roles[DefaultRoles.Admin].Id });
        db.Add(admin);
        await db.SaveChangesAsync(ct);
        return tenant;
    }

    /// <summary>Tạo 5 vai trò mẫu cho tenant (dùng cả khi seed dữ liệu demo).</summary>
    public Dictionary<string, Role> SeedRoles(Guid tenantId)
    {
        var result = new Dictionary<string, Role>();
        foreach (var (roleName, desc, perms) in DefaultRoles.Definitions)
        {
            var role = new Role { TenantId = tenantId, Name = roleName, Description = desc, IsSystem = true };
            role.Permissions = perms.Select(p => new RolePermission { RoleId = role.Id, Permission = p }).ToList();
            db.Add(role);
            result[roleName] = role;
        }
        foreach (var (key, value) in SettingKeys.Defaults)
            db.Add(new TenantSetting { TenantId = tenantId, Key = key, Value = value });
        return result;
    }

    public async Task UpdateAsync(Guid id, string name, bool isActive, string? hostname, int? maxUsers, CancellationToken ct = default)
    {
        var t = await db.Set<Tenant>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("doanh nghiệp");
        if (t.IsPlatform && !isActive) throw new ValidationException("Không khoá được tenant hệ thống.");
        hostname = string.IsNullOrWhiteSpace(hostname) ? null : hostname.Trim().ToLowerInvariant();
        if (hostname is not null && await db.Set<Tenant>().AnyAsync(x => x.Hostname == hostname && x.Id != id, ct))
            throw new ValidationException("Tên miền đã gán cho doanh nghiệp khác.");
        t.Name = name.Trim(); t.IsActive = isActive; t.Hostname = hostname; t.MaxUsers = maxUsers;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cấu hình do quản trị doanh nghiệp tự chỉnh: thương hiệu, SSO, múi giờ.</summary>
    public async Task UpdateProfileAsync(Guid id, string name, string primaryColor, string timeZoneId, bool allowPasswordLogin,
        bool ssoAutoProvision, string? ssoEmailDomains, CancellationToken ct = default)
    {
        var t = await db.Set<Tenant>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("doanh nghiệp");
        if (!System.Text.RegularExpressions.Regex.IsMatch(primaryColor ?? "", "^#[0-9a-fA-F]{6}$")) throw new ValidationException("Màu chủ đạo phải dạng #RRGGBB.");
        try { TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); } catch { throw new ValidationException("Múi giờ không hợp lệ."); }
        if (!allowPasswordLogin && string.IsNullOrWhiteSpace(ssoEmailDomains))
            throw new ValidationException("Phải khai báo tên miền SSO trước khi tắt đăng nhập bằng mật khẩu.");
        t.Name = name.Trim(); t.PrimaryColor = primaryColor!; t.TimeZoneId = timeZoneId;
        t.AllowPasswordLogin = allowPasswordLogin; t.SsoAutoProvision = ssoAutoProvision;
        t.SsoEmailDomains = string.Join(",", (ssoEmailDomains ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim().ToLowerInvariant()));
        await db.SaveChangesAsync(ct);
    }

    public const long MaxLogoBytes = 1024 * 1024;

    /// <summary>Logo doanh nghiệp: PNG/JPEG/WebP/GIF ≤ 1 MB (kiểm tra cả nội dung file, không tin phần mở rộng). Không nhận SVG (có thể chứa script).</summary>
    public async Task SetLogoAsync(Guid id, Stream content, long length, CancellationToken ct = default)
    {
        var t = await db.Set<Tenant>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("doanh nghiệp");
        if (length <= 0) throw new ValidationException("Chọn file ảnh logo.");
        if (length > MaxLogoBytes) throw new ValidationException("Logo tối đa 1 MB.");
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        var ext = ImageSniffer.Detect(ms.GetBuffer().AsSpan(0, (int)ms.Length))
                  ?? throw new ValidationException("Logo phải là ảnh PNG, JPG, WebP hoặc GIF.");
        ms.Position = 0;
        var key = await files.SaveAsync(ms, $"{id}/branding", $"logo{ext}", ct);
        var old = t.LogoKey;
        t.LogoKey = key;
        await db.SaveChangesAsync(ct);
        if (old is not null) await files.DeleteAsync(old, ct);
    }

    public async Task RemoveLogoAsync(Guid id, CancellationToken ct = default)
    {
        var t = await db.Set<Tenant>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("doanh nghiệp");
        if (t.LogoKey is not { } old) return;
        t.LogoKey = null;
        await db.SaveChangesAsync(ct);
        await files.DeleteAsync(old, ct);
    }
}

/// <summary>Nhận dạng định dạng ảnh theo vài byte đầu (magic number). Trả về phần mở rộng hoặc null.</summary>
public static class ImageSniffer
{
    public static string? Detect(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return ".png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' && (b[4] == '7' || b[4] == '9') && b[5] == 'a') return ".gif";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        return null;
    }
}
