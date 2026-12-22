using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Account;

public sealed class MeModel(Lms.Modules.Engagement.Application.PushPreferenceService pushPrefs, AuthService auth, UserDirectory directory, LmsDbContext db, UserContextCache cache) : LmsPageModel
{
    public UserOrgInfo? Info { get; private set; }
    public IReadOnlySet<string> Perms { get; private set; } = new HashSet<string>();
    public bool TwoFactorEnabled { get; private set; }
    public HashSet<string> PushOff { get; private set; } = [];
    [BindProperty] public List<string> PushOn { get; set; } = [];
    [BindProperty(SupportsGet = true)] public bool Force { get; set; }
    [BindProperty] public string? CurrentPassword { get; set; }
    [BindProperty] public string NewPassword { get; set; } = "";
    [BindProperty] public string ConfirmPassword { get; set; } = "";

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        if (NewPassword != ConfirmPassword)
        {
            ModelState.AddModelError("", "Mật khẩu nhập lại không khớp.");
            await LoadAsync();
            return Page();
        }
        return await RunAsync(async () =>
        {
            await auth.ChangePasswordAsync(UserId, CurrentPassword ?? "", NewPassword, Ct);
            // Đổi mật khẩu → SecurityStamp mới: đăng nhập lại phiên hiện tại, các phiên khác tự đăng xuất
            cache.Invalidate(UserId);
            var user = await db.Set<User>().FirstAsync(u => u.Id == UserId, Ct);
            await HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(user, AuthSchemes.Cookie, LmsClaims.SamlSession(User)), new AuthenticationProperties { IsPersistent = true });
        }, () => RedirectToPage("/Index"), "Đã đổi mật khẩu.", LoadAsync);
    }

    public Task<IActionResult> OnPostPushAsync() =>
        RunAndRedirectAsync(() => pushPrefs.SetEnabledAsync(UserId, PushOn, Ct), "Đã lưu tuỳ chọn thông báo đẩy.", () => RedirectToPage());

    private async Task LoadAsync()
    {
        Info = await directory.GetAsync(UserId, Ct);
        Perms = CurrentUser.Permissions;
        PushOff = await pushPrefs.OptedOutAsync(UserId, Ct);
        TwoFactorEnabled = await db.Set<User>().Where(u => u.Id == UserId).Select(u => u.TwoFactorEnabled).FirstOrDefaultAsync(Ct);
    }
}
