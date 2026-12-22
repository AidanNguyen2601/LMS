using System.Globalization;
using Lms.Modules.Assessment.Application;
using Microsoft.Extensions.Configuration;

namespace Lms.Infrastructure.Pdf;

/// <summary>Chứng chỉ A4 ngang. Font: Certificates:FontRegular / FontBold, mặc định DejaVu Sans (Docker cài sẵn) hoặc Arial (Windows).</summary>
public sealed class CertificatePdfRenderer(PdfFonts fonts) : ICertificateRenderer
{
    /// <summary>Cho test: tự tạo bộ font từ cấu hình.</summary>
    public CertificatePdfRenderer(IConfiguration config) : this(new PdfFonts(config)) { }

    /// <summary>Nhãn in sẵn theo ngôn ngữ người nhận chứng chỉ (dữ liệu như tên khoá, tên người giữ nguyên).</summary>
    private sealed record Labels(string Doc, string Heading, string Sub, string AwardedTo, string Score, string Issued, string ValidUntil, string NoExpiry,
        string Code, string Verify, string Scan, string Revoked, string Course, string Path, CultureInfo Number);

    private static readonly Labels Vi = new("Chứng chỉ", "CHỨNG NHẬN", "HOÀN THÀNH ĐÀO TẠO", "Trao cho", "Kết quả: {0} điểm", "Ngày cấp: {0}", "Hiệu lực đến: {0}",
        "Hiệu lực: không thời hạn", "Mã chứng chỉ: {0}", "Tra cứu: {0}", "Quét để kiểm tra", "ĐÃ THU HỒI", "đã hoàn thành khoá học", "đã hoàn thành lộ trình đào tạo",
        CultureInfo.GetCultureInfo("vi-VN"));

    private static readonly Labels En = new("Certificate", "CERTIFICATE", "OF TRAINING COMPLETION", "Awarded to", "Score: {0} points", "Issued: {0}", "Valid until: {0}",
        "Valid: no expiry", "Certificate ID: {0}", "Verify: {0}", "Scan to verify", "REVOKED", "for completing the course", "for completing the learning path",
        CultureInfo.GetCultureInfo("en-GB"));

    public byte[] Render(CertificateDocument d)
    {
        var (regularFont, boldFont) = fonts.Get();
        var L = Lms.SharedKernel.Abstractions.UiLanguages.IsEnglish(d.Language) ? En : Vi;
        var pdf = new PdfWriter { Title = $"{L.Doc} {d.Code}" };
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
        page.TextCentered(bold, 40, cx, H - 150, L.Heading, ink);
        page.TextCentered(regular, 15, cx, H - 176, L.Sub, muted);
        page.Line(cx - 60, H - 192, cx + 60, H - 192, accent, 1.5);

        page.TextCentered(regular, 14, cx, H - 228, L.AwardedTo, muted);
        var nameSize = PdfPage.FitSize(bold, d.RecipientName, 32, W - 200, 18);
        page.TextCentered(bold, nameSize, cx, H - 266, d.RecipientName, ink);
        page.TextCentered(regular, 14, cx, H - 298, d.IsPath ? L.Path : L.Course, muted);

        var titleLines = PdfPage.Wrap(bold, d.Title, 20, W - 220);
        var y = H - 330;
        foreach (var line in titleLines.Take(2)) { page.TextCentered(bold, 20, cx, y, line, accent); y -= 26; }
        if (d.Score is { } score)
            page.TextCentered(regular, 12, cx, y - 4, string.Format(L.Score, score.ToString("0.##", L.Number)), muted);

        // Thông tin cấp và tra cứu (trái)
        var left = 70.0;
        page.Text(regular, 11, left, 150, string.Format(L.Issued, d.IssuedAtLocal.ToString("dd/MM/yyyy")), ink);
        page.Text(regular, 11, left, 132, d.ExpiresAtLocal is { } exp ? string.Format(L.ValidUntil, exp.ToString("dd/MM/yyyy")) : L.NoExpiry, ink);
        page.Text(bold, 11, left, 114, string.Format(L.Code, d.Code), ink);
        page.Text(regular, 9, left, 96, string.Format(L.Verify, d.VerifyUrl), muted);

        // Ký tên (phải)
        var sx = W - 200.0;
        if (!string.IsNullOrWhiteSpace(d.SignerTitle)) page.TextCentered(bold, 12, sx, 150, d.SignerTitle!, ink);
        page.Line(sx - 90, 108, sx + 90, 108, muted, 0.6);
        if (!string.IsNullOrWhiteSpace(d.SignerName)) page.TextCentered(regular, 12, sx, 90, d.SignerName!, ink);

        // Mã QR tra cứu (giữa, phía dưới): quét bằng điện thoại → mở trang /Verify
        DrawQr(page, d.VerifyUrl, cx - 40, 62, 80);
        page.TextCentered(regular, 8, cx, 52, L.Scan, muted);

        if (d.Revoked)
        {
            page.Rect(W - 230, H - 150, 168, 36, "#c92a2a", 2.5);
            page.TextCentered(bold, 18, W - 146, H - 138, L.Revoked, "#c92a2a");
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
