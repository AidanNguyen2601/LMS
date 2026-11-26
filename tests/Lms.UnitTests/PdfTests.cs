using System.Text;
using Lms.Infrastructure.Pdf;
using Lms.Modules.Assessment.Application;
using Microsoft.Extensions.Configuration;

namespace Lms.UnitTests;

public class CertificatePdfTests
{
    private static readonly string[] Fonts = ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", @"C:\Windows\Fonts\arial.ttf"];

    [Fact]
    public void Render_ProducesValidPdfWithEmbeddedUnicodeFont()
    {
        if (!Fonts.Any(File.Exists)) return; // máy không có font → bỏ qua
        var renderer = new CertificatePdfRenderer(new ConfigurationBuilder().Build());
        var bytes = renderer.Render(new CertificateDocument("Công ty Cổ phần Demo", "#0f6cbd", "An toàn thông tin cho nhân viên", "Nguyễn Thị Hồng Nhung",
            "CERT-2026-ABCD2345", new DateTime(2026, 11, 26), new DateTime(2027, 11, 26), 92.5m, "https://lms.local/Verify?code=CERT-2026-ABCD2345",
            "Trần Thị Đào Tạo", "Giám đốc Nhân sự", "đã hoàn thành khoá học"));
        var head = Encoding.ASCII.GetString(bytes, 0, 8);
        Assert.Equal("%PDF-1.7", head);
        var text = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/Type0", text);
        Assert.Contains("/Identity-H", text);
        Assert.Contains("%%EOF", text);
    }

    [Fact]
    public void TrueTypeFont_MapsVietnameseCharacters()
    {
        var path = Fonts.FirstOrDefault(File.Exists);
        if (path is null) return;
        var font = TrueTypeFont.Load(path);
        foreach (var ch in "ĐđƯơẠỹệ") Assert.NotEqual((ushort)0, font.GlyphId(ch));
        Assert.True(font.UnitsPerEm > 0);
    }
}
