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
    Lms.Modules.Organization.Application.Scim.ScimService scim, SamlSettingsService saml, RoleService roles, UserContextCache userCache, IAppUrls urls) : LmsPageModel
{
    private static readonly string[] EditableKeys =
    [
        SettingKeys.GamificationEnabled, SettingKeys.PointsLesson, SettingKeys.PointsCourse, SettingKeys.PointsExamPass, SettingKeys.PointsPerfectBonus,
        SettingKeys.PointsPath, SettingKeys.CertificateSignerName, SettingKeys.CertificateSignerTitle, SettingKeys.AnonymizeAfterMonths, SettingKeys.IdleTimeoutMinutes, Lms.Infrastructure.Persistence.AuditRetentionRules.YearsKey,
    ];

    public Tenant? Tenant { get; private set; }
    public Dictionary<string, string?> Values { get; } = [];
    public List<string> SsoProviders { get; } = [];
    public bool ScimEnabled { get; private set; }
    public string ScimUrl => urls.Absolute("/scim/v2");
    public SamlIdp? Saml { get; private set; }
    public string TwoFactorMode { get; private set; } = "off";
    public HashSet<string> TwoFactorRoleIds { get; private set; } = [];
    public List<RoleView> AllRoles { get; private set; } = [];
    public string SamlEntityId => urls.Absolute("/Saml2");
    public string SamlAcsUrl => urls.Absolute("/Saml2/Acs");
    public string SamlMetadataUrl => urls.Absolute("/Saml2");
    public string SamlLogoutUrl => urls.Absolute("/Saml2/Logout");
    /// <summary>Token SCIM vừa tạo — chỉ hiện một lần (TempData).</summary>
    [TempData] public string? NewScimToken { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostProfileAsync(string name, string primaryColor, string timeZoneId, bool allowPasswordLogin, bool ssoAutoProvision, string? ssoEmailDomains) =>
        RunAsync(() => tenants.UpdateProfileAsync(CurrentUser.TenantId!.Value, name, primaryColor, timeZoneId, allowPasswordLogin, ssoAutoProvision, ssoEmailDomains, Ct),
            () => RedirectToPage(), "Đã lưu cấu hình.", LoadAsync);



    public Task<IActionResult> OnPostTwoFactorPolicyAsync(string mode, string[]? roleIds) =>
        RunAndRedirectAsync(async () =>
        {
            if (mode is not ("off" or "all" or "roles")) throw new Lms.SharedKernel.Errors.ValidationException("Chế độ không hợp lệ.");
            var chosen = (roleIds ?? []).Where(r => Guid.TryParse(r, out _)).Distinct().ToArray();
            if (mode == "roles" && chosen.Length == 0) throw new Lms.SharedKernel.Errors.ValidationException("Chọn ít nhất một vai trò cần bắt buộc 2FA.");
            await settings.SetAsync(SettingKeys.Require2fa, mode, Ct);
            await settings.SetAsync(SettingKeys.Require2faRoles, string.Join(',', chosen), Ct);
            userCache.InvalidateAll();
        }, "Đã lưu chính sách xác thực 2 lớp. Người dùng chưa bật sẽ được yêu cầu cài đặt ngay ở lần truy cập tiếp theo.", () => RedirectToPage());

    public Task<IActionResult> OnPostSamlSaveAsync(string entityId, string ssoUrl, string certificate, string? sloUrl, bool signRequests) =>
        RunAndRedirectAsync(() => saml.SaveAsync(entityId, ssoUrl, certificate, allowHttp: false, Ct, sloUrl, signRequests), "Đã lưu cấu hình SAML.", () => RedirectToPage());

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
            if (key == Lms.Infrastructure.Persistence.AuditRetentionRules.YearsKey && !string.IsNullOrWhiteSpace(v) && (!int.TryParse(v, out var years) || years < 0 || years > Lms.Infrastructure.Persistence.AuditRetentionRules.MaxYears)) v = "";
            if (key == SettingKeys.IdleTimeoutMinutes && !string.IsNullOrWhiteSpace(v) && (!int.TryParse(v, out var idle) || idle < 5 || idle > 1440)) v = "";
            if (key == SettingKeys.AnonymizeAfterMonths && !string.IsNullOrWhiteSpace(v) && (!int.TryParse(v, out var months) || months < 0 || months > 600)) v = "";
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
        TwoFactorMode = await settings.GetAsync(SettingKeys.Require2fa, Ct) is { Length: > 0 } m ? m : "off";
        TwoFactorRoleIds = ((await settings.GetAsync(SettingKeys.Require2faRoles, Ct)) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        AllRoles = await roles.ListAsync(Ct);
        foreach (var key in EditableKeys) Values[key] = await settings.GetAsync(key, Ct);
        foreach (var n in new[] { AuthSchemes.Microsoft, AuthSchemes.Google })
            if (await schemes.GetSchemeAsync(n) is { } s) SsoProviders.Add(s.DisplayName ?? n);
    }
}
