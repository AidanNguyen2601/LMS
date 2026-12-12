using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.SettingsManage)]
public sealed class SettingsModel(TenantService tenants, AuthService auth, ITenantSettings settings, IAuthenticationSchemeProvider schemes,
    Lms.Modules.Organization.Application.Scim.ScimService scim, SamlSettingsService saml, IAppUrls urls) : LmsPageModel
{
    private static readonly string[] EditableKeys =
    [
        SettingKeys.GamificationEnabled, SettingKeys.PointsLesson, SettingKeys.PointsCourse, SettingKeys.PointsExamPass, SettingKeys.PointsPerfectBonus,
        SettingKeys.PointsPath, SettingKeys.CertificateSignerName, SettingKeys.CertificateSignerTitle,
    ];

    public Tenant? Tenant { get; private set; }
    public Dictionary<string, string?> Values { get; } = [];
    public List<string> SsoProviders { get; } = [];
    public bool ScimEnabled { get; private set; }
    public string ScimUrl => urls.Absolute("/scim/v2");
    public SamlIdp? Saml { get; private set; }
    public string SamlEntityId => urls.Absolute("/Saml2");
    public string SamlAcsUrl => urls.Absolute("/Saml2/Acs");
    public string SamlMetadataUrl => urls.Absolute("/Saml2");
    /// <summary>Token SCIM vừa tạo — chỉ hiện một lần (TempData).</summary>
    [TempData] public string? NewScimToken { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostProfileAsync(string name, string primaryColor, string timeZoneId, bool allowPasswordLogin, bool ssoAutoProvision, string? ssoEmailDomains) =>
        RunAsync(() => tenants.UpdateProfileAsync(CurrentUser.TenantId!.Value, name, primaryColor, timeZoneId, allowPasswordLogin, ssoAutoProvision, ssoEmailDomains, Ct),
            () => RedirectToPage(), "Đã lưu cấu hình.", LoadAsync);


    public Task<IActionResult> OnPostSamlSaveAsync(string entityId, string ssoUrl, string certificate) =>
        RunAndRedirectAsync(() => saml.SaveAsync(entityId, ssoUrl, certificate, allowHttp: false, Ct), "Đã lưu cấu hình SAML.", () => RedirectToPage());

    public Task<IActionResult> OnPostSamlClearAsync() =>
        RunAndRedirectAsync(() => saml.ClearAsync(Ct), "Đã tắt SAML.", () => RedirectToPage());

    public async Task<IActionResult> OnPostScimGenerateAsync()
    {
        NewScimToken = await scim.GenerateTokenAsync(Ct);
        return RedirectToPage();
    }

    public Task<IActionResult> OnPostScimRevokeAsync() =>
        RunAndRedirectAsync(() => scim.RevokeTokenAsync(Ct), "Đã thu hồi token SCIM. IdP không còn đồng bộ được.", () => RedirectToPage());

    public Task<IActionResult> OnPostLogoAsync(IFormFile? logo) =>
        RunAsync(async () =>
        {
            if (logo is null) throw new Lms.SharedKernel.Errors.ValidationException("Chọn file ảnh logo.");
            await using var s = logo.OpenReadStream();
            await tenants.SetLogoAsync(CurrentUser.TenantId!.Value, s, logo.Length, Ct);
        }, () => RedirectToPage(), "Đã cập nhật logo.", LoadAsync);

    public Task<IActionResult> OnPostRemoveLogoAsync() =>
        RunAndRedirectAsync(() => tenants.RemoveLogoAsync(CurrentUser.TenantId!.Value, Ct), "Đã xoá logo.", () => RedirectToPage());

    public async Task<IActionResult> OnPostSettingsAsync(Dictionary<string, string?> values)
    {
        foreach (var key in EditableKeys)
        {
            if (!values.TryGetValue(key, out var v)) continue;
            // Số không âm cho các khoá điểm
            if (key.StartsWith("gamification.points") && (!int.TryParse(v, out var n) || n < 0)) v = "0";
            await settings.SetAsync(key, v?.Trim(), Ct);
        }
        Flash = "Đã lưu cấu hình.";
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        Tenant = await auth.GetTenantAsync(CurrentUser.TenantId!.Value, Ct);
        ScimEnabled = await scim.IsEnabledAsync(Ct);
        Saml = await saml.GetAsync(Ct);
        foreach (var key in EditableKeys) Values[key] = await settings.GetAsync(key, Ct);
        foreach (var n in new[] { AuthSchemes.Microsoft, AuthSchemes.Google })
            if (await schemes.GetSchemeAsync(n) is { } s) SsoProviders.Add(s.DisplayName ?? n);
    }
}
