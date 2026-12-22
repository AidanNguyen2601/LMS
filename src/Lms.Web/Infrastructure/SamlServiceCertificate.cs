using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Lms.SharedKernel.Abstractions;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Chứng chỉ ký của LMS (SAML Service Provider): dùng để ký AuthnRequest (khi IdP yêu cầu) và lệnh/phản hồi đăng xuất đơn (SLO).
/// Công khai trong metadata SP (/Saml2) để IdP nhập. Mặc định tự sinh một lần (RSA 2048, 10 năm), lưu dạng đã mã hoá bằng DataProtection
/// trong thư mục dữ liệu — không có khoá bí mật nào trong code/cấu hình. Muốn dùng chứng chỉ riêng: Sso:Saml:SpCertificatePath (+ mật khẩu PFX
/// Sso:Saml:SpCertificatePassword, đặt trong .env).
/// </summary>
public static class SamlServiceCertificate
{
    private const string StorageKey = "_system/saml-sp-certificate.txt";

    public static X509Certificate2 LoadOrCreate(IFileStorage storage, ISecretProtector protector, IConfiguration config, ILogger logger)
    {
        if (config["Sso:Saml:SpCertificatePath"] is { Length: > 0 } path)
            return X509CertificateLoader.LoadPkcs12FromFile(path, config["Sso:Saml:SpCertificatePassword"]);

        var file = storage.GetPhysicalPath(StorageKey);
        if (File.Exists(file))
        {
            if (protector.Unprotect(File.ReadAllText(file)) is { Length: > 0 } b64)
                return X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(b64), null);
            logger.LogWarning("Không giải mã được chứng chỉ SAML SP (khoá DataProtection đã đổi?) — tạo chứng chỉ mới; cần cập nhật metadata SP ở IdP");
        }
        var pfx = CreateSelfSigned();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, protector.Protect(Convert.ToBase64String(pfx)));
        return X509CertificateLoader.LoadPkcs12(pfx, null);
    }

    /// <summary>PFX (không mật khẩu, chỉ nằm trong bộ nhớ trước khi mã hoá) của chứng chỉ tự ký dùng để ký SAML.</summary>
    public static byte[] CreateSelfSigned()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=LMS SAML Service Provider", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return cert.Export(X509ContentType.Pfx);
    }
}
