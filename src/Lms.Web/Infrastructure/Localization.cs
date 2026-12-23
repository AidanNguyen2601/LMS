using System.Globalization;
using System.Text;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Đa ngôn ngữ: giao diện gốc là tiếng Việt; chọn English (cookie lms.lang) thì HTML đã dựng được dịch theo từ điển resx
/// (khớp nguyên văn từng đoạn chữ tĩnh — dữ liệu người dùng không bị đụng tới). Mã mới có thể gọi Loc.T("câu tiếng Việt") trực tiếp.
/// File xuất theo ngôn ngữ người tải (Loc.Lookup); email, push, chứng chỉ PDF theo ngôn ngữ ưa thích của người nhận (IUiTranslator, User.PreferredLanguage).
/// Chưa dịch: nội dung khoá học (dữ liệu người dùng), mẫu email doanh nghiệp tự viết.
/// </summary>
public static class Loc
{
    private static IStringLocalizer? _localizer;
    public static void Init(IStringLocalizerFactory factory) => _localizer = factory.Create(typeof(SharedResource));

    /// <summary>Bản dịch theo ngôn ngữ của request hiện tại; chưa có bản dịch thì trả về chính câu gốc. args dùng như string.Format.</summary>
    public static string T(string vietnamese, params object[] args)
    {
        var s = Lookup(vietnamese) ?? vietnamese;
        return args.Length == 0 ? s : string.Format(CultureInfo.CurrentCulture, s, args);
    }

    private static TranslationPatterns? _patterns;
    private static readonly object PatternLock = new();

    /// <summary>Tra cứu nguyên văn trước, rồi tới mẫu có chỗ trống ({0}, {s0}).</summary>
    public static string? Lookup(string vietnamese)
    {
        if (_localizer is null || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi") return null;
        if (LookupExact(vietnamese) is { } hit) return hit;
        // Biến thể hoa/thường chữ cái đầu ("chưa bật" ↔ "Chưa bật"): resx không phân biệt hai khoá chỉ khác hoa/thường nên dùng một mục cho cả hai
        if (vietnamese.Length > 0 && char.IsLetter(vietnamese[0]))
        {
            var flipped = (char.IsUpper(vietnamese[0]) ? char.ToLowerInvariant(vietnamese[0]) : char.ToUpperInvariant(vietnamese[0])) + vietnamese[1..];
            if (LookupExact(flipped) is { Length: > 0 } alt)
                return (char.IsUpper(vietnamese[0]) ? char.ToUpperInvariant(alt[0]) : char.ToLowerInvariant(alt[0])) + alt[1..];
        }
        return null;
    }

    private static string? LookupExact(string vietnamese)
    {
        var r = _localizer![vietnamese];
        if (!r.ResourceNotFound) return r.Value;
        if (_patterns is null)
            lock (PatternLock)
                _patterns ??= TranslationPatterns.Build(_localizer.GetAllStrings(true).Select(x => KeyValuePair.Create(x.Name, x.Value)));
        return _patterns.Match(vietnamese);
    }

    public static bool IsEnglish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";

    /// <summary>Dịch văn bản thuần theo ngôn ngữ request (API JSON, thông báo nhiều dòng): từng dòng khớp nguyên văn hoặc mẫu; tiếng Việt giữ nguyên.</summary>
    public static string Text(string? text) =>
        !IsEnglish || string.IsNullOrEmpty(text) ? text ?? "" : string.Join("\n", text.Split('\n').Select(l => HtmlTranslator.Plain(l, Lookup)));
}

/// <summary>Dịch theo ngôn ngữ người nhận (email, push, file gửi kèm) bằng cùng từ điển resx với giao diện.</summary>
public sealed class ResxUiTranslator : IUiTranslator
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en");

    public Func<string, string?> LookupFor(string? language) => UiLanguages.IsEnglish(language) ? LookupEnglish : _ => null;

    private static string? LookupEnglish(string vietnamese)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = En;
        try { return Loc.Lookup(vietnamese); }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}

/// <summary>Request API dùng Bearer token (app mobile): chọn ngôn ngữ theo header Accept-Language (en/vi, ưu tiên theo trọng số q).</summary>
public sealed class BearerAcceptLanguageProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext http)
    {
        if (!http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return NullProviderCultureResult;
        return Task.FromResult(Pick(http.Request.Headers.AcceptLanguage.ToString()) is { } lang ? new ProviderCultureResult(lang) : null);
    }

    /// <summary>"en-US,en;q=0.9,vi;q=0.8" → "en". Không có en/vi → null (mặc định tiếng Việt).</summary>
    public static string? Pick(string? header)
    {
        if (string.IsNullOrWhiteSpace(header) || !Microsoft.Net.Http.Headers.StringWithQualityHeaderValue.TryParseList(header.Split(','), out var values)) return null;
        return values.OrderByDescending(v => v.Quality ?? 1).Select(v => v.Value.Value?.Split('-')[0].ToLowerInvariant()).FirstOrDefault(l => l is "en" or "vi");
    }
}

public static class LocalizationSetup
{
    public const string CookieName = "lms.lang";
    private static readonly string[] Cultures = ["vi", "en"];

    public static IServiceCollection AddLmsLocalization(this IServiceCollection services)
    {
        services.AddLocalization(o => o.ResourcesPath = "Resources");
        services.Replace(ServiceDescriptor.Singleton<IUiTranslator, ResxUiTranslator>());
        services.Configure<RequestLocalizationOptions>(o =>
        {
            o.SetDefaultCulture("vi");
            o.AddSupportedCultures(Cultures);
            o.AddSupportedUICultures(Cultures);
            // Web: chỉ theo cookie (nút VI/EN), không đoán theo Accept-Language — mặc định luôn là tiếng Việt.
            // App mobile (Bearer token): theo Accept-Language của thiết bị.
            o.RequestCultureProviders = [new CookieRequestCultureProvider { CookieName = CookieName }, new BearerAcceptLanguageProvider()];
        });
        return services;
    }

    public static WebApplication UseLmsLocalization(this WebApplication app)
    {
        Loc.Init(app.Services.GetRequiredService<IStringLocalizerFactory>());
        app.UseRequestLocalization();
        app.UseMiddleware<HtmlTranslationMiddleware>();
        // Đổi ngôn ngữ: /language?culture=en&returnUrl=/Learn/Catalog
        app.MapGet("/language", async (HttpContext http, string culture, string? returnUrl, UserService users) =>
        {
            if (Cultures.Contains(culture))
            {
                SetCookie(http, culture);
                // Đã đăng nhập: lưu làm ngôn ngữ ưa thích — email, thông báo đẩy, chứng chỉ PDF gửi cho người này dùng ngôn ngữ đó
                if (http.User.GetUserId() is { } uid) await users.SetLanguageAsync(uid, culture, http.RequestAborted);
            }
            return Results.LocalRedirect(!string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\") ? returnUrl : "/");
        }).AllowAnonymous();
        return app;
    }

    public static void SetCookie(HttpContext http, string culture)
    {
        if (!Cultures.Contains(culture)) return;
        http.Response.Cookies.Append(CookieName, CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax, Path = "/", HttpOnly = false });
    }
}

/// <summary>Khi ngôn ngữ không phải tiếng Việt: giữ lại phần thân HTML, dịch rồi mới gửi đi. Không đụng API, file, tài nguyên tĩnh.</summary>
public sealed class HtmlTranslationMiddleware(RequestDelegate next)
{
    private static readonly string[] Skip = ["/api", "/xapi", "/scim", "/files", "/content", "/lib", "/css", "/js", "/health", "/openapi", "/language", "/certificates"];

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (!Loc.IsEnglish || Skip.Any(p => ctx.Request.Path.StartsWithSegments(p))) { await next(ctx); return; }
        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = original; }

        buffer.Position = 0;
        if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true && buffer.Length > 0)
        {
            var html = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            html = HtmlTranslator.Translate(html, Loc.Lookup).Replace("<html lang=\"vi\"", "<html lang=\"en\"");
            var bytes = Encoding.UTF8.GetBytes(html);
            ctx.Response.ContentLength = bytes.Length;
            await original.WriteAsync(bytes, ctx.RequestAborted);
        }
        else
        {
            if (buffer.Length > 0) ctx.Response.ContentLength = buffer.Length;
            await buffer.CopyToAsync(original, ctx.RequestAborted);
        }
    }
}
