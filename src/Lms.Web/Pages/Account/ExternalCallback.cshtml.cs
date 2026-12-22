using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Lms.Web.Pages.Account;

public sealed class ExternalCallbackModel(AuthService auth, SamlSettingsService saml) : PageModel
{
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? returnUrl)
    {
        var result = await HttpContext.AuthenticateAsync(AuthSchemes.External);
        await HttpContext.SignOutAsync(AuthSchemes.External);
        if (!result.Succeeded || result.Principal is null) { Error = "Phiên đăng nhập SSO đã hết hạn, vui lòng thử lại."; return Page(); }
        var p = result.Principal;
        var provider = result.Properties?.Items.TryGetValue("provider", out var pv) == true ? pv! : "sso";
        var subject = p.FindFirst("oid")?.Value ?? p.FindFirst("sub")?.Value ?? "";
        var email = p.FindFirst("email")?.Value ?? p.FindFirst("preferred_username")?.Value ?? p.FindFirst("upn")?.Value ?? "";
        var name = p.FindFirst("name")?.Value;
        Guid? tenantId = result.Properties?.Items.TryGetValue("tenant", out var t) == true && Guid.TryParse(t, out var g) ? g : null;
        if (provider == AuthSchemes.Saml)
        {
            // Doanh nghiệp được xác định từ IdP đã ký phản hồi (không tin tham số do trình duyệt gửi)
            var nameId = p.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
            var idp = nameId is null ? null : await saml.FindByEntityIdAsync(nameId.Issuer, HttpContext.RequestAborted);
            if (idp is null) { Error = "Không nhận ra IdP SAML của doanh nghiệp."; return Page(); }
            subject = nameId!.Value;
            email = new[] { System.Security.Claims.ClaimTypes.Email, "email", "mail", "emailAddress", "urn:oid:0.9.2342.19200300.100.1.3" }
                .Select(c => p.FindFirst(c)?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? (subject.Contains('@') ? subject : "");
            name = new[] { System.Security.Claims.ClaimTypes.Name, "displayName", "cn", "name" }.Select(c => p.FindFirst(c)?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            tenantId = idp.TenantId;
        }
        var login = await auth.ExternalSignInAsync(tenantId, provider, subject, email, name, HttpContext.RequestAborted);
        if (!login.Success) { Error = login.Error; return Page(); }
        // SAML: giữ định danh phiên ở IdP trong cookie đăng nhập để đăng xuất đơn (SLO) khi người dùng đăng xuất
        var extra = provider == AuthSchemes.Saml ? LmsClaims.SamlSession(p) : null;
        await HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(login.User!, AuthSchemes.Cookie, extra), new AuthenticationProperties { IsPersistent = true });
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
