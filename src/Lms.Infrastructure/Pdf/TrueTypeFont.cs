using System.Buffers.Binary;

namespace Lms.Infrastructure.Pdf;

/// <summary>
/// Đọc tối thiểu file TrueType (.ttf) để nhúng vào PDF: bảng cmap (ký tự → glyph), độ rộng glyph, thông số font.
/// Đủ cho tiếng Việt có dấu với font như DejaVu Sans, Noto Sans, Arial.
/// </summary>
public sealed class TrueTypeFont
{
    public byte[] Data { get; }
    public string Name { get; }
    public int UnitsPerEm { get; private set; }
    public short Ascent { get; private set; }
    public short Descent { get; private set; }
    public short CapHeight { get; private set; }
    public short XMin { get; private set; }
    public short YMin { get; private set; }
    public short XMax { get; private set; }
    public short YMax { get; private set; }
    private ushort[] _advance = [];
    private readonly Dictionary<int, ushort> _cmap = new();
    private readonly Dictionary<string, (int Offset, int Length)> _tables = new();

    private TrueTypeFont(byte[] data, string name)
    {
        Data = data;
        Name = name;
        Parse();
    }

    public static TrueTypeFont Load(string path)
    {
        var stem = new string(Path.GetFileNameWithoutExtension(path).Where(char.IsLetterOrDigit).ToArray());
        return new TrueTypeFont(File.ReadAllBytes(path), stem.Length > 0 ? stem : "EmbeddedFont");
    }

    public ushort GlyphId(int codePoint) => _cmap.TryGetValue(codePoint, out var g) ? g : (ushort)0;

    public int AdvanceWidth(ushort glyph) => _advance.Length == 0 ? UnitsPerEm / 2 : _advance[Math.Min(glyph, _advance.Length - 1)];

    /// <summary>Độ rộng theo đơn vị PDF (1/1000 em).</summary>
    public int PdfWidth(ushort glyph) => (int)Math.Round(AdvanceWidth(glyph) * 1000.0 / UnitsPerEm);

    public int Scale(int v) => (int)Math.Round(v * 1000.0 / UnitsPerEm);

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16BigEndian(Data.AsSpan(o, 2));
    private short I16(int o) => BinaryPrimitives.ReadInt16BigEndian(Data.AsSpan(o, 2));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(Data.AsSpan(o, 4));

    private void Parse()
    {
        var numTables = U16(4);
        for (var i = 0; i < numTables; i++)
        {
            var rec = 12 + i * 16;
            var tag = System.Text.Encoding.ASCII.GetString(Data, rec, 4);
            _tables[tag] = ((int)U32(rec + 8), (int)U32(rec + 12));
        }
        var head = Table("head");
        UnitsPerEm = U16(head + 18);
        XMin = I16(head + 36); YMin = I16(head + 38); XMax = I16(head + 40); YMax = I16(head + 42);
        var hhea = Table("hhea");
        Ascent = I16(hhea + 4);
        Descent = I16(hhea + 6);
        var numberOfHMetrics = U16(hhea + 34);
        var numGlyphs = U16(Table("maxp") + 4);
        CapHeight = Ascent;
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(os2.Offset) >= 2) CapHeight = I16(os2.Offset + 88);

        var hmtx = Table("hmtx");
        _advance = new ushort[numGlyphs];
        ushort last = 0;
        for (var g = 0; g < numGlyphs; g++)
        {
            if (g < numberOfHMetrics) last = U16(hmtx + g * 4);
            _advance[g] = last;
        }
        ParseCmap(Table("cmap"));
    }

    private int Table(string tag) => _tables.TryGetValue(tag, out var t) ? t.Offset : throw new InvalidDataException($"Font thiếu bảng {tag}.");

    private void ParseCmap(int cmap)
    {
        var count = U16(cmap + 2);
        int? format12 = null, format4 = null;
        for (var i = 0; i < count; i++)
        {
            var rec = cmap + 4 + i * 8;
            var platform = U16(rec);
            var encoding = U16(rec + 2);
            var offset = cmap + (int)U32(rec + 4);
            var format = U16(offset);
            if (format == 12 && (platform == 3 && encoding == 10 || platform == 0)) format12 ??= offset;
            if (format == 4 && (platform == 3 && encoding == 1 || platform == 0)) format4 ??= offset;
        }
        if (format12 is { } f12)
        {
            var groups = (int)U32(f12 + 12);
            for (var i = 0; i < groups; i++)
            {
                var g = f12 + 16 + i * 12;
                uint start = U32(g), end = U32(g + 4), glyph = U32(g + 8);
                for (var c = start; c <= end && c - start < 0x10000; c++) _cmap[(int)c] = (ushort)(glyph + (c - start));
            }
            return;
        }
        if (format4 is not { } f4) throw new InvalidDataException("Font không có bảng cmap Unicode.");
        var segX2 = U16(f4 + 6);
        var segCount = segX2 / 2;
        var endCodes = f4 + 14;
        var startCodes = endCodes + segX2 + 2;
        var idDeltas = startCodes + segX2;
        var idRangeOffsets = idDeltas + segX2;
        for (var s = 0; s < segCount; s++)
        {
            int end = U16(endCodes + s * 2), start = U16(startCodes + s * 2);
            var delta = I16(idDeltas + s * 2);
            var rangeOffsetPos = idRangeOffsets + s * 2;
            var rangeOffset = U16(rangeOffsetPos);
            for (var c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph;
                if (rangeOffset == 0) glyph = (c + delta) & 0xFFFF;
                else
                {
                    var addr = rangeOffsetPos + rangeOffset + (c - start) * 2;
                    if (addr + 2 > Data.Length) continue;
                    glyph = U16(addr);
                    if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                }
                if (glyph != 0) _cmap[c] = (ushort)glyph;
            }
        }
    }
}
