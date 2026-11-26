using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Lms.Web.Pages.Account;

public sealed class ExternalCallbackModel(AuthService auth) : PageModel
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
        var login = await auth.ExternalSignInAsync(tenantId, provider, subject, email, name, HttpContext.RequestAborted);
        if (!login.Success) { Error = login.Error; return Page(); }
        await HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(login.User!, AuthSchemes.Cookie), new AuthenticationProperties { IsPersistent = true });
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }
}
