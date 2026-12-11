using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Errors;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Web.Pages.Account;

/// <summary>Đặt mật khẩu mới từ link trong email (token có hạn, dùng một lần).</summary>
[EnableRateLimiting("login")]
public sealed class ResetPasswordModel(AuthService auth, PasswordResetTokens tokens, UserContextCache cache) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Token { get; set; }
    [BindProperty] public string NewPassword { get; set; } = "";
    [BindProperty] public string ConfirmPassword { get; set; } = "";
    public bool Valid { get; private set; }
    public bool Done { get; private set; }
    public string? TenantCode { get; private set; }

    public void OnGet() => Valid = tokens.Read(Token) is not null;

    public async Task<IActionResult> OnPostAsync()
    {
        var payload = tokens.Read(Token);
        Valid = payload is not null;
        if (payload is null) return Page();
        if (NewPassword != ConfirmPassword) { ModelState.AddModelError("", "Mật khẩu nhập lại không khớp."); return Page(); }
        try
        {
            var user = await auth.ResetPasswordAsync(payload.TenantId, payload.UserId, payload.SecurityStamp, NewPassword, HttpContext.RequestAborted);
            cache.Invalidate(user.Id);
            TenantCode = (await auth.GetTenantAsync(user.TenantId, HttpContext.RequestAborted))?.Code;
            Done = true;
        }
        catch (AppException ex)
        {
            ModelState.AddModelError("", ex.Message);
        }
        return Page();
    }
}
