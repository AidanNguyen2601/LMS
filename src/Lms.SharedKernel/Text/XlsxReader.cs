using System.IO.Compression;
using System.Xml.Linq;

namespace Lms.SharedKernel.Text;

/// <summary>
/// Đọc trang tính đầu tiên của file Excel (.xlsx) thành bảng chuỗi — đủ cho nhập dữ liệu (không công thức, không định dạng).
/// Ô số trả về dạng số thô (ngày là số serial Excel); chuỗi chia sẻ và chuỗi nội tuyến được giải mã. Giới hạn kích thước để tránh zip bomb.
/// </summary>
public static class XlsxReader
{
    public const int MaxSheetBytes = 20 * 1024 * 1024;
    public const int MaxRows = 5000;
    public const int MaxColumns = 50;

    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static bool LooksLikeXlsx(ReadOnlySpan<byte> head) => head.Length >= 4 && head[0] == 'P' && head[1] == 'K' && head[2] == 3 && head[3] == 4;

    public static List<string[]> ReadFirstSheet(Stream xlsx)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read, leaveOpen: true);
        XDocument Load(string path)
        {
            var e = zip.GetEntry(path) ?? throw new InvalidDataException($"Thiếu {path}");
            if (e.Length > MaxSheetBytes) throw new InvalidDataException("File Excel quá lớn.");
            using var s = e.Open();
            return XDocument.Load(s);
        }

        // Trang tính đầu tiên theo workbook.xml
        var wb = Load("xl/workbook.xml");
        var first = wb.Descendants(Main + "sheet").FirstOrDefault() ?? throw new InvalidDataException("File Excel không có trang tính.");
        var rid = first.Attribute(RelNs + "id")?.Value;
        var target = rid is null ? null : Load("xl/_rels/workbook.xml.rels").Descendants(PkgRel + "Relationship").FirstOrDefault(r => r.Attribute("Id")?.Value == rid)?.Attribute("Target")?.Value;
        var sheetPath = target is null ? "xl/worksheets/sheet1.xml" : target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;

        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is not null)
            foreach (var si in Load("xl/sharedStrings.xml").Descendants(Main + "si"))
                shared.Add(string.Concat(si.Descendants(Main + "t").Select(t => t.Value)));

        var rows = new List<string[]>();
        foreach (var row in Load(sheetPath).Descendants(Main + "row"))
        {
            if (rows.Count >= MaxRows + 1) throw new InvalidDataException($"File có quá {MaxRows} dòng.");
            var cells = new List<string>();
            foreach (var c in row.Elements(Main + "c"))
            {
                var col = ColumnIndex(c.Attribute("r")?.Value);
                if (col >= MaxColumns) continue;
                while (cells.Count < col) cells.Add("");
                var type = c.Attribute("t")?.Value;
                var v = c.Element(Main + "v")?.Value ?? "";
                var text = type switch
                {
                    "s" => int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : "",
                    "inlineStr" => string.Concat(c.Descendants(Main + "t").Select(t => t.Value)),
                    "b" => v == "1" ? "1" : "0",
                    _ => v,
                };
                if (cells.Count == col) cells.Add(text.Trim()); else cells[col] = text.Trim();
            }
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            rows.Add(cells.ToArray());
        }
        return rows;
    }

    /// <summary>Bảng (dòng đầu là tiêu đề) → danh sách từ điển, như Csv.ParseWithHeader.</summary>
    public static List<Dictionary<string, string>> WithHeader(List<string[]> rows)
    {
        if (rows.Count == 0) return [];
        var header = rows[0];
        return rows.Skip(1).Select(r =>
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < header.Length; i++) if (header[i].Length > 0) d[header[i]] = i < r.Length ? r[i] : "";
            return d;
        }).ToList();
    }

    private static int ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return 0;
        var n = 0;
        foreach (var ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(n - 1, 0);
    }
}
