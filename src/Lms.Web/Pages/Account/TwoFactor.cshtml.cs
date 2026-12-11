using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Web.Pages.Account;

/// <summary>Bước 2 khi đăng nhập: nhập mã 6 số từ ứng dụng xác thực hoặc mã dự phòng. Cookie tạm "lms.2fa" hết hạn sau 5 phút.</summary>
[EnableRateLimiting("login")]
public sealed class TwoFactorModel(TwoFactorService twoFactor) : PageModel
{
    [BindProperty] public string Code { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync() =>
        await PendingUserAsync() is null ? RedirectToPage("/Account/Login") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        var pending = await HttpContext.AuthenticateAsync(AuthSchemes.TwoFactor);
        if (pending.Principal?.GetUserId() is not { } userId) return RedirectToPage("/Account/Login");
        var result = await twoFactor.VerifyLoginAsync(userId, Code, HttpContext.RequestAborted);
        if (!result.Success) { ModelState.AddModelError("", result.Error!); return Page(); }
        var remember = pending.Principal.FindFirst("remember")?.Value == "1";
        await HttpContext.SignOutAsync(AuthSchemes.TwoFactor);
        await HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(result.User!, AuthSchemes.Cookie), new AuthenticationProperties { IsPersistent = remember });
        if (result.User!.MustChangePassword) return RedirectToPage("/Account/Me", new { force = true });
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
    }

    private async Task<Guid?> PendingUserAsync() => (await HttpContext.AuthenticateAsync(AuthSchemes.TwoFactor)).Principal?.GetUserId();
}
