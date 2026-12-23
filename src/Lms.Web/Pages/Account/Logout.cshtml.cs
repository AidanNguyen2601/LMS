using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Lms.Web.Pages.Account;

public sealed class LogoutModel(SamlSettingsService saml, IOptionsMonitor<Sustainsys.Saml2.AspNetCore2.Saml2Options> samlOptions, ILogger<LogoutModel> logger,
    LoginSessionService sessions, SessionCache sessionCache) : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Index");

    public async Task<IActionResult> OnPostAsync()
    {
        var samlSession = User.HasSamlSession();
        var tenantId = Guid.TryParse(User.FindFirst(LmsClaims.TenantId)?.Value, out var t) ? t : (Guid?)null;
        if (User.GetSessionId() is { } sid && tenantId is { } st)
        {
            await sessions.EndAsync(sid, st, "logout", HttpContext.RequestAborted);
            sessionCache.Invalidate(sid);
        }
        await HttpContext.SignOutAsync(AuthSchemes.Cookie);
        // Đăng nhập qua SAML và IdP có Single Logout: đăng xuất luôn ở IdP (IdP chuyển về /Saml2/Logout rồi về trang đăng nhập)
        if (samlSession && tenantId is { } tid && await saml.GetForTenantAsync(tid, HttpContext.RequestAborted) is { SloUrl: not null } idp)
        {
            try
            {
                SamlBridge.Ensure(samlOptions.Get(AuthSchemes.Saml), idp);
                return SignOut(new AuthenticationProperties { RedirectUri = "/Account/Login" }, AuthSchemes.Saml);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Không gửi được lệnh đăng xuất SAML tới IdP"); }
        }
        return RedirectToPage("/Account/Login");
    }
}
