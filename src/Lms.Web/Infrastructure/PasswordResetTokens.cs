using Lms.Modules.Organization.Domain;
using Microsoft.AspNetCore.DataProtection;

namespace Lms.Web.Infrastructure;

public sealed record PasswordResetPayload(Guid TenantId, Guid UserId, string SecurityStamp);

/// <summary>
/// Token đặt lại mật khẩu: mã hoá + ký bằng Data Protection (khoá lưu volume), hết hạn sau 30 phút.
/// Không lưu database; dùng một lần nhờ SecurityStamp đổi sau khi đặt lại.
/// </summary>
public sealed class PasswordResetTokens(IDataProtectionProvider provider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector("lms.password-reset.v1").ToTimeLimitedDataProtector();

    public string Create(User user) => _protector.Protect($"{user.TenantId:N}|{user.Id:N}|{user.SecurityStamp}", Lifetime);

    public PasswordResetPayload? Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1000) return null;
        try
        {
            var parts = _protector.Unprotect(token).Split('|');
            return parts.Length == 3 && Guid.TryParse(parts[0], out var t) && Guid.TryParse(parts[1], out var u) ? new(t, u, parts[2]) : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null; // sai chữ ký hoặc hết hạn
        }
    }
}
