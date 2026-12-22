using System.Text;

namespace Lms.SharedKernel.Text;

/// <summary>Đọc/ghi CSV theo RFC 4180 (hỗ trợ dấu ngoặc kép, xuống dòng trong ô). Tự nhận dấu phân cách , hoặc ;</summary>
public static class Csv
{
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        if (string.IsNullOrEmpty(text)) return rows;
        if (text[0] == '﻿') text = text[1..];
        var firstLine = text.Split('\n', 2)[0];
        var sep = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';

        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == sep) { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n') { row.Add(field.ToString()); field.Clear(); AddRow(rows, row); row = []; }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); AddRow(rows, row); }
        return rows;
    }

    private static void AddRow(List<string[]> rows, List<string> row)
    {
        if (row.Count == 1 && string.IsNullOrWhiteSpace(row[0])) return;
        rows.Add(row.Select(f => f.Trim()).ToArray());
    }

    /// <summary>Đọc CSV có dòng tiêu đề thành danh sách từ điển (tên cột không phân biệt hoa thường).</summary>
    public static List<Dictionary<string, string>> ParseWithHeader(string text)
    {
        var rows = Parse(text);
        if (rows.Count == 0) return [];
        var header = rows[0];
        return rows.Skip(1).Select(r =>
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < header.Length; i++) d[header[i]] = i < r.Length ? r[i] : "";
            return d;
        }).ToList();
    }

    /// <summary>
    /// Xuất CSV UTF-8 có BOM để Excel mở đúng tiếng Việt. translate (tuỳ chọn): dịch tiêu đề cột và ô chữ khớp nguyên văn từ điển
    /// (báo cáo theo ngôn ngữ người xem) — không dùng cho file mẫu nhập liệu (tên cột phải giữ nguyên).
    /// </summary>
    public static byte[] Write(IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows, Func<string, string?>? translate = null)
    {
        string T(string s) => translate is null ? s : HtmlTranslator.Plain(s, translate);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", header.Select(h => Escape(T(h), true))));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(v => Escape(T(Format(v)), v is string))));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Format(object? v) => v switch
    {
        null => "",
        DateTime d => d.ToString("yyyy-MM-dd HH:mm"),
        DateOnly d => d.ToString("yyyy-MM-dd"),
        decimal m => m.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
        bool b => b ? "Có" : "Không",
        _ => v.ToString() ?? "",
    };

    private static string Escape(string s, bool isText)
    {
        // Chặn CSV injection khi mở bằng Excel (chỉ áp dụng cho chữ, không áp cho số âm)
        if (isText && s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
