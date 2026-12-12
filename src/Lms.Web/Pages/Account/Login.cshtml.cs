using System.ComponentModel.DataAnnotations;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Web.Pages.Account;

[EnableRateLimiting("login")]
public sealed class LoginModel(AuthService auth, SamlSettingsService saml, IAuthenticationSchemeProvider schemes, Microsoft.Extensions.Options.IOptionsMonitor<Sustainsys.Saml2.AspNetCore2.Saml2Options> samlOptions) : PageModel
{
    private const string TenantCookie = "lms.tenant";

    [BindProperty, Display(Name = "Mã doanh nghiệp")] public string? TenantCode { get; set; }
    [BindProperty, Display(Name = "Email")] public string Email { get; set; } = "";
    [BindProperty, Display(Name = "Mật khẩu")] public string Password { get; set; } = "";
    [BindProperty, Display(Name = "Ghi nhớ đăng nhập")] public bool Remember { get; set; } = true;
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public Tenant? HostTenant { get; private set; }
    public List<AuthenticationScheme> Providers { get; } = [];

    public async Task OnGetAsync(string? tenant, string? samlError)
    {
        await LoadAsync();
        TenantCode = tenant ?? Request.Cookies[TenantCookie];
        if (samlError is not null) ModelState.AddModelError("", "Đăng nhập SAML không thành công: phản hồi từ hệ thống đăng nhập của doanh nghiệp không hợp lệ hoặc đã hết hạn. Hãy thử lại; nếu vẫn lỗi, liên hệ quản trị viên để kiểm tra cấu hình SAML.");
    }

    public async Task<IActionResult> OnPostPasswordAsync()
    {
        await LoadAsync();
        var t = HostTenant ?? await auth.FindTenantByCodeAsync(TenantCode, HttpContext.RequestAborted);
        if (t is null) { ModelState.AddModelError("", "Mã doanh nghiệp không đúng."); return Page(); }
        var result = await auth.PasswordSignInAsync(t, Email, Password, HttpContext.RequestAborted);
        if (!result.Success && !result.RequiresTwoFactor) { ModelState.AddModelError("", result.Error!); return Page(); }
        Response.Cookies.Append(TenantCookie, t.Code, new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), HttpOnly = true, SameSite = SameSiteMode.Lax });
        if (result.RequiresTwoFactor)
        {
            // Bước 2: lưu tạm (5 phút) ai đang đăng nhập, chuyển sang trang nhập mã
            var pending = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [
                new System.Security.Claims.Claim(LmsClaims.UserId, result.User!.Id.ToString()), new System.Security.Claims.Claim("remember", Remember ? "1" : "0"),
            ], AuthSchemes.TwoFactor));
            await HttpContext.SignInAsync(AuthSchemes.TwoFactor, pending);
            return RedirectToPage("/Account/TwoFactor", new { returnUrl = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/" });
        }
        await SignInAsync(result.User!, Remember);
        if (result.User!.MustChangePassword) return RedirectToPage("/Account/Me", new { force = true });
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
    }

    public async Task<IActionResult> OnPostExternalAsync(string provider)
    {
        await LoadAsync();
        if (Providers.All(p => p.Name != provider)) return BadRequest();
        var t = HostTenant ?? (string.IsNullOrWhiteSpace(TenantCode) ? null : await auth.FindTenantByCodeAsync(TenantCode, HttpContext.RequestAborted));
        var props = new AuthenticationProperties
        {
            RedirectUri = Url.Page("/Account/ExternalCallback", new { returnUrl = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/" }),
        };
        if (t is not null) props.Items["tenant"] = t.Id.ToString();
        props.Items["provider"] = provider;
        if (provider == AuthSchemes.Saml)
        {
            // SAML: IdP của từng doanh nghiệp — cần biết doanh nghiệp để chọn đúng IdP
            if (t is null) { ModelState.AddModelError("", "Nhập mã doanh nghiệp rồi chọn đăng nhập SAML."); return Page(); }
            var idp = await saml.GetForTenantAsync(t.Id, HttpContext.RequestAborted);
            if (idp is null) { ModelState.AddModelError("", "Doanh nghiệp chưa bật đăng nhập SAML."); return Page(); }
            SamlBridge.Ensure(samlOptions.Get(AuthSchemes.Saml), idp);
            props.Items["idp"] = idp.EntityId;
        }
        return Challenge(props, provider);
    }

    private async Task LoadAsync()
    {
        HostTenant = await auth.FindTenantByHostAsync(Request.Host.Host, HttpContext.RequestAborted);
        foreach (var name in new[] { AuthSchemes.Microsoft, AuthSchemes.Google, AuthSchemes.Saml })
            if (await schemes.GetSchemeAsync(name) is { } s) Providers.Add(s);
    }

    private Task SignInAsync(User user, bool persistent) =>
        HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(user, AuthSchemes.Cookie), new AuthenticationProperties { IsPersistent = persistent });
}
