using System.Security.Claims;
using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Lms.Web.Infrastructure;

public static class LmsClaims
{
    public const string UserId = "sub";
    public const string TenantId = "tid";
    public const string Stamp = "stamp";
    public const string Name = "name";
    public const string Email = "email";
    /// <summary>Ngôn ngữ ưa thích lúc đăng nhập: dùng để đặt cookie ngôn ngữ khi đăng nhập trên máy mới (xem OnSignedIn).</summary>
    public const string Language = "lang";
    /// <summary>Mã phiên đăng nhập web (org.user_sessions).</summary>
    public const string Session = "sid";

    public static Guid? GetSessionId(this ClaimsPrincipal p) => Guid.TryParse(p.FindFirstValue(Session), out var g) ? g : null;

    /// <summary>extra: claim giữ lại từ đăng nhập ngoài, VD định danh phiên SAML để đăng xuất đơn (giữ nguyên Issuer = Entity ID của IdP).</summary>
    public static ClaimsPrincipal Build(User user, string scheme, IEnumerable<Claim>? extra = null) => new(new ClaimsIdentity(
    [
        new Claim(UserId, user.Id.ToString()), new Claim(TenantId, user.TenantId.ToString()), new Claim(Stamp, user.SecurityStamp),
        new Claim(Name, user.FullName), new Claim(Email, user.Email),
        .. UiLanguages.Normalize(user.PreferredLanguage) is { } lang ? [new Claim(Language, lang)] : Array.Empty<Claim>(),
        .. (extra ?? []).Select(c => new Claim(c.Type, c.Value, c.ValueType, c.Issuer, c.OriginalIssuer)),
    ], scheme, Name, null));

    /// <summary>Claim của thư viện SAML cần cho đăng xuất đơn (NameID + SessionIndex của phiên ở IdP).</summary>
    public static IEnumerable<Claim> SamlSession(ClaimsPrincipal external) =>
        external.Claims.Where(c => c.Type is Sustainsys.Saml2.Saml2ClaimTypes.LogoutNameIdentifier or Sustainsys.Saml2.Saml2ClaimTypes.SessionIndex).ToList();

    public static bool HasSamlSession(this ClaimsPrincipal p) => p.FindFirst(Sustainsys.Saml2.Saml2ClaimTypes.LogoutNameIdentifier) is not null;

    public static Guid? GetUserId(this ClaimsPrincipal p) => Guid.TryParse(p.FindFirstValue(UserId), out var g) ? g : null;
}

/// <summary>[HasPermission(Permissions.CoursesManage)] trên PageModel; .RequirePermission(...) cho API.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute(string permission) : AuthorizeAttribute(PermissionPolicyProvider.Prefix + permission);

[AttributeUsage(AttributeTargets.Class)]
public sealed class PlatformAdminAttribute() : AuthorizeAttribute(PermissionPolicyProvider.Platform);

public sealed class PermissionRequirement(string? permission) : IAuthorizationRequirement
{
    public string? Permission { get; } = permission; // null = quản trị nền tảng
}

public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "perm:";
    public const string Platform = "platform";

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(Prefix, StringComparison.Ordinal))
            return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(policyName[Prefix.Length..])).Build();
        if (policyName == Platform)
            return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(null)).Build();
        return await base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionHandler(IHttpContextAccessor http) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var user = http.HttpContext?.RequestServices.GetService<ICurrentUser>();
        if (user is { IsAuthenticated: true } && (requirement.Permission is null ? user.IsPlatformAdmin : user.HasPermission(requirement.Permission)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class EndpointPermissionExtensions
{
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PermissionPolicyProvider.Prefix + permission);
}

/// <summary>Cache quyền/trạng thái người dùng 2 phút để không truy vấn DB mỗi request.</summary>
public sealed class UserContextCache(IMemoryCache cache, IServiceScopeFactory scopes)
{
    private int _epoch;   // tăng khi đổi chính sách cấp doanh nghiệp (vd. bắt buộc 2FA) để mọi bản cache cũ bị bỏ ngay
    private string Key(Guid id) => $"usrctx:{_epoch}:{id}";

    public async Task<UserSecurityContext?> GetAsync(Guid userId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(userId), out UserSecurityContext? ctx)) return ctx;
        using var scope = scopes.CreateScope();
        ctx = await scope.ServiceProvider.GetRequiredService<AuthService>().GetSecurityContextAsync(userId, ct);
        cache.Set(Key(userId), ctx, TimeSpan.FromMinutes(2));
        return ctx;
    }

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));

    /// <summary>Bỏ toàn bộ cache quyền/chính sách (bản cũ tự hết hạn sau 2 phút).</summary>
    public void InvalidateAll() => Interlocked.Increment(ref _epoch);
}

/// <summary>Trạng thái phiên đăng nhập trong bộ nhớ 30 giây (đăng xuất từ xa có hiệu lực trong ≤ 30 giây, kể cả nhiều máy chủ).</summary>
public sealed class SessionCache(IMemoryCache cache, IServiceScopeFactory scopes)
{
    private static string Key(Guid sid) => $"sess:{sid}";
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public async Task<SessionState?> GetAsync(Guid sid, Guid tenantId, CancellationToken ct)
    {
        if (cache.TryGetValue(Key(sid), out SessionState? s)) return s;
        using var scope = scopes.CreateScope();
        s = await scope.ServiceProvider.GetRequiredService<LoginSessionService>().GetStateAsync(sid, tenantId, ct);
        cache.Set(Key(sid), s, Ttl);
        return s;
    }

    /// <summary>Kiểm tra phiên của request: false = phiên đã kết thúc (bị đăng xuất từ xa, quá thời gian không hoạt động). Ghi lần hoạt động cuối mỗi phút.</summary>
    public async Task<bool> CheckAsync(Guid sid, Guid userId, Guid tenantId, CancellationToken ct)
    {
        var s = await GetAsync(sid, tenantId, ct);
        if (s is null || s.RevokedAt is not null || s.UserId != userId) return false;
        var now = DateTime.UtcNow;
        if (LoginSessionRules.IsIdle(s.LastSeenAt, s.IdleMinutes, now))
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<LoginSessionService>().EndAsync(sid, tenantId, "idle", ct);
            cache.Remove(Key(sid));
            return false;
        }
        if (now - s.LastSeenAt > LoginSessionRules.TouchEvery)
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<LoginSessionService>().TouchAsync(sid, tenantId, now, ct);
            cache.Set(Key(sid), s with { LastSeenAt = now }, Ttl);
        }
        return true;
    }

    public void Invalidate(Guid sid) => cache.Remove(Key(sid));
}

/// <summary>Sau khi xác thực: nạp quyền vào RequestContext; đăng xuất nếu tài khoản bị khoá/đổi mật khẩu/đổi quyền (SecurityStamp).</summary>
public sealed class UserContextMiddleware(RequestDelegate next)
{

    private static readonly string[] ExemptPrefixes = ["/Account", "/language", "/Error", "/health", "/files/logo", "/api/v1/auth", "/lib", "/css", "/js"];
    private static bool TwoFactorExempt(PathString path) => ExemptPrefixes.Any(p => path.StartsWithSegments(p));

    /// <summary>Quản trị cấu hình vẫn vào được trang Cấu hình khi chưa bật 2FA để chỉnh lại chính sách nếu lỡ khoá mình (và cài đặt 2FA cho chính mình).</summary>
    private static bool CanReachSettings(PathString path, UserSecurityContext sec) =>
        path.StartsWithSegments("/Admin/Settings") && sec.Permissions.Contains(Lms.SharedKernel.Security.Permissions.SettingsManage);
    public async Task InvokeAsync(HttpContext http, RequestContext ctx, UserContextCache cache, SessionCache sessions)
    {
        if (http.User.Identity?.IsAuthenticated == true && http.User.GetUserId() is { } userId)
        {
            var sec = await cache.GetAsync(userId, http.RequestAborted);
            var stamp = http.User.FindFirst(LmsClaims.Stamp)?.Value;
            if (sec is not null && sec.SecurityStamp != stamp)
            {
                cache.Invalidate(userId);
                sec = await cache.GetAsync(userId, http.RequestAborted);
            }
            // Phiên web (cookie có mã phiên): bị đăng xuất từ xa hoặc quá thời gian không hoạt động → đăng xuất
            var sessionEnded = sec is not null && http.User.GetSessionId() is { } sid && !await sessions.CheckAsync(sid, userId, sec.TenantId, http.RequestAborted);
            if (sessionEnded || sec is null || !sec.IsActive || !sec.TenantActive || sec.SecurityStamp != stamp || sec.TenantId.ToString() != http.User.FindFirst(LmsClaims.TenantId)?.Value)
            {
                await http.SignOutAsync(AuthSchemes.Cookie);
                http.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
            else if (sec.TwoFactorRequired && !TwoFactorExempt(http.Request.Path) && !CanReachSettings(http.Request.Path, sec))
            {
                // Doanh nghiệp bắt buộc 2FA nhưng người dùng chưa bật: chỉ cho vào trang cài đặt 2FA
                ctx.SetUser(sec);
                if (WebSetup.IsApi(http.Request))
                {
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await http.Response.WriteAsJsonAsync(new { title = "Cần bật xác thực 2 lớp", detail = "Doanh nghiệp yêu cầu bật xác thực 2 lớp. Hãy đăng nhập trên web và bật tại Tài khoản → Bảo mật." });
                }
                else http.Response.Redirect("/Account/Security?required=1");
                return;
            }
            else ctx.SetUser(sec);
        }
        await next(http);
    }
}

/// <summary>Cache quyền truy cập file gói SCORM (một gói có hàng trăm file tĩnh).</summary>
public sealed class ContentAccessCache(IMemoryCache cache)
{
    public bool TryGet(Guid userId, Guid packageId, out bool allowed) => cache.TryGetValue($"pkg:{userId}:{packageId}", out allowed);
    public void Set(Guid userId, Guid packageId, bool allowed) => cache.Set($"pkg:{userId}:{packageId}", allowed, TimeSpan.FromMinutes(10));
}

/// <summary>Đổi giờ theo múi giờ của doanh nghiệp (database lưu UTC).</summary>
public sealed class TenantTime(Lms.Infrastructure.Persistence.LmsDbContext db, ITenantContext tenant)
{
    private TimeZoneInfo? _tz;
    private Tenant? _tenant;

    public Tenant? Tenant => _tenant ??= tenant.TenantId is { } id ? db.Set<Tenant>().FirstOrDefault(t => t.Id == id) : null;

    public TimeZoneInfo Zone
    {
        get
        {
            if (_tz is not null) return _tz;
            try { _tz = TimeZoneInfo.FindSystemTimeZoneById(Tenant?.TimeZoneId ?? "Asia/Ho_Chi_Minh"); }
            catch { _tz = TimeZoneInfo.Utc; }
            return _tz;
        }
    }

    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
    public DateTime? ToLocal(DateTime? utc) => utc is { } u ? ToLocal(u) : null;
    public DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone);
    public DateTime? ToUtc(DateTime? local) => local is { } l ? ToUtc(l) : null;
    /// <summary>Ngày (giờ địa phương) → cuối ngày đó theo UTC — dùng cho hạn hoàn thành.</summary>
    public DateTime EndOfDayUtc(DateTime localDate) => ToUtc(localDate.Date.AddDays(1).AddTicks(-1));

    public string Format(DateTime? utc, string format = "dd/MM/yyyy HH:mm") => utc is { } u ? ToLocal(u).ToString(format) : "—";
    public string Date(DateTime? utc) => Format(utc, "dd/MM/yyyy");
    public string Input(DateTime? utc) => utc is { } u ? ToLocal(u).ToString("yyyy-MM-ddTHH:mm") : "";
    public string InputDate(DateTime? utc) => utc is { } u ? ToLocal(u).ToString("yyyy-MM-dd") : "";
}
