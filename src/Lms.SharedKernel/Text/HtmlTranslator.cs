using System.Text;
using System.Text.RegularExpressions;

namespace Lms.SharedKernel.Text;

/// <summary>
/// Dịch HTML đã dựng: thay từng đoạn chữ và các thuộc tính hiển thị (placeholder, title, aria-label, alt, data-confirm — câu hỏi xác nhận) nếu <b>khớp nguyên văn</b> một mục trong từ điển.
/// Không đụng vào script/style/textarea/pre, không dịch đoạn chỉ có một phần khớp — nên dữ liệu người dùng (tên khoá học, tên nhân viên...) không bị dịch nhầm.
/// Giữ nguyên mọi byte còn lại của trang. Thuần C# — xem tests.
/// </summary>
public static partial class HtmlTranslator
{
    private static readonly string[] RawTextTags = ["script", "style", "textarea", "pre", "code"];

    [GeneratedRegex("""(?<![\w-])(placeholder|title|aria-label|alt|data-confirm)\s*=\s*"([^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex Attr();

    /// <summary>lookup: văn bản gốc (đã giải mã HTML, đã cắt khoảng trắng đầu/cuối) → bản dịch hoặc null nếu chưa có.</summary>
    public static string Translate(string html, Func<string, string?> lookup)
    {
        if (string.IsNullOrEmpty(html)) return html;
        var sb = new StringBuilder(html.Length + 256);
        var i = 0;
        while (i < html.Length)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0) { sb.Append(TranslateText(html[i..], lookup)); break; }
            sb.Append(TranslateText(html[i..lt], lookup));
            // Chú thích, doctype: giữ nguyên
            if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                var stop = end < 0 ? html.Length : end + 3;
                sb.Append(html, lt, stop - lt); i = stop; continue;
            }
            var gt = FindTagEnd(html, lt);
            if (gt < 0) { sb.Append(html, lt, html.Length - lt); break; }
            var tag = html.Substring(lt, gt - lt + 1);
            sb.Append(TranslateAttributes(tag, lookup));
            i = gt + 1;
            var name = TagName(tag);
            if (name is not null && !tag.StartsWith("</") && RawTextTags.Contains(name, StringComparer.OrdinalIgnoreCase) && !tag.EndsWith("/>"))
            {
                var close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                var stop = close < 0 ? html.Length : close;
                sb.Append(html, i, stop - i); i = stop;
            }
        }
        return sb.ToString();
    }

    /// <summary>Tìm dấu '>' kết thúc thẻ, bỏ qua '>' nằm trong giá trị thuộc tính có dấu nháy.</summary>
    private static int FindTagEnd(string s, int start)
    {
        char quote = '\0';
        for (var j = start + 1; j < s.Length; j++)
        {
            var c = s[j];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            else if (c == '>') return j;
        }
        return -1;
    }

    private static string? TagName(string tag)
    {
        var m = 1;
        if (m < tag.Length && tag[m] == '/') m++;
        var n = m;
        while (n < tag.Length && (char.IsLetterOrDigit(tag[n]) || tag[n] == '-')) n++;
        return n > m ? tag[m..n] : null;
    }

    private static string TranslateAttributes(string tag, Func<string, string?> lookup) =>
        Attr().Replace(tag, m =>
        {
            var key = Collapse(Decode(m.Groups[2].Value).Trim());
            if (key.Length == 0 || lookup(key) is not { } translated) return m.Value;
            return m.Value[..(m.Groups[2].Index - m.Index)] + Encode(translated, attr: true);   // phần đứng trước giá trị (VD: placeholder=") + bản dịch; dấu nháy đóng nằm ngoài khớp
        });

    private static string TranslateText(string text, Func<string, string?> lookup)
    {
        if (text.Length == 0) return text;
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return text;
        var key = Collapse(Decode(trimmed));
        var translated = lookup(key);
        // "Nhãn · giá trị" (VD tiêu đề trang, dòng thông tin): dịch từng đoạn nhãn tĩnh, đoạn dữ liệu không khớp thì giữ nguyên
        if (translated is null && key.Contains(" · "))
        {
            var parts = key.Split(" · ");
            var any = false;
            for (var p = 0; p < parts.Length; p++) if (lookup(parts[p].Trim()) is { } t) { parts[p] = t; any = true; }
            if (any) translated = string.Join(" · ", parts);
        }
        if (translated is null) return text;
        var lead = text.Length - text.TrimStart().Length;
        var trail = text.Length - text.TrimEnd().Length;
        return text[..lead] + Encode(translated, attr: false) + text[^trail..][..trail];
    }

    /// <summary>
    /// Dịch văn bản thuần (ô Excel/CSV, dòng PDF, tiêu đề email): khớp nguyên văn (kể cả mẫu {0}/{s0}), hoặc từng đoạn ngăn bởi "·"
    /// (VD "Lượt được giao: 12  ·  Quá hạn: 3"). Không khớp → giữ nguyên.
    /// </summary>
    public static string Plain(string? text, Func<string, string?> lookup)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        var raw = text.Trim();
        if (lookup(Collapse(raw)) is { } hit) return hit;
        if (!raw.Contains('·')) return text;
        var parts = DotSeparator().Split(raw);
        var any = false;
        for (var p = 0; p < parts.Length; p++) if (parts[p].Length > 0 && lookup(Collapse(parts[p])) is { } t) { parts[p] = t; any = true; }
        if (!any) return text;
        var seps = DotSeparator().Matches(raw);
        var sb = new StringBuilder(parts[0]);
        for (var p = 1; p < parts.Length; p++) sb.Append(seps[p - 1].Value).Append(parts[p]);
        return sb.ToString();
    }

    [GeneratedRegex(@"\s+·\s+")]
    private static partial Regex DotSeparator();

    private static string Decode(string s) => s.Contains('&') ? System.Net.WebUtility.HtmlDecode(s) : s;

    /// <summary>Gộp xuống dòng/thụt lề/khoảng trắng liền nhau thành một dấu cách (trình duyệt cũng hiển thị như vậy) → đoạn văn viết trên nhiều dòng vẫn khớp từ điển.</summary>
    private static string Collapse(string s)
    {
        if (!s.Contains('\n') && !s.Contains('\t') && !s.Contains("  ")) return s;
        return MultiSpace().Replace(s, " ");
    }

    [GeneratedRegex(@"\s{2,}|[\r\n\t]")]
    private static partial Regex MultiSpace();

    /// <summary>Mã hoá tối thiểu để giữ tiếng Anh gọn: & &lt; &gt; (và dấu nháy trong thuộc tính).</summary>
    private static string Encode(string s, bool attr)
    {
        var r = s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        return attr ? r.Replace("\"", "&quot;") : r;
    }
}
