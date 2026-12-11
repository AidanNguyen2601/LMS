using Ganss.Xss;

namespace Lms.Infrastructure.Security;

/// <summary>
/// Lọc HTML từ trình soạn thảo (thư viện HtmlSanitizer, MIT): danh sách trắng thẻ định dạng cơ bản, liên kết http/https/mailto,
/// ảnh http/https; bỏ style, class, script, iframe, form, sự kiện on*. Liên kết mở tab mới có rel="noopener noreferrer".
/// </summary>
public sealed class HtmlContentSanitizer : SharedKernel.Abstractions.IHtmlSanitizer
{
    private readonly HtmlSanitizer _sanitizer;

    public HtmlContentSanitizer()
    {
        _sanitizer = new HtmlSanitizer(new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "p", "br", "strong", "b", "em", "i", "u", "s", "h2", "h3", "h4", "ul", "ol", "li", "blockquote", "pre", "code", "a", "img", "hr",
                "table", "thead", "tbody", "tr", "th", "td",
            },
            AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "href", "src", "alt", "title", "target", "colspan", "rowspan" },
            AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "http", "https", "mailto" },
            UriAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "href", "src" },
            AllowedCssProperties = new HashSet<string>(),
            AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>(),
        });
        _sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is AngleSharp.Html.Dom.IHtmlAnchorElement a)
            {
                if (a.GetAttribute("target") is { } t && t != "_blank") a.RemoveAttribute("target");
                if (a.GetAttribute("target") == "_blank") a.SetAttribute("rel", "noopener noreferrer");
            }
        };
    }

    public string Sanitize(string html) => _sanitizer.Sanitize(html ?? "");
}
