using System.Security.Claims;
using System.Threading.RateLimiting;
using Lms.Infrastructure.Persistence;
using Lms.SharedKernel.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Sustainsys.Saml2;
using Sustainsys.Saml2.AspNetCore2;
using System.Security.Cryptography.X509Certificates;
using Lms.Modules.Organization.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Lms.Web.Infrastructure;

public static class AuthSchemes
{
    public const string Smart = "lms";            // tự chọn Cookie hay Bearer theo request
    public const string Cookie = "lms.cookie";    // giao diện web
    public const string Bearer = "lms.bearer";    // app mobile / tích hợp (/api/v1/auth/token)
    public const string External = "lms.external"; // cookie tạm khi đăng nhập SSO
    public const string TwoFactor = "lms.2fa";    // cookie tạm giữa bước mật khẩu và bước nhập mã 2FA
    public const string Microsoft = "microsoft";
    public const string Google = "google";
    public const string Saml = "saml2";
}

public static class WebSetup
{
    public static IServiceCollection AddLmsWeb(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        services.AddScoped<TenantTime>();
        services.AddSingleton<UserContextCache>();
        services.AddSingleton<SessionCache>();
        services.AddSingleton<ContentAccessCache>();
        services.AddSingleton<PasswordResetTokens>();
        services.AddScoped<ReportExports>();

        // Khoá mã hoá cookie lưu trên volume → build lại container không bị đăng xuất
        var keysPath = config["DataProtection:KeysPath"] is { Length: > 0 } k ? k : "data/keys";
        services.AddDataProtection().SetApplicationName("EnterpriseLms")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.IsPathRooted(keysPath) ? keysPath : Path.Combine(env.ContentRootPath, keysPath)));

        var auth = services.AddAuthentication(o =>
            {
                o.DefaultScheme = AuthSchemes.Smart;
                o.DefaultChallengeScheme = AuthSchemes.Smart;
            })
            .AddPolicyScheme(AuthSchemes.Smart, "Cookie hoặc Bearer", o => o.ForwardDefaultSelector = ctx =>
                ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? AuthSchemes.Bearer : AuthSchemes.Cookie)
            .AddCookie(AuthSchemes.Cookie, o =>
            {
                o.Cookie.Name = "lms.auth";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.LoginPath = "/Account/Login";
                o.LogoutPath = "/Account/Logout";
                o.AccessDeniedPath = "/Account/AccessDenied";
                o.ExpireTimeSpan = TimeSpan.FromHours(10);
                o.SlidingExpiration = true;
                o.Events.OnRedirectToLogin = ctx => ApiAware(ctx, StatusCodes.Status401Unauthorized);
                o.Events.OnRedirectToAccessDenied = ctx => ApiAware(ctx, StatusCodes.Status403Forbidden);
                // Mỗi lần đăng nhập web một phiên (org.user_sessions); đăng nhập lại trong cùng phiên (VD đổi hồ sơ) giữ mã phiên cũ
                o.Events.OnSigningIn = async ctx =>
                {
                    if (ctx.Principal?.Identity is not ClaimsIdentity id || id.FindFirst(LmsClaims.Session) is not null) return;
                    if (!Guid.TryParse(id.FindFirst(LmsClaims.UserId)?.Value, out var uid) || !Guid.TryParse(id.FindFirst(LmsClaims.TenantId)?.Value, out var tid)) return;
                    var http = ctx.HttpContext;
                    var sid = http.User.GetUserId() == uid && http.User.GetSessionId() is { } existing ? existing
                        : await http.RequestServices.GetRequiredService<LoginSessionService>().StartAsync(tid, uid, http.Connection.RemoteIpAddress?.ToString(),
                            http.Request.Headers.UserAgent.ToString(), http.RequestAborted);
                    id.AddClaim(new Claim(LmsClaims.Session, sid.ToString()));
                };
                // Đăng nhập (mật khẩu, 2FA, SSO, SAML): áp ngôn ngữ ưa thích đã lưu của người dùng cho trình duyệt này
                o.Events.OnSignedIn = ctx =>
                {
                    if (ctx.Principal?.FindFirst(LmsClaims.Language)?.Value is { } lang) LocalizationSetup.SetCookie(ctx.HttpContext, lang);
                    return Task.CompletedTask;
                };
            })
            .AddBearerToken(AuthSchemes.Bearer, o =>
            {
                o.BearerTokenExpiration = TimeSpan.FromHours(1);
                o.RefreshTokenExpiration = TimeSpan.FromDays(14);
            })
            .AddCookie(AuthSchemes.TwoFactor, o =>
            {
                o.Cookie.Name = "lms.2fa";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                o.SlidingExpiration = false;
            })
            .AddCookie(AuthSchemes.External, o =>
            {
                o.Cookie.Name = "lms.external";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            });

        // SSO: Microsoft Entra ID (Azure AD) và Google qua OpenID Connect — bật khi có ClientId
        if (config["Sso:Microsoft:ClientId"] is { Length: > 0 } msId)
            auth.AddOpenIdConnect(AuthSchemes.Microsoft, "Microsoft", o =>
            {
                o.SignInScheme = AuthSchemes.External;
                o.Authority = config["Sso:Microsoft:Authority"] is { Length: > 0 } a ? a : "https://login.microsoftonline.com/organizations/v2.0";
                o.ClientId = msId;
                o.RequireHttpsMetadata = !string.Equals(config["Sso:RequireHttpsMetadata"], "false", StringComparison.OrdinalIgnoreCase);   // chỉ tắt khi thử với IdP giả trong môi trường phát triển
                o.ClientSecret = config["Sso:Microsoft:ClientSecret"];
                o.ResponseType = "code";
                o.CallbackPath = "/signin-microsoft";
                o.Scope.Add("email");
                o.Scope.Add("profile");
                o.MapInboundClaims = false;
                // Ứng dụng multi-tenant (organizations): issuer thay đổi theo tenant Entra → kiểm tra tên miền email ở AuthService
                o.TokenValidationParameters.ValidateIssuer = false;
            });
        if (config["Sso:Google:ClientId"] is { Length: > 0 } gId)
            auth.AddOpenIdConnect(AuthSchemes.Google, "Google", o =>
            {
                o.SignInScheme = AuthSchemes.External;
                o.Authority = "https://accounts.google.com";
                o.ClientId = gId;
                o.RequireHttpsMetadata = !string.Equals(config["Sso:RequireHttpsMetadata"], "false", StringComparison.OrdinalIgnoreCase);
                o.ClientSecret = config["Sso:Google:ClientSecret"];
                o.ResponseType = "code";
                o.CallbackPath = "/signin-google";
                o.Scope.Add("email");
                o.Scope.Add("profile");
                o.MapInboundClaims = false;
            });


        // SSO SAML 2.0 (Okta, ADFS, Keycloak...): mỗi doanh nghiệp tự khai báo IdP trong Cài đặt; hệ thống nhận ra doanh nghiệp theo Entity ID của IdP
        var appBase = (config["App:BaseUrl"] is { Length: > 0 } ab ? ab : "http://127.0.0.1:8090").TrimEnd('/');
        auth.AddSaml2(AuthSchemes.Saml, "SSO doanh nghiệp (SAML)", o =>
        {
            o.SignInScheme = AuthSchemes.External;
            o.SPOptions.EntityId = new Sustainsys.Saml2.Metadata.EntityId(appBase + "/Saml2");
            o.SPOptions.ReturnUrl = new Uri(appBase + "/Account/ExternalCallback");
            o.SPOptions.ValidateCertificates = false;   // chứng chỉ IdP thường tự ký; tin cậy theo chứng chỉ do admin dán vào, không theo chuỗi CA
            if (config["Sso:Saml:MinSigningAlgorithm"] is { Length: > 0 } minAlg)   // mặc định thư viện từ chối chữ ký yếu hơn RSA-SHA256
                o.SPOptions.MinIncomingSigningAlgorithm = minAlg.Equals("sha1", StringComparison.OrdinalIgnoreCase) ? "http://www.w3.org/2000/09/xmldsig#rsa-sha1" : minAlg;
            o.Notifications.GetIdentityProvider = (entityId, _, opts) => SamlBridge.Resolve(entityId.Id, opts.SPOptions);
            // Ký AuthnRequest khi IdP của doanh nghiệp yêu cầu (tuỳ chọn trong Cấu hình → SAML); lệnh đăng xuất từ IdP xoá phiên đăng nhập của LMS
            o.SPOptions.AuthenticateRequestSigningBehavior = Sustainsys.Saml2.Configuration.SigningBehavior.IfIdpWantAuthnRequestsSigned;
            o.SignOutScheme = AuthSchemes.Cookie;
        });
        services.AddOptions<Sustainsys.Saml2.AspNetCore2.Saml2Options>(AuthSchemes.Saml)
            .PostConfigure<Lms.SharedKernel.Abstractions.IFileStorage, Lms.SharedKernel.Abstractions.ISecretProtector, ILoggerFactory>((o, storage, protector, logs) =>
            {
                if (o.SPOptions.ServiceCertificates.Count > 0) return;
                o.SPOptions.ServiceCertificates.Add(new Sustainsys.Saml2.ServiceCertificate
                {
                    Certificate = SamlServiceCertificate.LoadOrCreate(storage, protector, config, logs.CreateLogger("Saml")),
                    Use = Sustainsys.Saml2.CertificateUse.Signing,
                });
            });

        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddAuthorization();

        services.AddRazorPages(o =>
        {
            o.Conventions.AuthorizeFolder("/");
            foreach (var page in new[] { "/Account/Login", "/Account/ExternalCallback", "/Account/ForgotPassword", "/Account/ResetPassword", "/Account/TwoFactor", "/Account/AccessDenied", "/Verify", "/Error" })
                o.Conventions.AllowAnonymousToPage(page);
        });
        services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // SCIM: IdP đồng bộ hàng loạt nên cho phép nhiều hơn đăng nhập
            o.AddPolicy("scim", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
            // Đăng nhập: mặc định 10 lần/phút mỗi IP (chống dò mật khẩu). RateLimits:LoginPerMinute chỉ nâng khi kiểm thử tải (tất cả người dùng ảo cùng một IP)
            var loginPerMinute = int.TryParse(config["RateLimits:LoginPerMinute"], out var lpm) && lpm > 0 ? lpm : 10;
            o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = loginPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024);
        services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = 2L * 1024 * 1024 * 1024);
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
        services.AddProblemDetails();
        services.AddOpenApi();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
        return services;
    }

    private static Task ApiAware(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> ctx, int status)
    {
        if (IsApi(ctx.Request)) { ctx.Response.StatusCode = status; return Task.CompletedTask; }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    }

    public static bool IsApi(HttpRequest r) => r.Path.StartsWithSegments("/api") || r.Path.StartsWithSegments("/xapi");

    public static WebApplication UseLmsPipeline(this WebApplication app)
    {
        SamlBridge.Services = app.Services;
        app.UseForwardedHeaders();
        // Ghi log request đặt NGOÀI bộ xử lý lỗi: ghi đúng mã trả về (400 cho lỗi nghiệp vụ, không phải 500)
        app.UseLmsRequestLogging();
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = HandleErrorAsync,
            // Lỗi nghiệp vụ (ValidationException, NotFound...) là chuyện bình thường: không ghi log lỗi kèm stack trace
            SuppressDiagnosticsCallback = c => c.Exception is AppException,
        });
        if (!app.Environment.IsDevelopment()) app.UseHsts();
        app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseStaticFiles();
        app.UseLmsLocalization();
        app.UseRouting();
        app.UseRateLimiter();
        // SAML: phản hồi sai chữ ký/hết hạn/IdP lạ làm thư viện ném lỗi → quay về trang đăng nhập với thông báo thân thiện (chi tiết chỉ ghi log)
        app.Use(async (ctx, next) =>
        {
            if (!ctx.Request.Path.StartsWithSegments("/Saml2/Acs") && !ctx.Request.Path.StartsWithSegments("/Saml2/Logout")) { await next(ctx); return; }
            try { await next(ctx); }
            catch (Exception ex) when (!ctx.Response.HasStarted)
            {
                app.Logger.LogWarning(ex, "Phản hồi SAML bị từ chối");
                ctx.Response.Redirect("/Account/Login?samlError=1");
            }
        });
        // SAML Single Logout từ IdP: thư viện xử lý /Saml2/Logout trước khi cookie đăng nhập được đọc → nạp phiên LMS trước để
        // thư viện đối chiếu SessionIndex của phiên với lệnh đăng xuất (không khớp thì từ chối) rồi xoá cookie
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/Saml2/Logout"))
            {
                var session = await ctx.AuthenticateAsync(AuthSchemes.Cookie);
                if (session.Succeeded && session.Principal is not null) ctx.User = session.Principal;
            }
            await next(ctx);
        });
        app.UseAuthentication();
        app.UseMiddleware<UserContextMiddleware>();
        app.UseAuthorization();
        app.MapHealthChecks("/health");
        app.MapOpenApi();
        return app;
    }

    /// <summary>Lỗi nghiệp vụ → ProblemDetails (API) hoặc trang lỗi (giao diện).</summary>
    private static async Task HandleErrorAsync(HttpContext ctx)
    {
        var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
        // Bộ xử lý lỗi chạy ngoài middleware ngôn ngữ: lấy lại ngôn ngữ đã chọn cho request để dịch thông báo
        if (ctx.Features.Get<Microsoft.AspNetCore.Localization.IRequestCultureFeature>()?.RequestCulture is { } rc)
        {
            System.Globalization.CultureInfo.CurrentCulture = rc.Culture;
            System.Globalization.CultureInfo.CurrentUICulture = rc.UICulture;
        }
        var (status, title) = ex switch
        {
            NotFoundException => (404, ex.Message),
            ForbiddenException => (403, ex.Message),
            ConflictException => (409, ex.Message),
            ValidationException => (400, ex.Message),
            AppException => (400, ex.Message),
            _ => (500, "Đã có lỗi xảy ra. Vui lòng thử lại hoặc liên hệ quản trị viên."),
        };
        ctx.Response.StatusCode = status;
        if (IsApi(ctx.Request))
        {
            // Lỗi API theo ngôn ngữ request (web: nút VI/EN; app mobile: Accept-Language)
            var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = status, Title = Loc.Text(title) };
            if (ex is ValidationException v) problem.Extensions["errors"] = v.Errors.ToDictionary(e => e.Key, e => e.Value.Select(Loc.Text).ToArray());
            await ctx.Response.WriteAsJsonAsync(problem);
            return;
        }
        ctx.Response.Redirect($"/Error?code={status}&message={Uri.EscapeDataString(title)}");
    }
}

/// <summary>Header bảo mật cơ bản. frame-ancestors 'self' để trình phát SCORM (iframe cùng origin) chạy được.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "SAMEORIGIN";
        h["Referrer-Policy"] = "strict-origin-when-cross-origin";
        // Camera chỉ mở cho trang làm bài thi (đề có chụp ảnh giám sát); mọi trang khác chặn
        h["Permissions-Policy"] = ctx.Request.Path.StartsWithSegments("/Learn/Exam") ? "camera=(self), microphone=(), geolocation=()" : "camera=(), microphone=(), geolocation=()";
        if (!ctx.Request.Path.StartsWithSegments("/content"))
            h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data: https:; media-src 'self' blob: https:; worker-src 'self' blob:; frame-src 'self' https:; " +
                                           "script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; font-src 'self'; frame-ancestors 'self'; form-action 'self' https:";
        return next(ctx);
    }
}

public sealed class DatabaseHealthCheck(LmsDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Không kết nối được PostgreSQL");
}

/// <summary>Cầu nối cho thư viện SAML (gọi đồng bộ) tra cứu IdP của doanh nghiệp trong database.</summary>
public static class SamlBridge
{
    public static IServiceProvider? Services { get; set; }

    private static IdentityProvider Build(SamlIdp idp, Sustainsys.Saml2.Configuration.SPOptions sp)
    {
        var p = new IdentityProvider(new Sustainsys.Saml2.Metadata.EntityId(idp.EntityId), sp)
        {
            SingleSignOnServiceUrl = new Uri(idp.SsoUrl),
            Binding = Sustainsys.Saml2.WebSso.Saml2BindingType.HttpRedirect,
            AllowUnsolicitedAuthnResponse = false,
            WantAuthnRequestsSigned = idp.SignRequests,
            // Đăng xuất đơn (SLO): chỉ khi doanh nghiệp khai Single Logout URL của IdP
            SingleLogoutServiceUrl = idp.SloUrl is { } slo ? new Uri(slo) : null,
            SingleLogoutServiceBinding = Sustainsys.Saml2.WebSso.Saml2BindingType.HttpRedirect,
            DisableOutboundLogoutRequests = idp.SloUrl is null,
        };
        p.SigningKeys.AddConfiguredKey(X509CertificateLoader.LoadCertificate(Convert.FromBase64String(idp.CertificateBase64)));
        return p;
    }

    public static IdentityProvider? Resolve(string entityId, Sustainsys.Saml2.Configuration.SPOptions sp)
    {
        if (Services is null) return null;
        using var scope = Services.CreateScope();
        var idp = scope.ServiceProvider.GetRequiredService<SamlSettingsService>().FindByEntityIdAsync(entityId).GetAwaiter().GetResult();
        if (idp is null) return null;
        return Build(idp, sp);
    }

    /// <summary>Đăng ký IdP vào tuỳ chọn SAML trước khi chuyển hướng đăng nhập (thư viện chỉ tìm IdP trong danh sách này lúc gửi AuthnRequest). Thay thế bản cũ nếu cấu hình đã đổi.</summary>
    public static void Ensure(Sustainsys.Saml2.AspNetCore2.Saml2Options options, SamlIdp idp)
    {
        var id = new Sustainsys.Saml2.Metadata.EntityId(idp.EntityId);
        lock (options.IdentityProviders)
        {
            if (options.IdentityProviders.TryGetValue(id, out _)) options.IdentityProviders.Remove(id);
            options.IdentityProviders.Add(Build(idp, options.SPOptions));
        }
    }
}
