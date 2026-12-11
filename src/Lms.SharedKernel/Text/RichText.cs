using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lms.SharedKernel.Text;

/// <summary>
/// Nội dung soạn bằng trình soạn thảo (HTML) và dữ liệu cũ dạng văn bản thuần dùng chung một cột:
/// có thẻ HTML → coi là HTML (luôn lọc qua IHtmlSanitizer), không có → văn bản thuần (mã hoá, giữ xuống dòng).
/// </summary>
public static partial class RichText
{
    [GeneratedRegex(@"<(p|br|div|h[1-6]|ul|ol|li|strong|b|em|i|u|s|a|blockquote|pre|code|img|table|hr|span)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();

    public static bool IsHtml(string? text) => !string.IsNullOrWhiteSpace(text) && HtmlTag().IsMatch(text);

    /// <summary>Văn bản thuần → HTML: dòng trống tách đoạn, xuống dòng → &lt;br&gt;.</summary>
    public static string PlainToHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder();
        foreach (var para in Regex.Split(text.Replace("\r", "").Trim(), @"\n\s*\n"))
            if (para.Trim().Length > 0)
                sb.Append("<p>").Append(string.Join("<br>", para.Trim().Split('\n').Select(l => WebUtility.HtmlEncode(l)))).Append("</p>");
        return sb.ToString();
    }

    /// <summary>Chuẩn hoá trước khi lưu: rỗng → null; văn bản thuần → HTML; luôn lọc an toàn.</summary>
    public static string? Clean(string? input, Abstractions.IHtmlSanitizer sanitizer)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var html = sanitizer.Sanitize(IsHtml(input) ? input : PlainToHtml(input)).Trim();
        return StripTags(html).Trim().Length == 0 && !html.Contains("<img", StringComparison.OrdinalIgnoreCase) ? null : html;
    }

    /// <summary>HTML an toàn để hiển thị (lọc lại khi hiển thị — phòng dữ liệu cũ/nhập thẳng database).</summary>
    public static string ToSafeHtml(string? stored, Abstractions.IHtmlSanitizer sanitizer) =>
        string.IsNullOrWhiteSpace(stored) ? "" : sanitizer.Sanitize(IsHtml(stored) ? stored : PlainToHtml(stored));

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    public static string StripTags(string html) => WebUtility.HtmlDecode(Tags().Replace(html ?? "", " "));
}
