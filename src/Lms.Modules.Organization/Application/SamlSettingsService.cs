using System.Security.Cryptography.X509Certificates;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

/// <summary>SloUrl: địa chỉ Single Logout của IdP (tuỳ chọn, bật đăng xuất đơn). SignRequests: IdP yêu cầu AuthnRequest có chữ ký của LMS.</summary>
public sealed record SamlIdp(Guid TenantId, string EntityId, string SsoUrl, string CertificateBase64, string? SloUrl = null, bool SignRequests = false);

/// <summary>
/// Cấu hình đăng nhập SAML 2.0 của doanh nghiệp (IdP: Okta, ADFS, Keycloak, Entra...). Lưu trong TenantSettings:
/// saml.entity_id, saml.sso_url, saml.cert (chứng chỉ ký công khai của IdP, Base64 DER), saml.slo_url (tuỳ chọn), saml.sign_requests ("true").
/// Bỏ trống/xoá = tắt SAML.
/// </summary>
public sealed class SamlSettingsService(DbContext db, ITenantSettings settings)
{
    public const string EntityIdKey = "saml.entity_id", SsoUrlKey = "saml.sso_url", CertKey = "saml.cert", SloUrlKey = "saml.slo_url", SignRequestsKey = "saml.sign_requests";
    private static readonly string[] AllKeys = [EntityIdKey, SsoUrlKey, CertKey, SloUrlKey, SignRequestsKey];

    public async Task<SamlIdp?> GetAsync(CancellationToken ct = default)
    {
        var id = await settings.GetAsync(EntityIdKey, ct);
        var url = await settings.GetAsync(SsoUrlKey, ct);
        var cert = await settings.GetAsync(CertKey, ct);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(cert)) return null;
        return new SamlIdp(Guid.Empty, id, url, cert, NullIfEmpty(await settings.GetAsync(SloUrlKey, ct)), await settings.GetAsync(SignRequestsKey, ct) == "true");
    }

    public async Task<SamlIdp?> GetForTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        var rows = await db.Set<TenantSetting>().IgnoreQueryFilters().AsNoTracking().Where(s => s.TenantId == tenantId && AllKeys.Contains(s.Key)).ToListAsync(ct);
        string? V(string k) => rows.FirstOrDefault(r => r.Key == k)?.Value;
        return V(EntityIdKey) is { Length: > 0 } id && V(SsoUrlKey) is { Length: > 0 } u && V(CertKey) is { Length: > 0 } c
            ? new SamlIdp(tenantId, id, u, c, NullIfEmpty(V(SloUrlKey)), V(SignRequestsKey) == "true") : null;
    }

    /// <summary>
    /// Lưu cấu hình. certificate nhận PEM (có/không dòng BEGIN/END) hoặc Base64 thuần; được kiểm tra là chứng chỉ X.509 hợp lệ.
    /// sloUrl (tuỳ chọn): Single Logout URL của IdP — có thì đăng xuất LMS đăng xuất luôn ở IdP và nhận lệnh đăng xuất từ IdP.
    /// </summary>
    public async Task SaveAsync(string entityId, string ssoUrl, string certificate, bool allowHttp, CancellationToken ct = default, string? sloUrl = null, bool signRequests = false)
    {
        entityId = (entityId ?? "").Trim(); ssoUrl = (ssoUrl ?? "").Trim(); sloUrl = NullIfEmpty(sloUrl?.Trim());
        if (entityId.Length is 0 or > 500) throw new ValidationException("Nhập Entity ID của IdP (tối đa 500 ký tự).");
        if (!Uri.TryCreate(ssoUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(allowHttp && uri.Scheme == Uri.UriSchemeHttp)))
            throw new ValidationException("SSO URL của IdP phải là địa chỉ https:// hợp lệ.");
        Uri? slo = null;
        if (sloUrl is not null && (!Uri.TryCreate(sloUrl, UriKind.Absolute, out slo) || (slo.Scheme != Uri.UriSchemeHttps && !(allowHttp && slo.Scheme == Uri.UriSchemeHttp))))
            throw new ValidationException("Single Logout URL của IdP phải là địa chỉ https:// hợp lệ (hoặc để trống).");
        var b64 = NormalizeCertificate(certificate);
        try { using var c = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(b64)); }
        catch (Exception) { throw new ValidationException("Chứng chỉ không hợp lệ. Dán chứng chỉ ký công khai (X.509) của IdP, dạng PEM hoặc Base64."); }
        // Mỗi Entity ID chỉ thuộc một doanh nghiệp (dùng để nhận ra doanh nghiệp từ phản hồi của IdP)
        var current = await settings.GetAsync(EntityIdKey, ct);
        if (!string.Equals(current, entityId, StringComparison.Ordinal) && await db.Set<TenantSetting>().IgnoreQueryFilters().AnyAsync(s => s.Key == EntityIdKey && s.Value == entityId, ct))
            throw new ValidationException("Entity ID này đã được doanh nghiệp khác dùng.");
        await settings.SetAsync(EntityIdKey, entityId, ct);
        await settings.SetAsync(SsoUrlKey, uri.ToString(), ct);
        await settings.SetAsync(CertKey, b64, ct);
        await settings.SetAsync(SloUrlKey, slo?.ToString(), ct);
        await settings.SetAsync(SignRequestsKey, signRequests ? "true" : null, ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        foreach (var k in AllKeys) await settings.SetAsync(k, null, ct);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>Tìm IdP và doanh nghiệp theo Entity ID trong phản hồi SAML (truy vấn liên tenant có chủ đích; kết quả chỉ dùng để xác thực chữ ký bằng chứng chỉ của đúng doanh nghiệp đó).</summary>
    public async Task<SamlIdp?> FindByEntityIdAsync(string entityId, CancellationToken ct = default)
    {
        var rows = await db.Set<TenantSetting>().IgnoreQueryFilters().AsNoTracking()
            .Where(s => AllKeys.Contains(s.Key)
                        && db.Set<TenantSetting>().IgnoreQueryFilters().Any(e => e.TenantId == s.TenantId && e.Key == EntityIdKey && e.Value == entityId))
            .ToListAsync(ct);
        if (rows.Count == 0) return null;
        var tenantId = rows[0].TenantId;
        if (!await db.Set<Tenant>().AnyAsync(t => t.Id == tenantId && t.IsActive, ct)) return null;
        string? V(string k) => rows.FirstOrDefault(r => r.Key == k)?.Value;
        return V(SsoUrlKey) is { Length: > 0 } url && V(CertKey) is { Length: > 0 } cert
            ? new SamlIdp(tenantId, entityId, url, cert, NullIfEmpty(V(SloUrlKey)), V(SignRequestsKey) == "true") : null;
    }

    public static string NormalizeCertificate(string? input)
    {
        var s = (input ?? "").Replace("-----BEGIN CERTIFICATE-----", "").Replace("-----END CERTIFICATE-----", "");
        return new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray());
    }
}
