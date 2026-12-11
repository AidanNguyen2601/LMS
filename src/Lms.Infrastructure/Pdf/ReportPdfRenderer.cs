using Lms.SharedKernel.Abstractions;

namespace Lms.Infrastructure.Pdf;

/// <summary>
/// Báo cáo bảng A4 ngang: tiêu đề, dòng tóm tắt, một hoặc nhiều bảng. Ô dài tự xuống dòng (tối đa 3 dòng, quá thì cắt "…"),
/// sang trang tự lặp lại dòng tiêu đề cột, chân trang "Trang x/y".
/// </summary>
public sealed class ReportPdfRenderer(PdfFonts fonts) : IReportPdfRenderer
{
    private const double W = 841.89, H = 595.28, Margin = 36, Bottom = 44;
    private const double FontSize = 8, HeaderSize = 8, LineHeight = 10.5, CellPadX = 4, CellPadY = 4;
    private const int MaxLines = 3;
    private const string Ink = "#1f2933", Muted = "#5f6b7a", Zebra = "#f3f6fa", Grid = "#d5dce6";

    public byte[] Render(PdfReport report)
    {
        var (regularFont, boldFont) = fonts.Get();
        var pdf = new PdfWriter { Title = report.Title };
        var regular = pdf.AddFont(regularFont);
        var bold = pdf.AddFont(boldFont);
        var pages = new List<PdfPage>();
        PdfPage NewPage() { var p = pdf.AddPage(W, H); pages.Add(p); return p; }

        var page = NewPage();
        var y = H - Margin;
        page.FillRect(Margin, y - 3, W - 2 * Margin, 3, report.AccentColor);
        y -= 24;
        page.Text(bold, 16, Margin, y, report.Title, Ink);
        y -= 16;
        if (!string.IsNullOrWhiteSpace(report.Subtitle)) { page.Text(regular, 9, Margin, y, report.Subtitle!, Muted); y -= 16; }
        foreach (var line in report.SummaryLines) { page.Text(regular, 10, Margin, y, line, Ink); y -= 14; }
        y -= 6;

        var tableWidth = W - 2 * Margin;
        foreach (var table in report.Tables)
        {
            var totalWeight = table.Columns.Sum(c => Math.Max(0.1, c.Weight));
            var widths = table.Columns.Select(c => tableWidth * Math.Max(0.1, c.Weight) / totalWeight).ToArray();
            var headerLines = table.Columns.Select((c, i) => Fit(bold, c.Header, HeaderSize, widths[i] - 2 * CellPadX)).ToArray();
            var headerHeight = headerLines.Max(l => l.Count) * LineHeight + 2 * CellPadY;

            // Tiêu đề mục + dòng tiêu đề cột phải nằm cùng trang với ít nhất một dòng dữ liệu
            var needed = (table.Heading is null ? 0 : 20) + headerHeight + LineHeight + 2 * CellPadY;
            if (y - needed < Bottom) { page = NewPage(); y = H - Margin; }
            if (table.Heading is not null) { y -= 4; page.Text(bold, 11, Margin, y - 10, table.Heading, report.AccentColor); y -= 20; }

            void DrawHeader()
            {
                page.FillRect(Margin, y - headerHeight, tableWidth, headerHeight, report.AccentColor);
                var x = Margin;
                for (var c = 0; c < widths.Length; c++)
                {
                    DrawLines(page, bold, HeaderSize, headerLines[c], x, y, widths[c], table.Columns[c].AlignRight, "#ffffff");
                    x += widths[c];
                }
                y -= headerHeight;
            }

            DrawHeader();
            if (table.Rows.Count == 0)
            {
                page.Text(regular, FontSize, Margin + CellPadX, y - CellPadY - FontSize, "Không có dữ liệu.", Muted);
                y -= LineHeight + 2 * CellPadY;
            }
            for (var r = 0; r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                var cells = widths.Select((w, c) => Fit(regular, c < row.Count ? row[c] ?? "" : "", FontSize, w - 2 * CellPadX)).ToArray();
                var rowHeight = Math.Max(1, cells.Max(l => l.Count)) * LineHeight + 2 * CellPadY;
                if (y - rowHeight < Bottom)
                {
                    page = NewPage();
                    y = H - Margin;
                    DrawHeader();
                }
                if (r % 2 == 1) page.FillRect(Margin, y - rowHeight, tableWidth, rowHeight, Zebra);
                var x = Margin;
                for (var c = 0; c < widths.Length; c++)
                {
                    DrawLines(page, regular, FontSize, cells[c], x, y, widths[c], table.Columns[c].AlignRight, Ink);
                    x += widths[c];
                }
                page.Line(Margin, y - rowHeight, Margin + tableWidth, y - rowHeight, Grid, 0.4);
                y -= rowHeight;
            }
            y -= 14;
        }

        for (var i = 0; i < pages.Count; i++)
        {
            var footer = $"Trang {i + 1}/{pages.Count}";
            pages[i].Text(regular, 8, W - Margin - regular.Measure(footer, 8), 22, footer, Muted);
            pages[i].Text(regular, 8, Margin, 22, report.Title, Muted);
        }
        return pdf.Build();
    }

    private static void DrawLines(PdfPage page, PdfFont font, double size, List<string> lines, double x, double top, double width, bool right, string color)
    {
        var ty = top - CellPadY - size;
        foreach (var line in lines)
        {
            var tx = right ? x + width - CellPadX - font.Measure(line, size) : x + CellPadX;
            page.Text(font, size, tx, ty, line, color);
            ty -= LineHeight;
        }
    }

    /// <summary>Ngắt dòng cho vừa ô; từ quá dài bị cắt; quá MaxLines dòng thì cắt và thêm "…".</summary>
    internal static List<string> Fit(PdfFont font, string text, double size, double maxWidth)
    {
        var lines = new List<string>();
        foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
            foreach (var l in PdfPage.Wrap(font, para, size, maxWidth)) lines.Add(Truncate(font, l, size, maxWidth));
        if (lines.Count > MaxLines)
        {
            lines = lines.Take(MaxLines).ToList();
            lines[^1] = Truncate(font, lines[^1] + "…", size, maxWidth, force: true);
        }
        return lines;
    }

    private static string Truncate(PdfFont font, string s, double size, double maxWidth, bool force = false)
    {
        if (!force && font.Measure(s, size) <= maxWidth) return s;
        var t = s.TrimEnd('…');
        while (t.Length > 0 && font.Measure(t + "…", size) > maxWidth) t = t[..^1];
        return t + "…";
    }
}
