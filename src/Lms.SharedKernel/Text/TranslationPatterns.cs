using System.Text;
using System.Text.RegularExpressions;

namespace Lms.SharedKernel.Text;

/// <summary>
/// Mẫu dịch có chỗ trống cho câu xen chữ tĩnh và dữ liệu: "Hạn: {0}" → "Due: {0}", "Xin chào, {s0}" → "Hello, {s0}".
/// {N} chỉ khớp số/ngày/giờ/phần trăm (không khớp chữ) nên dữ liệu người dùng như "Học 3 bài" không bị dịch nhầm bởi mẫu "{0} bài";
/// {sN} khớp văn bản bất kỳ trên một dòng — chỉ dùng khi phần chữ tĩnh đủ riêng biệt (VD "Xin chào, ").
/// Thuần C# — xem tests.
/// </summary>
public sealed partial class TranslationPatterns
{
    private sealed record Rule(Regex Regex, string Template, int LiteralLength);
    private readonly List<Rule> _rules;

    [GeneratedRegex(@"\{(s?)(\d)\}")]
    private static partial Regex Placeholder();

    private TranslationPatterns(List<Rule> rules) => _rules = rules;

    /// <summary>Lấy các mục có chỗ trống trong khoá (khoá tiếng Việt, giá trị tiếng Anh dùng cùng chỗ trống).</summary>
    public static TranslationPatterns Build(IEnumerable<KeyValuePair<string, string>> entries)
    {
        var rules = new List<Rule>();
        foreach (var (key, value) in entries)
        {
            var matches = Placeholder().Matches(key);
            if (matches.Count == 0) continue;
            var sb = new StringBuilder("^");
            var last = 0;
            foreach (Match m in matches)
            {
                sb.Append(Regex.Escape(key[last..m.Index]));
                var name = (m.Groups[1].Value + m.Groups[2].Value);
                sb.Append(m.Groups[1].Value == "s" ? $"(?<{"s" + m.Groups[2].Value}>[^\\r\\n]+?)" : $"(?<n{m.Groups[2].Value}>\\d[\\d.,/:%\\- ]*?)");
                last = m.Index + m.Length;
            }
            sb.Append(Regex.Escape(key[last..])).Append('$');
            rules.Add(new Rule(new Regex(sb.ToString(), RegexOptions.CultureInvariant), value, key.Length - matches.Sum(m => m.Length)));
        }
        // Mẫu có nhiều chữ tĩnh (cụ thể hơn) được thử trước
        return new TranslationPatterns([.. rules.OrderByDescending(r => r.LiteralLength)]);
    }

    public int Count => _rules.Count;

    /// <summary>Bản dịch nếu văn bản khớp một mẫu, ngược lại null.</summary>
    public string? Match(string text)
    {
        foreach (var r in _rules)
        {
            var m = r.Regex.Match(text);
            if (!m.Success) continue;
            return Placeholder().Replace(r.Template, p => m.Groups[(p.Groups[1].Value == "s" ? "s" : "n") + p.Groups[2].Value] is { Success: true } g ? g.Value.Trim() : p.Value);
        }
        return null;
    }
}
