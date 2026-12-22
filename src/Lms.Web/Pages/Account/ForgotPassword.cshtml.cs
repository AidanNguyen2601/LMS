using System.ComponentModel.DataAnnotations;
using Lms.Infrastructure.Context;
using Lms.Modules.Engagement.Application;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Web.Pages.Account;

/// <summary>Quên mật khẩu: gửi link đặt lại (hạn 30 phút) tới email. Luôn hiện cùng thông báo để không lộ email nào có tài khoản.</summary>
[EnableRateLimiting("login")]
public sealed class ForgotPasswordModel(AuthService auth, PasswordResetTokens tokens, IEmailSender email, IAppUrls urls, RequestContext context,
    EmailComposer composer, ILogger<ForgotPasswordModel> logger) : PageModel
{
    [BindProperty, Display(Name = "Mã doanh nghiệp")] public string? TenantCode { get; set; }
    [BindProperty, Display(Name = "Email")] public string Email { get; set; } = "";
    public Tenant? HostTenant { get; private set; }
    public bool Sent { get; private set; }
    public bool EmailEnabled => email.IsConfigured;

    public async Task OnGetAsync(string? tenant)
    {
        HostTenant = await auth.FindTenantByHostAsync(Request.Host.Host, HttpContext.RequestAborted);
        TenantCode = tenant ?? Request.Cookies["lms.tenant"];
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var ct = HttpContext.RequestAborted;
        HostTenant = await auth.FindTenantByHostAsync(Request.Host.Host, ct);
        if (!EmailEnabled) return Page();
        var t = HostTenant ?? await auth.FindTenantByCodeAsync(TenantCode, ct);
        if (t is null) { ModelState.AddModelError("", "Mã doanh nghiệp không đúng."); return Page(); }
        if (await auth.FindUserForPasswordResetAsync(t, Email, ct) is { } user)
        {
            try
            {
                // Request chưa đăng nhập: đặt tenant cho request này để dùng mẫu email + thương hiệu của doanh nghiệp
                context.SetTenant(t.Id);
                var link = urls.Absolute($"/Account/ResetPassword?token={Uri.EscapeDataString(tokens.Create(user))}");
                var minutes = PasswordResetTokens.Lifetime.TotalMinutes.ToString("0");
                var content = await composer.ComposeAsync(EmailKinds.PasswordReset, user.FullName, "Đặt lại mật khẩu",
                    $"Bạn (hoặc ai đó) vừa yêu cầu đặt lại mật khẩu tài khoản {user.Email}. Bấm nút bên dưới trong vòng {minutes} phút để đặt mật khẩu mới.\n\n" +
                    "Nếu không phải bạn yêu cầu, hãy bỏ qua email này — mật khẩu hiện tại vẫn giữ nguyên.", link,
                    new Dictionary<string, string?> { ["Email"] = user.Email, ["ThoiHan"] = minutes }, ct, user.PreferredLanguage);
                await email.SendAsync(user.Email, content.Subject, content.Html, ct);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Gửi email đặt lại mật khẩu cho {UserId} thất bại", user.Id); }
        }
        Sent = true;
        return Page();
    }
}
