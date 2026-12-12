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

public class QrCodeTests
{
    [Fact]
    public void Matrix_IsSquare_WithFinderPatternInsideQuietZone()
    {
        var m = Lms.Infrastructure.Qr.QrCodes.Matrix("https://lms.local/Verify?code=CERT-2026-ABCD2345");
        var n = m.GetLength(0);
        Assert.Equal(n, m.GetLength(1));
        Assert.True(n >= 21 + 8);
        Assert.False(m[0, 0]);          // viền trắng
        Assert.True(m[4, 4]);           // góc ô định vị trên-trái
        Assert.True(m[4, 10]);
        Assert.False(m[5, 5]);          // vòng trắng bên trong ô định vị
    }

    [Fact]
    public void Svg_ContainsPath()
    {
        var svg = Lms.Infrastructure.Qr.QrCodes.Svg("otpauth://totp/LMS:a@b.vn?secret=ABC", 160);
        Assert.StartsWith("<svg", svg);
        Assert.Contains("<path", svg);
        Assert.Contains("width=\"160\"", svg);
    }
}

public class FfmpegArgsTests
{
    [Fact]
    public void BuildHls_UsesArgumentListWithoutShell_AndOptionalAudio()
    {
        var args = Lms.Infrastructure.Video.FfmpegArgs.BuildHls("/data/files/t/lessons/bài giảng; rm -rf x.mp4", "/data/files/t/hls/abc");
        Assert.Equal("/data/files/t/lessons/bài giảng; rm -rf x.mp4", args[args.IndexOf("-i") + 1]); // một tham số nguyên vẹn, không bị tách/chạy qua shell
        Assert.Contains("0:a:0?", args);                       // video không có âm thanh vẫn chuyển được
        Assert.Contains("hls", args);
        Assert.Contains("vod", args);
        Assert.Contains("scale=-2:'min(720,ih)'", args);        // tối đa 720p, chiều rộng chẵn, không phóng to
        Assert.EndsWith("index.m3u8", args[^1]);
        Assert.Contains(args, a => a.EndsWith("seg_%05d.ts"));
    }
}
