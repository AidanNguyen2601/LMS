using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Lms.SharedKernel.Text;

/// <summary>
/// Ghi file Excel .xlsx (Office Open XML) tối giản, không cần thư viện: nhiều sheet, dòng tiêu đề in đậm + cố định + lọc,
/// số là số thật (cộng/lọc được trong Excel), ngày giờ là kiểu ngày của Excel, độ rộng cột tự ước lượng.
/// Ngày giờ truyền vào nên là giờ địa phương của doanh nghiệp (file không lưu múi giờ).
/// </summary>
public sealed class XlsxWorkbook
{
    private readonly List<(string Name, IReadOnlyList<string> Headers, List<object?[]> Rows)> _sheets = [];
    private readonly Func<string, string?>? _translate;

    public XlsxWorkbook() { }

    /// <summary>translate: dịch tên sheet, tiêu đề cột và ô chữ khớp nguyên văn từ điển (báo cáo theo ngôn ngữ người xem).</summary>
    public XlsxWorkbook(Func<string, string?>? translate) => _translate = translate;

    public XlsxWorkbook AddSheet(string name, IReadOnlyList<string> headers, IEnumerable<IEnumerable<object?>> rows)
    {
        if (_translate is { } tr)
        {
            name = HtmlTranslator.Plain(name, tr);
            headers = headers.Select(h => HtmlTranslator.Plain(h, tr)).ToList();
            rows = rows.Select(r => r.Select(v => v is string s ? HtmlTranslator.Plain(s, tr) : v).ToArray()).ToList();
        }
        var safe = new string(name.Select(c => "[]:*?/\\".Contains(c) ? '-' : c).ToArray()).Trim();
        if (safe.Length == 0) safe = $"Sheet{_sheets.Count + 1}";
        if (safe.Length > 31) safe = safe[..31];
        var unique = safe;
        for (var i = 2; _sheets.Any(s => string.Equals(s.Name, unique, StringComparison.OrdinalIgnoreCase)); i++)
            unique = (safe.Length > 27 ? safe[..27] : safe) + $" ({i})";
        _sheets.Add((unique, headers, rows.Select(r => r.ToArray()).ToList()));
        return this;
    }

    public byte[] ToBytes()
    {
        if (_sheets.Count == 0) AddSheet("Sheet1", [], []);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes());
            Add(zip, "_rels/.rels",
                """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Add(zip, "xl/workbook.xml", Workbook());
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
            Add(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < _sheets.Count; i++) Add(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(_sheets[i].Headers, _sheets[i].Rows));
        }
        return ms.ToArray();
    }

    /// <summary>Một sheet duy nhất (tiện cho báo cáo đơn giản).</summary>
    public static byte[] Single(string sheetName, IReadOnlyList<string> headers, IEnumerable<IEnumerable<object?>> rows, Func<string, string?>? translate = null) =>
        new XlsxWorkbook(translate).AddSheet(sheetName, headers, rows).ToBytes();

    private static void Add(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(content);
    }

    private string ContentTypes()
    {
        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (var i = 1; i <= _sheets.Count; i++)
            sb.Append(CultureInfo.InvariantCulture, $"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        return sb.Append("</Types>").ToString();
    }

    private string Workbook()
    {
        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        for (var i = 0; i < _sheets.Count; i++)
            sb.Append(CultureInfo.InvariantCulture, $"""<sheet name="{Esc(_sheets[i].Name)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        return sb.Append("</sheets></workbook>").ToString();
    }

    private string WorkbookRels()
    {
        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var i = 1; i <= _sheets.Count; i++)
            sb.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        sb.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rId{_sheets.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        return sb.Append("</Relationships>").ToString();
    }

    // Kiểu ô: 0 mặc định · 1 tiêu đề (đậm, nền xám, viền) · 2 ngày giờ · 3 ngày · 4 số thập phân
    private const string Styles =
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="3"><numFmt numFmtId="164" formatCode="dd/mm/yyyy hh:mm"/><numFmt numFmtId="165" formatCode="dd/mm/yyyy"/><numFmt numFmtId="166" formatCode="#,##0.##"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE7EEF7"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border><left/><right/><top/><bottom style="thin"><color rgb="FF8FA3BF"/></bottom><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="5"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""";

    private static string Sheet(IReadOnlyList<string> headers, List<object?[]> rows)
    {
        var colCount = Math.Max(headers.Count, rows.Count == 0 ? 0 : rows.Max(r => r.Length));
        var widths = new double[colCount];
        for (var c = 0; c < colCount; c++)
        {
            var len = c < headers.Count ? headers[c].Length : 0;
            foreach (var r in rows.Take(1000)) if (c < r.Length) len = Math.Max(len, DisplayLength(r[c]));
            widths[c] = Math.Clamp(len + 2, 6, 60);
        }

        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        if (headers.Count > 0)
            sb.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        if (colCount > 0)
        {
            sb.Append("<cols>");
            for (var c = 0; c < colCount; c++)
                sb.Append(CultureInfo.InvariantCulture, $"""<col min="{c + 1}" max="{c + 1}" width="{widths[c]:0.#}" customWidth="1"/>""");
            sb.Append("</cols>");
        }
        sb.Append("<sheetData>");
        var rowNo = 1;
        if (headers.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<row r="{rowNo}">""");
            for (var c = 0; c < headers.Count; c++) sb.Append(Cell(c, rowNo, headers[c], header: true));
            sb.Append("</row>");
            rowNo++;
        }
        foreach (var r in rows)
        {
            sb.Append(CultureInfo.InvariantCulture, $"""<row r="{rowNo}">""");
            for (var c = 0; c < r.Length; c++) sb.Append(Cell(c, rowNo, r[c], header: false));
            sb.Append("</row>");
            rowNo++;
        }
        sb.Append("</sheetData>");
        if (headers.Count > 0 && rows.Count > 0)
            sb.Append(CultureInfo.InvariantCulture, $"""<autoFilter ref="A1:{ColumnName(headers.Count - 1)}{rowNo - 1}"/>""");
        return sb.Append("</worksheet>").ToString();
    }

    private static string Cell(int col, int row, object? value, bool header)
    {
        var r = $"{ColumnName(col)}{row}";
        if (header) return $"""<c r="{r}" t="inlineStr" s="1"><is><t xml:space="preserve">{Esc(value?.ToString() ?? "")}</t></is></c>""";
        return value switch
        {
            null => "",
            DateTime d => $"""<c r="{r}" s="2"><v>{Num(d.ToOADate())}</v></c>""",
            DateOnly d => $"""<c r="{r}" s="3"><v>{Num(d.ToDateTime(TimeOnly.MinValue).ToOADate())}</v></c>""",
            int or long or short => $"""<c r="{r}"><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>""",
            decimal m => $"""<c r="{r}" s="4"><v>{m.ToString(CultureInfo.InvariantCulture)}</v></c>""",
            double or float => $"""<c r="{r}" s="4"><v>{Num(Convert.ToDouble(value, CultureInfo.InvariantCulture))}</v></c>""",
            bool b => $"""<c r="{r}" t="inlineStr"><is><t>{(b ? "Có" : "Không")}</t></is></c>""",
            _ => $"""<c r="{r}" t="inlineStr"><is><t xml:space="preserve">{Esc(value.ToString() ?? "")}</t></is></c>""",
        };
    }

    private static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static int DisplayLength(object? v) => v switch
    {
        null => 0,
        DateTime => 16,
        DateOnly => 10,
        _ => Math.Min(80, Convert.ToString(v, CultureInfo.InvariantCulture)?.Length ?? 0),
    };

    /// <summary>0 → A, 25 → Z, 26 → AA.</summary>
    public static string ColumnName(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    /// <summary>Escape XML + bỏ ký tự điều khiển không hợp lệ trong XML (tránh file hỏng khi dữ liệu có ký tự lạ).</summary>
    private static string Esc(string s)
    {
        var clean = new StringBuilder(s.Length);
        foreach (var ch in s) if (ch is '\t' or '\n' or '\r' || ch >= 0x20) clean.Append(ch);
        return SecurityElement.Escape(clean.ToString()) ?? "";
    }
}
