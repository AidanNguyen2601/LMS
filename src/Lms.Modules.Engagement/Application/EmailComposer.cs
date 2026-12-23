using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

public sealed record EmailContent(string Subject, string Html);

/// <summary>Thay biến {{Ten}} trong mẫu email (văn bản thuần). Thuần C# — xem tests.</summary>
public static partial class EmailTemplates
{
    public const string DefaultGreeting = "Chào {{HoTen}},";
    public const string DefaultFooter = "Email tự động từ hệ thống đào tạo, vui lòng không trả lời.";

    [GeneratedRegex(@"\{\{\s*([A-Za-z]+)\s*\}\}")]
    private static partial Regex Placeholder();

    /// <summary>Thay biến bằng giá trị (biến không có giá trị → rỗng). Không mã hoá HTML — dùng cho tiêu đề email.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values) =>
        Placeholder().Replace(template ?? "", m => values.TryGetValue(m.Groups[1].Value, out var v) ? v ?? "" : "").Trim();

    /// <summary>Văn bản thuần → HTML an toàn: mã hoá ký tự đặc biệt, dòng trống tách đoạn, xuống dòng giữ nguyên.</summary>
    public static string ToHtml(string text)
    {
        var paragraphs = Regex.Split((text ?? "").Replace("\r", "").Trim(), @"\n\s*\n");
        var sb = new StringBuilder();
        foreach (var p in paragraphs.Where(p => p.Trim().Length > 0))
            sb.Append("<p>").Append(string.Join("<br>", p.Trim().Split('\n').Select(Encode))).Append("</p>");
        return sb.ToString();
    }

    /// <summary>Mã hoá HTML tối thiểu (&amp; &lt; &gt; " ') — giữ nguyên chữ tiếng Việt để email gọn.</summary>
    public static string Encode(string? s) =>
        (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    /// <summary>Tiêu đề email: bỏ xuống dòng (tránh chèn header), tối đa 200 ký tự.</summary>
    public static string CleanSubject(string s)
    {
        var one = Regex.Replace(s ?? "", @"[\r\n\t]+", " ").Trim();
        return one.Length > 200 ? one[..200] : one;
    }

    public static string Layout(string orgName, string color, string? logoUrl, string greetingHtml, string bodyHtml, string? buttonUrl, string footerHtml)
    {
        Func<string?, string> e = Encode;
        var safeColor = Regex.IsMatch(color ?? "", "^#[0-9a-fA-F]{6}$") ? color : "#0f6cbd";
        var logo = logoUrl is null ? "" : $"<img src=\"{e(logoUrl)}\" alt=\"{e(orgName)}\" style=\"max-height:40px;max-width:160px;vertical-align:middle;margin-right:8px\">";
        var button = buttonUrl is null ? "" :
            $"<p style=\"margin:24px 0\"><a href=\"{e(buttonUrl)}\" style=\"background:{safeColor};color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none\">Mở trên hệ thống</a></p>";
        return $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;max-width:560px;margin:auto;color:#1f2933">
              <div style="border-top:4px solid {safeColor};padding:16px 0 4px">{logo}<strong>{e(orgName)}</strong> · Đào tạo trực tuyến</div>
              {greetingHtml}
              {bodyHtml}
              {button}
              <div style="color:#6b7785;font-size:12px;border-top:1px solid #e5e9f0;padding-top:8px">{footerHtml}</div>
            </div>
            """;
    }
}

/// <summary>
/// Soạn email theo mẫu của doanh nghiệp hiện tại: tiêu đề/nội dung theo loại (EmailKinds), lời chào và chân thư chung,
/// logo + màu thương hiệu. Không có mẫu → dùng tiêu đề/nội dung mặc định của hệ thống.
/// </summary>
public sealed class EmailComposer(DbContext db, ITenantSettings settings, ITenantContext tenant, IAppUrls urls, IUiTranslator translator)
{
    /// <summary>language: ngôn ngữ người nhận — "en" thì dịch chữ hệ thống (tiêu đề, lời chào, nút, chân thư mặc định...) theo từ điển; mẫu doanh nghiệp tự viết giữ nguyên.</summary>
    public async Task<EmailContent> ComposeAsync(string kind, string recipientName, string defaultTitle, string defaultMessage, string? link,
        IReadOnlyDictionary<string, string?>? values, CancellationToken ct = default, string? language = null)
    {
        var org = await OrgAsync(ct);
        var orgName = org?.Name ?? "LMS";
        var url = link is null ? null : link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? link : urls.Absolute(link);
        var all = new Dictionary<string, string?>(values ?? new Dictionary<string, string?>())
        {
            ["HoTen"] = recipientName, ["DoanhNghiep"] = orgName, ["TieuDe"] = defaultTitle, ["NoiDung"] = defaultMessage, ["DuongDan"] = url,
        };
        // Người nhận chọn English: dùng bản tiếng Anh doanh nghiệp tự viết (nếu có); không có thì dùng bản tiếng Việt (mặc định được dịch theo từ điển)
        var en = language == "en";
        async Task<string?> Pick(string key) => (en ? await NonEmptyAsync(EmailKinds.En(key), ct) : null) ?? await NonEmptyAsync(key, ct);
        var subjectTpl = await Pick(EmailKinds.SubjectKey(kind)) ?? "{{TieuDe}}";
        var bodyTpl = await Pick(EmailKinds.BodyKey(kind)) ?? "{{NoiDung}}";
        var greeting = await Pick(EmailKinds.LayoutGreeting) ?? EmailTemplates.DefaultGreeting;
        var footer = await Pick(EmailKinds.LayoutFooter) ?? EmailTemplates.DefaultFooter;

        var subject = EmailTemplates.CleanSubject($"[{orgName}] {translator.Text(EmailTemplates.Render(subjectTpl, all), language)}");
        var title = EmailTemplates.Render(subjectTpl, all);
        var body = $"<h2 style=\"font-size:18px\">{EmailTemplates.Encode(title)}</h2>" + EmailTemplates.ToHtml(EmailTemplates.Render(bodyTpl, all));
        var logo = org?.LogoKey is { } key ? urls.Absolute($"/files/logo/{org.Id}?v={Path.GetFileName(key)[..Math.Min(12, Path.GetFileName(key).Length)]}") : null;
        var html = EmailTemplates.Layout(orgName, org?.PrimaryColor ?? "#0f6cbd", logo, EmailTemplates.ToHtml(EmailTemplates.Render(greeting, all)), body, url,
            EmailTemplates.ToHtml(EmailTemplates.Render(footer, all)));
        return new EmailContent(subject, translator.Html(html, language));
    }

    // Lưu tạm trong phạm vi (scope) — job nhắc hạn soạn hàng nghìn email liền nhau, không đọc lại doanh nghiệp/mẫu cho từng email.
    // Khoá theo doanh nghiệp vì job nền có thể đổi doanh nghiệp trong cùng scope.
    private sealed record OrgInfo(Guid Id, string Name, string? PrimaryColor, string? LogoKey);
    private readonly Dictionary<Guid, OrgInfo?> _orgs = [];
    private readonly Dictionary<(Guid?, string), string?> _settings = [];

    private async Task<OrgInfo?> OrgAsync(CancellationToken ct)
    {
        var tid = tenant.TenantId ?? Guid.Empty;
        if (!_orgs.TryGetValue(tid, out var org))
            _orgs[tid] = org = await db.Set<Tenant>().AsNoTracking().Where(t => t.Id == tenant.TenantId)
                .Select(t => new OrgInfo(t.Id, t.Name, t.PrimaryColor, t.LogoKey)).FirstOrDefaultAsync(ct);
        return org;
    }

    private async Task<string?> NonEmptyAsync(string key, CancellationToken ct)
    {
        if (!_settings.TryGetValue((tenant.TenantId, key), out var v))
            _settings[(tenant.TenantId, key)] = v = await settings.GetAsync(key, ct) is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;
        return v;
    }
}
