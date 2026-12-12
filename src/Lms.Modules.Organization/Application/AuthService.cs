using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

/// <summary>RequiresTwoFactor: mật khẩu đúng nhưng tài khoản bật 2FA → phải nhập mã (TwoFactorService.VerifyLoginAsync) mới được đăng nhập.</summary>
public sealed record LoginResult(bool Success, string? Error, User? User = null, bool RequiresTwoFactor = false);

/// <summary>Xác thực đăng nhập: mật khẩu (có khoá tạm khi sai nhiều lần) và SSO (Microsoft Entra ID / Google).</summary>
public sealed class AuthService(DbContext db, IPasswordHasher hasher, IClock clock, IEventBus events)
{
    public const int MaxFailedAttempts = 5;
    internal const string InvalidCodeMessage = "Mã xác thực không đúng.";
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const string InvalidMessage = "Email hoặc mật khẩu không đúng.";

    public Task<Tenant?> FindTenantByCodeAsync(string? code, CancellationToken ct = default)
    {
        var c = (code ?? "").Trim().ToLowerInvariant();
        return db.Set<Tenant>().FirstOrDefaultAsync(t => t.Code == c, ct);
    }

    public Task<Tenant?> FindTenantByHostAsync(string host, CancellationToken ct = default)
    {
        var h = host.ToLowerInvariant();
        return db.Set<Tenant>().FirstOrDefaultAsync(t => t.Hostname == h, ct);
    }

    public Task<Tenant?> GetTenantAsync(Guid id, CancellationToken ct = default) =>
        db.Set<Tenant>().FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<LoginResult> PasswordSignInAsync(Tenant tenant, string email, string password, CancellationToken ct = default)
    {
        if (!tenant.IsActive) return new(false, "Doanh nghiệp đang bị tạm khoá.");
        var norm = TextUtil.NormalizeEmail(email);
        var user = await db.Set<User>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id && u.NormalizedEmail == norm, ct);
        if (user is null || user.PasswordHash is null) return new(false, InvalidMessage);
        if (!tenant.AllowPasswordLogin && !user.IsPlatformAdmin) return new(false, "Doanh nghiệp chỉ cho phép đăng nhập bằng SSO.");
        if (user.Status != UserStatus.Active) return new(false, "Tài khoản đã bị vô hiệu hoá.");

        var now = clock.UtcNow;
        if (user.LockoutEnd > now)
            return new(false, $"Tài khoản tạm khoá do nhập sai nhiều lần. Thử lại sau {Math.Ceiling((user.LockoutEnd.Value - now).TotalMinutes)} phút.");

        if (!hasher.Verify(user.PasswordHash, password, out var needsRehash))
        {
            user.AccessFailedCount++;
            if (user.AccessFailedCount >= MaxFailedAttempts)
            {
                user.LockoutEnd = now.Add(LockoutDuration);
                user.AccessFailedCount = 0;
            }
            await db.SaveChangesAsync(ct);
            return new(false, InvalidMessage);
        }

        if (needsRehash) user.PasswordHash = hasher.Hash(password);
        if (user.TwoFactorEnabled)
        {
            // Chưa xoá bộ đếm sai: tránh dò mã 2FA bằng cách nhập lại mật khẩu để reset bộ đếm
            await db.SaveChangesAsync(ct);
            return new(false, null, user, RequiresTwoFactor: true);
        }
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        await db.SaveChangesAsync(ct);
        return new(true, null, user);
    }

    /// <summary>
    /// Đăng nhập SSO: tìm tenant (đã chọn ở màn hình đăng nhập, hoặc theo tên miền email),
    /// liên kết tài khoản theo email, tự tạo tài khoản nếu doanh nghiệp bật SsoAutoProvision.
    /// </summary>
    public async Task<LoginResult> ExternalSignInAsync(Guid? tenantId, string provider, string subject, string email, string? fullName, CancellationToken ct = default)
    {
        if (!TextUtil.IsValidEmail(email)) return new(false, "Nhà cung cấp SSO không trả về email.");
        var domain = email.Split('@')[1].ToLowerInvariant();
        var tenants = await db.Set<Tenant>().Where(t => t.IsActive).ToListAsync(ct);
        var tenant = tenantId is { } tid ? tenants.FirstOrDefault(t => t.Id == tid) : tenants.FirstOrDefault(t => t.EmailDomains.Contains(domain));
        if (tenant is null) return new(false, $"Tên miền {domain} chưa được đăng ký SSO với doanh nghiệp nào.");
        if (!tenant.EmailDomains.Contains(domain)) return new(false, $"Doanh nghiệp không cho phép SSO với tên miền {domain}.");

        var users = db.Set<User>().IgnoreQueryFilters().Where(u => u.TenantId == tenant.Id);
        var user = await users.FirstOrDefaultAsync(u => u.ExternalProvider == provider && u.ExternalSubject == subject, ct);
        if (user is null)
        {
            var norm = TextUtil.NormalizeEmail(email);
            user = await users.FirstOrDefaultAsync(u => u.NormalizedEmail == norm, ct);
            if (user is null)
            {
                if (!tenant.SsoAutoProvision) return new(false, "Tài khoản chưa có trong hệ thống. Liên hệ quản trị viên đào tạo.");
                user = new User
                {
                    TenantId = tenant.Id, Email = email.Trim(), NormalizedEmail = norm,
                    FullName = string.IsNullOrWhiteSpace(fullName) ? email.Split('@')[0] : fullName.Trim(),
                };
                var learner = await db.Set<Role>().IgnoreQueryFilters().FirstOrDefaultAsync(r => r.TenantId == tenant.Id && r.Name == DefaultRoles.Learner, ct);
                if (learner is not null) user.Roles.Add(new UserRole { UserId = user.Id, RoleId = learner.Id });
                db.Add(user);
            }
            user.ExternalProvider = provider;
            user.ExternalSubject = subject;
        }
        if (user.Status != UserStatus.Active) return new(false, "Tài khoản đã bị vô hiệu hoá.");
        var isNew = db.Entry(user).State == EntityState.Added;
        user.LastLoginAt = clock.UtcNow;
        var created = isNew ? new UserCreated(tenant.Id, user.Id) : null;
        if (created is not null) events.Stage(created);
        await db.SaveChangesAsync(ct);
        if (created is not null) await events.PublishAsync(created, ct);
        return new(true, null, user);
    }

    /// <summary>Thông tin bảo mật của người dùng (quyền, trạng thái) — Web cache vài phút.</summary>
    public async Task<UserSecurityContext?> GetSecurityContextAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Set<User>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;
        var tenantActive = await db.Set<Tenant>().AnyAsync(t => t.Id == user.TenantId && t.IsActive, ct);
        var roleIds = await db.Set<UserRole>().Where(r => r.UserId == userId).Select(r => r.RoleId).ToListAsync(ct);
        var perms = await db.Set<RolePermission>().Where(p => roleIds.Contains(p.RoleId)).Select(p => p.Permission).Distinct().ToListAsync(ct);
        // Chính sách bắt buộc 2FA của doanh nghiệp: áp cho người đăng nhập bằng mật khẩu chưa bật 2FA (SSO do IdP lo MFA)
        var twoFactorRequired = false;
        if (!user.TwoFactorEnabled && user.PasswordHash is not null)
        {
            var pol = await db.Set<TenantSetting>().IgnoreQueryFilters().AsNoTracking()
                .Where(s => s.TenantId == user.TenantId && (s.Key == SettingKeys.Require2fa || s.Key == SettingKeys.Require2faRoles)).ToListAsync(ct);
            var mode = pol.FirstOrDefault(s => s.Key == SettingKeys.Require2fa)?.Value;
            if (mode == "all") twoFactorRequired = true;
            else if (mode == "roles")
            {
                var chosen = (pol.FirstOrDefault(s => s.Key == SettingKeys.Require2faRoles)?.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                twoFactorRequired = roleIds.Any(r => chosen.Contains(r.ToString()));
            }
        }
        return new UserSecurityContext(user.Id, user.TenantId, user.Email, user.FullName, user.Status == UserStatus.Active,
            user.IsPlatformAdmin, user.SecurityStamp, perms.ToHashSet(), tenantActive, twoFactorRequired);
    }

    /// <summary>
    /// Quên mật khẩu: tìm tài khoản được phép đặt lại (đang hoạt động, doanh nghiệp cho đăng nhập mật khẩu).
    /// Trả null nếu không hợp lệ — trang web luôn hiện cùng một thông báo để không lộ email nào tồn tại.
    /// </summary>
    public async Task<User?> FindUserForPasswordResetAsync(Tenant tenant, string email, CancellationToken ct = default)
    {
        if (!tenant.IsActive || !TextUtil.IsValidEmail(email)) return null;
        var norm = TextUtil.NormalizeEmail(email);
        var user = await db.Set<User>().IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(u => u.TenantId == tenant.Id && u.NormalizedEmail == norm, ct);
        if (user is null || user.Status != UserStatus.Active) return null;
        if (!tenant.AllowPasswordLogin && !user.IsPlatformAdmin) return null;
        return user;
    }

    /// <summary>
    /// Đặt lại mật khẩu bằng link trong email. Link gắn với SecurityStamp lúc gửi:
    /// đặt lại xong stamp đổi → link (và mọi phiên đăng nhập cũ) hết hiệu lực, chỉ dùng được một lần.
    /// </summary>
    public async Task<User> ResetPasswordAsync(Guid tenantId, Guid userId, string securityStamp, string newPassword, CancellationToken ct = default)
    {
        var user = await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenantId, ct);
        if (user is null || user.Status != UserStatus.Active || user.SecurityStamp != securityStamp)
            throw new ValidationException("Link đặt lại mật khẩu không hợp lệ hoặc đã được dùng. Hãy yêu cầu link mới.");
        var errors = PasswordPolicy.Validate(newPassword);
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));
        user.PasswordHash = hasher.Hash(newPassword);
        user.MustChangePassword = false;
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.RotateSecurityStamp();
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("người dùng");
        if (user.PasswordHash is not null && !hasher.Verify(user.PasswordHash, currentPassword, out _))
            throw new ValidationException("Mật khẩu hiện tại không đúng.");
        var errors = PasswordPolicy.Validate(newPassword);
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));
        user.PasswordHash = hasher.Hash(newPassword);
        user.MustChangePassword = false;
        user.RotateSecurityStamp();
        await db.SaveChangesAsync(ct);
    }
}
