using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed record TwoFactorSetup(string SecretBase32, string ProvisioningUri);

/// <summary>
/// Xác thực 2 lớp bằng ứng dụng (TOTP): cài đặt (quét QR → nhập mã để bật), xác minh khi đăng nhập (mã 6 số hoặc mã dự phòng),
/// tạo lại mã dự phòng, tắt (người dùng tự tắt cần mật khẩu; quản trị tắt giúp khi mất điện thoại).
/// Khoá bí mật lưu mã hoá; sai mã tính vào số lần đăng nhập sai (khoá tạm như sai mật khẩu).
/// </summary>
public sealed class TwoFactorService(DbContext db, ISecretProtector protector, IPasswordHasher hasher, IClock clock)
{
    private async Task<User> LoadAsync(Guid userId, CancellationToken ct) =>
        await db.Set<User>().IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("người dùng");

    private byte[]? Secret(User u) =>
        u.TwoFactorSecret is { } enc && protector.Unprotect(enc) is { } b32 ? Totp.FromBase32(b32) : null;

    /// <summary>Bắt đầu cài đặt: tạo khoá mới (chưa bật cho tới khi xác nhận mã đúng).</summary>
    public async Task<TwoFactorSetup> BeginSetupAsync(Guid userId, string issuer, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        if (user.TwoFactorEnabled) throw new ValidationException("Xác thực 2 lớp đang bật. Tắt trước nếu muốn cài lại.");
        var secret = Totp.NewSecret();
        var b32 = Totp.ToBase32(secret);
        user.TwoFactorSecret = protector.Protect(b32);
        await db.SaveChangesAsync(ct);
        return new TwoFactorSetup(b32, Totp.ProvisioningUri(issuer, user.Email, secret));
    }

    /// <summary>Thông tin cài đặt đang chờ xác nhận (khi tải lại trang).</summary>
    public async Task<TwoFactorSetup?> PendingSetupAsync(Guid userId, string issuer, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        if (user.TwoFactorEnabled || Secret(user) is not { } secret) return null;
        return new TwoFactorSetup(Totp.ToBase32(secret), Totp.ProvisioningUri(issuer, user.Email, secret));
    }

    /// <summary>Xác nhận mã từ ứng dụng → bật 2FA, trả về 10 mã dự phòng (chỉ hiện một lần).</summary>
    public async Task<List<string>> EnableAsync(Guid userId, string code, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        if (user.TwoFactorEnabled) throw new ValidationException("Xác thực 2 lớp đã bật.");
        var secret = Secret(user) ?? throw new ValidationException("Chưa bắt đầu cài đặt. Hãy tải lại trang.");
        var step = Totp.Verify(secret, code, clock.UtcNow) ?? throw new ValidationException("Mã không đúng. Kiểm tra giờ trên điện thoại và nhập mã mới nhất.");
        user.TwoFactorEnabled = true;
        user.TwoFactorLastStep = step;
        var codes = Totp.NewRecoveryCodes();
        user.TwoFactorRecoveryCodes = string.Join(';', codes.Select(Totp.HashRecoveryCode));
        user.RotateSecurityStamp(); // đăng xuất các phiên khác
        await db.SaveChangesAsync(ct);
        return codes;
    }

    /// <summary>Bước 2 khi đăng nhập: mã 6 số hoặc mã dự phòng (dùng một lần). Sai nhiều lần → khoá tạm như sai mật khẩu.</summary>
    public async Task<LoginResult> VerifyLoginAsync(Guid userId, string code, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        var now = clock.UtcNow;
        if (user.Status != UserStatus.Active) return new(false, "Tài khoản đã bị vô hiệu hoá.");
        if (user.LockoutEnd > now)
            return new(false, $"Tài khoản tạm khoá do nhập sai nhiều lần. Thử lại sau {Math.Ceiling((user.LockoutEnd.Value - now).TotalMinutes)} phút.");
        if (!user.TwoFactorEnabled || Secret(user) is not { } secret) return new(false, "Tài khoản chưa bật xác thực 2 lớp.");

        var ok = false;
        if (Totp.Verify(secret, code, now, user.TwoFactorLastStep) is { } step)
        {
            user.TwoFactorLastStep = step;
            ok = true;
        }
        else if (!string.IsNullOrWhiteSpace(code) && code.Trim().Length >= 8)
        {
            var hash = Totp.HashRecoveryCode(code);
            var list = (user.TwoFactorRecoveryCodes ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (list.Remove(hash))
            {
                user.TwoFactorRecoveryCodes = string.Join(';', list);
                ok = true;
            }
        }
        if (!ok)
        {
            user.AccessFailedCount++;
            if (user.AccessFailedCount >= AuthService.MaxFailedAttempts)
            {
                user.LockoutEnd = now.Add(AuthService.LockoutDuration);
                user.AccessFailedCount = 0;
            }
            await db.SaveChangesAsync(ct);
            return new(false, AuthService.InvalidCodeMessage);
        }
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAt = now;
        await db.SaveChangesAsync(ct);
        return new(true, null, user);
    }

    public async Task<int> RecoveryCodesLeftAsync(Guid userId, CancellationToken ct = default) =>
        ((await LoadAsync(userId, ct)).TwoFactorRecoveryCodes ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Tạo bộ mã dự phòng mới (bộ cũ hết hiệu lực) — cần mã 6 số hiện tại.</summary>
    public async Task<List<string>> RegenerateRecoveryCodesAsync(Guid userId, string code, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        if (!user.TwoFactorEnabled || Secret(user) is not { } secret) throw new ValidationException("Xác thực 2 lớp chưa bật.");
        var step = Totp.Verify(secret, code, clock.UtcNow, user.TwoFactorLastStep) ?? throw new ValidationException(AuthService.InvalidCodeMessage);
        user.TwoFactorLastStep = step;
        var codes = Totp.NewRecoveryCodes();
        user.TwoFactorRecoveryCodes = string.Join(';', codes.Select(Totp.HashRecoveryCode));
        await db.SaveChangesAsync(ct);
        return codes;
    }

    /// <summary>Người dùng tự tắt: cần mật khẩu hiện tại (tài khoản có mật khẩu).</summary>
    public async Task DisableAsync(Guid userId, string? currentPassword, CancellationToken ct = default)
    {
        var user = await LoadAsync(userId, ct);
        if (user.PasswordHash is not null && !hasher.Verify(user.PasswordHash, currentPassword ?? "", out _))
            throw new ValidationException("Mật khẩu hiện tại không đúng.");
        Clear(user);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Quản trị tắt giúp (nhân viên mất điện thoại và mã dự phòng). Gọi từ trang quản lý người dùng (đã kiểm tra quyền, cùng doanh nghiệp).</summary>
    public async Task AdminResetAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Set<User>().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("người dùng");
        Clear(user);
        await db.SaveChangesAsync(ct);
    }

    private static void Clear(User u)
    {
        u.TwoFactorEnabled = false;
        u.TwoFactorSecret = null;
        u.TwoFactorRecoveryCodes = null;
        u.TwoFactorLastStep = null;
        u.RotateSecurityStamp();
    }
}
