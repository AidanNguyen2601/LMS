using Lms.SharedKernel.Text;

namespace Lms.SharedKernel.Abstractions;

/// <summary>Mã ngôn ngữ giao diện. Gốc là tiếng Việt; null/khác "en" = tiếng Việt.</summary>
public static class UiLanguages
{
    public const string Vietnamese = "vi";
    public const string English = "en";
    public static readonly string[] All = [Vietnamese, English];

    public static string? Normalize(string? language) => language?.Trim().ToLowerInvariant() is { } l && All.Contains(l) ? l : null;
    public static bool IsEnglish(string? language) => Normalize(language) == English;
}

/// <summary>
/// Dịch chữ tiếng Việt của hệ thống sang ngôn ngữ của <b>người nhận</b> (email, thông báo đẩy, file gửi kèm) — khác với giao diện web
/// vốn dịch theo ngôn ngữ của request. Bản cài ở Web dùng cùng từ điển resx; bản mặc định (test, khi chưa có Web) giữ nguyên tiếng Việt.
/// </summary>
public interface IUiTranslator
{
    /// <summary>Hàm tra cứu cho ngôn ngữ: câu gốc → bản dịch hoặc null (tiếng Việt luôn null).</summary>
    Func<string, string?> LookupFor(string? language);

    string Text(string vietnamese, string? language) => HtmlTranslator.Plain(vietnamese, LookupFor(language));

    string Html(string html, string? language) => UiLanguages.IsEnglish(language) ? HtmlTranslator.Translate(html, LookupFor(language)) : html;
}

public sealed class NoUiTranslator : IUiTranslator
{
    public Func<string, string?> LookupFor(string? language) => _ => null;
}
