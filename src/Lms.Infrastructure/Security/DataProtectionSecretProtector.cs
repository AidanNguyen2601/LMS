using Microsoft.AspNetCore.DataProtection;

namespace Lms.Infrastructure.Security;

/// <summary>Mã hoá bí mật bằng Data Protection (khoá lưu volume /data/keys — mất khoá thì người dùng phải bật lại 2FA).</summary>
public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : SharedKernel.Abstractions.ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("lms.secrets.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string? Unprotect(string protectedText)
    {
        try { return _protector.Unprotect(protectedText); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}
