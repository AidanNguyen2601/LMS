using System.Globalization;
using Lms.Modules.Assessment.Application;
using Microsoft.Extensions.Configuration;

namespace Lms.Infrastructure.Pdf;

/// <summary>Chứng chỉ A4 ngang. Font: Certificates:FontRegular / FontBold, mặc định DejaVu Sans (Docker cài sẵn) hoặc Arial (Windows).</summary>
public sealed class CertificatePdfRenderer(IConfiguration config) : ICertificateRenderer
{
    private static readonly string[] RegularCandidates =
        ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", @"C:\Windows\Fonts\arial.ttf", "/Library/Fonts/Arial.ttf", "/System/Library/Fonts/Supplemental/Arial.ttf"];
    private static readonly string[] BoldCandidates =
        ["/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", @"C:\Windows\Fonts\arialbd.ttf", "/Library/Fonts/Arial Bold.ttf", "/System/Library/Fonts/Supplemental/Arial Bold.ttf"];
    private (TrueTypeFont Regular, TrueTypeFont Bold)? _fonts;
    private readonly object _lock = new();

    private (TrueTypeFont Regular, TrueTypeFont Bold) Fonts()
    {
        lock (_lock)
        {
            if (_fonts is { } f) return f;
            string Pick(string? configured, string[] candidates) =>
                (configured is { Length: > 0 } ? [configured, .. candidates] : candidates).FirstOrDefault(File.Exists)
                ?? throw new FileNotFoundException("Không tìm thấy font TrueType để in chứng chỉ. Cấu hình Certificates:FontRegular / Certificates:FontBold.");
            var regular = TrueTypeFont.Load(Pick(config["Certificates:FontRegular"], RegularCandidates));
            var bold = TrueTypeFont.Load(Pick(config["Certificates:FontBold"], BoldCandidates));
            _fonts = (regular, bold);
            return _fonts.Value;
        }
    }

    public byte[] Render(CertificateDocument d)
    {
        var (regularFont, boldFont) = Fonts();
        var pdf = new PdfWriter { Title = $"Chứng chỉ {d.Code}" };
        var regular = pdf.AddFont(regularFont);
        var bold = pdf.AddFont(boldFont);
        const double W = 841.89, H = 595.28, cx = W / 2;
        var accent = d.AccentColor;
        const string ink = "#1f2933", muted = "#5f6b7a";
        var page = pdf.AddPage(W, H);

        // Khung viền đôi
        page.Rect(22, 22, W - 44, H - 44, accent, 3).Rect(32, 32, W - 64, H - 64, accent, 0.8);
        page.FillRect(32, H - 92, W - 64, 4, accent);

        page.TextCentered(bold, 15, cx, H - 72, d.OrganizationName.ToUpper(CultureInfo.GetCultureInfo("vi-VN")), accent);
        page.TextCentered(bold, 40, cx, H - 150, "CHỨNG NHẬN", ink);
        page.TextCentered(regular, 15, cx, H - 176, "HOÀN THÀNH ĐÀO TẠO", muted);
        page.Line(cx - 60, H - 192, cx + 60, H - 192, accent, 1.5);

        page.TextCentered(regular, 14, cx, H - 228, "Trao cho", muted);
        var nameSize = PdfPage.FitSize(bold, d.RecipientName, 32, W - 200, 18);
        page.TextCentered(bold, nameSize, cx, H - 266, d.RecipientName, ink);
        page.TextCentered(regular, 14, cx, H - 298, d.SourceLabel, muted);

        var titleLines = PdfPage.Wrap(bold, d.Title, 20, W - 220);
        var y = H - 330;
        foreach (var line in titleLines.Take(2)) { page.TextCentered(bold, 20, cx, y, line, accent); y -= 26; }
        if (d.Score is { } score)
            page.TextCentered(regular, 12, cx, y - 4, $"Kết quả: {score.ToString("0.##", CultureInfo.GetCultureInfo("vi-VN"))} điểm", muted);

        // Thông tin cấp và tra cứu (trái)
        var left = 70.0;
        page.Text(regular, 11, left, 150, $"Ngày cấp: {d.IssuedAtLocal:dd/MM/yyyy}", ink);
        page.Text(regular, 11, left, 132, d.ExpiresAtLocal is { } exp ? $"Hiệu lực đến: {exp:dd/MM/yyyy}" : "Hiệu lực: không thời hạn", ink);
        page.Text(bold, 11, left, 114, $"Mã chứng chỉ: {d.Code}", ink);
        page.Text(regular, 9, left, 96, $"Tra cứu: {d.VerifyUrl}", muted);

        // Ký tên (phải)
        var sx = W - 200.0;
        if (!string.IsNullOrWhiteSpace(d.SignerTitle)) page.TextCentered(bold, 12, sx, 150, d.SignerTitle!, ink);
        page.Line(sx - 90, 108, sx + 90, 108, muted, 0.6);
        if (!string.IsNullOrWhiteSpace(d.SignerName)) page.TextCentered(regular, 12, sx, 90, d.SignerName!, ink);

        // Mã QR tra cứu (giữa, phía dưới): quét bằng điện thoại → mở trang /Verify
        DrawQr(page, d.VerifyUrl, cx - 40, 62, 80);
        page.TextCentered(regular, 8, cx, 52, "Quét để kiểm tra", muted);

        if (d.Revoked)
        {
            page.Rect(W - 230, H - 150, 168, 36, "#c92a2a", 2.5);
            page.TextCentered(bold, 18, W - 146, H - 138, "ĐÃ THU HỒI", "#c92a2a");
        }
        return pdf.Build();
    }

    /// <summary>Vẽ QR bằng các hình chữ nhật đặc (gộp ô đen liền nhau theo hàng cho file nhỏ).</summary>
    internal static void DrawQr(PdfPage page, string text, double x, double y, double size)
    {
        var m = Qr.QrCodes.Matrix(text);
        var n = m.GetLength(0);
        var cell = size / n;
        page.FillRect(x, y, size, size, "#ffffff");
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                if (!m[r, c]) continue;
                var start = c;
                while (c + 1 < n && m[r, c + 1]) c++;
                // PDF: gốc toạ độ ở dưới-trái → hàng 0 của QR nằm trên cùng
                page.FillRect(x + start * cell, y + size - (r + 1) * cell, (c - start + 1) * cell, cell, "#000000");
            }
    }
}
