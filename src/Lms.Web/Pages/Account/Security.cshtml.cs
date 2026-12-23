using Lms.Infrastructure.Persistence;
using Lms.Infrastructure.Qr;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Account;

/// <summary>Xác thực 2 lớp của chính mình: bật (quét QR, nhập mã), mã dự phòng, tắt.</summary>
public sealed class SecurityModel(TwoFactorService twoFactor, LmsDbContext db, UserContextCache cache, IConfiguration config,
    LoginSessionService sessions, SessionCache sessionCache) : LmsPageModel
{
    /// <summary>Thiết bị đang đăng nhập web của tài khoản này.</summary>
    public List<SessionView> Sessions { get; private set; } = [];

    public Task<IActionResult> OnPostRevokeSessionAsync(Guid id) =>
        RunAndRedirectAsync(async () => { await sessions.RevokeAsync(UserId, id, Ct); sessionCache.Invalidate(id); }, "Đã đăng xuất thiết bị.", () => RedirectToPage());

    public Task<IActionResult> OnPostRevokeOthersAsync() =>
        RunAndRedirectAsync(async () =>
        {
            foreach (var s in await sessions.ActiveAsync(UserId, User.GetSessionId(), Ct)) sessionCache.Invalidate(s.Id);
            await sessions.RevokeOthersAsync(UserId, User.GetSessionId(), Ct);
        }, "Đã đăng xuất mọi thiết bị khác.", () => RedirectToPage());

    public bool Enabled { get; private set; }
    public bool IsSsoOnly { get; private set; }
    public TwoFactorSetup? Setup { get; private set; }
    public string? QrSvg { get; private set; }
    public int RecoveryLeft { get; private set; }
    /// <summary>Mã dự phòng vừa tạo — chỉ hiện một lần.</summary>
    public List<string>? NewCodes { get; private set; }

    private string Issuer => Time.Tenant?.Name ?? config["App:Name"] ?? "LMS";

    public async Task OnGetAsync() => await LoadAsync(startSetup: false);

    public Task<IActionResult> OnPostStartAsync() => RunAsync(() => LoadAsync(startSetup: true), Page);

    public Task<IActionResult> OnPostEnableAsync(string code) =>
        RunAsync(async () =>
        {
            NewCodes = await twoFactor.EnableAsync(UserId, code, Ct);
            await RefreshSessionAsync();
            await LoadAsync(false);
            Flash = "Đã bật xác thực 2 lớp.";
        }, Page, null, () => LoadAsync(false));

    public Task<IActionResult> OnPostRegenerateAsync(string code) =>
        RunAsync(async () => { NewCodes = await twoFactor.RegenerateRecoveryCodesAsync(UserId, code, Ct); await LoadAsync(false); }, Page, null, () => LoadAsync(false));

    public Task<IActionResult> OnPostDisableAsync(string? password) =>
        RunAsync(async () => { await twoFactor.DisableAsync(UserId, password, Ct); await RefreshSessionAsync(); },
            () => RedirectToPage(), "Đã tắt xác thực 2 lớp.", () => LoadAsync(false));

    private async Task LoadAsync(bool startSetup)
    {
        Sessions = await sessions.ActiveAsync(UserId, User.GetSessionId(), Ct);
        var user = await db.Set<User>().AsNoTracking().FirstAsync(u => u.Id == UserId, Ct);
        Enabled = user.TwoFactorEnabled;
        IsSsoOnly = user.PasswordHash is null;
        if (Enabled) { RecoveryLeft = await twoFactor.RecoveryCodesLeftAsync(UserId, Ct); return; }
        Setup = startSetup ? await twoFactor.BeginSetupAsync(UserId, Issuer, Ct) : await twoFactor.PendingSetupAsync(UserId, Issuer, Ct);
        if (Setup is not null) QrSvg = QrCodes.Svg(Setup.ProvisioningUri, 200);
    }

    /// <summary>Bật/tắt 2FA đổi SecurityStamp (đăng xuất phiên khác) → đăng nhập lại phiên hiện tại.</summary>
    private async Task RefreshSessionAsync()
    {
        cache.Invalidate(UserId);
        var user = await db.Set<User>().AsNoTracking().FirstAsync(u => u.Id == UserId, Ct);
        await HttpContext.SignInAsync(AuthSchemes.Cookie, LmsClaims.Build(user, AuthSchemes.Cookie, LmsClaims.SamlSession(User)), new AuthenticationProperties { IsPersistent = true });
    }
}
