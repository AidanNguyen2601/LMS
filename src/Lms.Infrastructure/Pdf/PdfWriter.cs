using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Lms.Infrastructure.Pdf;

/// <summary>
/// Trình tạo PDF tối giản (không phụ thuộc thư viện ngoài): chữ Unicode với font TrueType nhúng (Type0/Identity-H),
/// hình chữ nhật, đường kẻ, màu. Đủ để in chứng chỉ, có thể mở rộng cho báo cáo đơn giản.
/// </summary>
public sealed class PdfWriter
{
    private readonly List<PdfFont> _fonts = [];
    private readonly List<PdfPage> _pages = [];
    public string Title { get; set; } = "";

    public PdfFont AddFont(TrueTypeFont font)
    {
        var f = new PdfFont($"F{_fonts.Count + 1}", font);
        _fonts.Add(f);
        return f;
    }

    public PdfPage AddPage(double width, double height)
    {
        var p = new PdfPage(width, height);
        _pages.Add(p);
        return p;
    }

    public byte[] Build()
    {
        var objects = new List<byte[]>();
        int Reserve() { objects.Add([]); return objects.Count; }
        void Set(int id, string body) => objects[id - 1] = Encoding.ASCII.GetBytes(body);
        void SetStream(int id, string dict, byte[] data)
        {
            var compressed = Deflate(data);
            var head = Encoding.ASCII.GetBytes($"<< {dict} /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
            objects[id - 1] = [.. head, .. compressed, .. "\nendstream"u8.ToArray()];
        }

        var catalog = Reserve();
        var pagesId = Reserve();
        var info = Reserve();
        var fontIds = new Dictionary<PdfFont, int>();
        foreach (var f in _fonts)
        {
            int type0 = Reserve(), cid = Reserve(), desc = Reserve(), file = Reserve(), toUni = Reserve();
            fontIds[f] = type0;
            var tt = f.Font;
            SetStream(file, $"/Length1 {tt.Data.Length}", tt.Data);
            Set(desc, $"<< /Type /FontDescriptor /FontName /{tt.Name} /Flags 32 /FontBBox [{tt.Scale(tt.XMin)} {tt.Scale(tt.YMin)} {tt.Scale(tt.XMax)} {tt.Scale(tt.YMax)}] " +
                      $"/ItalicAngle 0 /Ascent {tt.Scale(tt.Ascent)} /Descent {tt.Scale(tt.Descent)} /CapHeight {tt.Scale(tt.CapHeight)} /StemV 80 /FontFile2 {file} 0 R >>");
            var widths = new StringBuilder();
            foreach (var g in f.Used.Keys.OrderBy(g => g)) widths.Append($"{g} [{tt.PdfWidth(g)}] ");
            Set(cid, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{tt.Name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
                     $"/FontDescriptor {desc} 0 R /DW 1000 /W [{widths}] /CIDToGIDMap /Identity >>");
            SetStream(toUni, "", Encoding.ASCII.GetBytes(ToUnicodeCMap(f)));
            Set(type0, $"<< /Type /Font /Subtype /Type0 /BaseFont /{tt.Name} /Encoding /Identity-H /DescendantFonts [{cid} 0 R] /ToUnicode {toUni} 0 R >>");
        }
        var fontRes = string.Join(" ", _fonts.Select(f => $"/{f.Key} {fontIds[f]} 0 R"));
        var kids = new List<int>();
        foreach (var p in _pages)
        {
            int page = Reserve(), content = Reserve();
            kids.Add(page);
            SetStream(content, "", Encoding.ASCII.GetBytes(p.Content.ToString()));
            Set(page, $"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {N(p.Width)} {N(p.Height)}] /Resources << /Font << {fontRes} >> >> /Contents {content} 0 R >>");
        }
        Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R >>");
        Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {kids.Count} >>");
        Set(info, $"<< /Producer (Lms PdfWriter) /Title {PdfTextString(Title)} /CreationDate (D:{DateTime.UtcNow:yyyyMMddHHmmss}Z) >>");

        using var ms = new MemoryStream();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b); }
        W("%PDF-1.7\n");
        ms.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            W($"{i + 1} 0 obj\n");
            ms.Write(objects[i]);
            W("\nendobj\n");
        }
        var xref = ms.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string ToUnicodeCMap(PdfFont f)
    {
        var sb = new StringBuilder();
        sb.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        sb.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach (var chunk in f.Used.OrderBy(k => k.Key).Chunk(100))
        {
            sb.Append($"{chunk.Length} beginbfchar\n");
            foreach (var (g, cp) in chunk)
            {
                var utf16 = Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(cp));
                sb.Append($"<{g:X4}> <{Convert.ToHexString(utf16)}>\n");
            }
            sb.Append("endbfchar\n");
        }
        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return sb.ToString();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    private static string PdfTextString(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";

    internal static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
}

public sealed class PdfFont(string key, TrueTypeFont font)
{
    public string Key { get; } = key;
    public TrueTypeFont Font { get; } = font;
    /// <summary>Glyph đã dùng → mã Unicode (để ghi bảng độ rộng và ToUnicode cho phép tìm/copy chữ).</summary>
    internal Dictionary<ushort, int> Used { get; } = new();

    public string Encode(string text)
    {
        var sb = new StringBuilder();
        foreach (var rune in text.Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            var g = Font.GlyphId(rune.Value);
            Used.TryAdd(g, rune.Value);
            sb.Append(g.ToString("X4"));
        }
        return sb.ToString();
    }

    public double Measure(string text, double size) =>
        text.Normalize(NormalizationForm.FormC).EnumerateRunes().Sum(r => Font.PdfWidth(Font.GlyphId(r.Value))) * size / 1000.0;
}

public sealed class PdfPage(double width, double height)
{
    public double Width { get; } = width;
    public double Height { get; } = height;
    internal StringBuilder Content { get; } = new();

    public PdfPage Text(PdfFont font, double size, double x, double y, string text, string color = "#000000")
    {
        if (string.IsNullOrEmpty(text)) return this;
        Content.Append($"BT {Rgb(color)} rg /{font.Key} {PdfWriter.N(size)} Tf {PdfWriter.N(x)} {PdfWriter.N(y)} Td <{font.Encode(text)}> Tj ET\n");
        return this;
    }

    public PdfPage TextCentered(PdfFont font, double size, double centerX, double y, string text, string color = "#000000") =>
        Text(font, size, centerX - font.Measure(text, size) / 2, y, text, color);

    /// <summary>Thu nhỏ cỡ chữ cho vừa chiều rộng tối đa.</summary>
    public static double FitSize(PdfFont font, string text, double size, double maxWidth, double minSize = 10)
    {
        while (size > minSize && font.Measure(text, size) > maxWidth) size -= 0.5;
        return size;
    }

    /// <summary>Ngắt dòng theo từ cho vừa chiều rộng.</summary>
    public static List<string> Wrap(PdfFont font, string text, double size, double maxWidth)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (font.Measure(candidate, size) <= maxWidth || current.Length == 0) current = candidate;
            else { lines.Add(current); current = word; }
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    public PdfPage Rect(double x, double y, double w, double h, string color, double lineWidth = 1)
    {
        Content.Append($"{Rgb(color)} RG {PdfWriter.N(lineWidth)} w {PdfWriter.N(x)} {PdfWriter.N(y)} {PdfWriter.N(w)} {PdfWriter.N(h)} re S\n");
        return this;
    }

    public PdfPage FillRect(double x, double y, double w, double h, string color)
    {
        Content.Append($"{Rgb(color)} rg {PdfWriter.N(x)} {PdfWriter.N(y)} {PdfWriter.N(w)} {PdfWriter.N(h)} re f\n");
        return this;
    }

    public PdfPage Line(double x1, double y1, double x2, double y2, string color, double lineWidth = 1)
    {
        Content.Append($"{Rgb(color)} RG {PdfWriter.N(lineWidth)} w {PdfWriter.N(x1)} {PdfWriter.N(y1)} m {PdfWriter.N(x2)} {PdfWriter.N(y2)} l S\n");
        return this;
    }

    internal static string Rgb(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, null, out var v)) v = 0;
        return $"{PdfWriter.N(((v >> 16) & 255) / 255.0)} {PdfWriter.N(((v >> 8) & 255) / 255.0)} {PdfWriter.N((v & 255) / 255.0)}";
    }
}
