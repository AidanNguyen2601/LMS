using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lms.SharedKernel.Text;

public static partial class TextUtil
{
    /// <summary>Bỏ dấu tiếng Việt: "Đào tạo" → "Dao tao".</summary>
    public static string RemoveDiacritics(string value)
    {
        var normalized = value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>"An toàn lao động 2026" → "an-toan-lao-dong-2026".</summary>
    public static string Slugify(string value, int maxLength = 120)
    {
        var s = RemoveDiacritics(value).ToLowerInvariant();
        s = NonSlugChars().Replace(s, "-").Trim('-');
        s = MultiDash().Replace(s, "-");
        return s.Length > maxLength ? s[..maxLength].Trim('-') : s;
    }

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    public static bool IsValidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && EmailPattern().IsMatch(email.Trim());

    /// <summary>Chuẩn hoá câu trả lời điền khuyết: bỏ khoảng trắng thừa, không phân biệt hoa thường.</summary>
    public static string NormalizeAnswer(string? value) =>
        MultiSpace().Replace((value ?? "").Trim(), " ").ToLowerInvariant().Normalize(NormalizationForm.FormC);

    public static IReadOnlyList<int> ParseIntList(string? value) =>
        (value ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out var n) ? n : -1).Where(n => n >= 0).Distinct().ToList();

    public static string Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) || value.Length <= max ? value ?? "" : value[..(max - 1)] + "…";

    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NonSlugChars();
    [GeneratedRegex("-{2,}")] private static partial Regex MultiDash();
    [GeneratedRegex(@"\s+")] private static partial Regex MultiSpace();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailPattern();
}
