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

public class LibreOfficeArgsTests
{
    [Fact]
    public void BuildPdf_UsesOwnProfileAndKeepsPathsIntact()
    {
        var args = Lms.Infrastructure.Documents.LibreOfficeArgs.BuildPdf("/tmp/lms conv/profile", "/tmp/lms conv/out", "/tmp/lms conv/input.docx");
        Assert.Contains("--headless", args);
        Assert.Contains(args, a => a.StartsWith("-env:UserInstallation=file:///") && a.Contains("lms%20conv"));   // hồ sơ riêng, đường dẫn có dấu cách vẫn đúng
        Assert.Equal("pdf", args[args.IndexOf("--convert-to") + 1]);
        Assert.Equal("/tmp/lms conv/out", args[args.IndexOf("--outdir") + 1]);
        Assert.Equal("/tmp/lms conv/input.docx", args[^1]);
    }
}

public class MeetingParsersTests
{
    [Fact]
    public void Zoom_Participants_Parse_WithPaging()
    {
        // Dạng JSON theo tài liệu GET /report/meetings/{meetingId}/participants
        const string json = """
            {"page_size":300,"next_page_token":"abc123","total_records":3,"participants":[
              {"id":"x1","user_id":"u1","name":"An","user_email":"an@demo.vn","join_time":"2026-12-12T08:00:00Z","leave_time":"2026-12-12T08:30:00Z","duration":1800},
              {"id":"x2","user_id":"","name":"Khách","user_email":"","join_time":"2026-12-12T08:05:00Z","leave_time":"2026-12-12T08:10:00Z","duration":300}]}
            """;
        var list = Lms.Infrastructure.Meetings.MeetingParsers.ZoomParticipants(json, out var next);
        Assert.Equal("abc123", next);
        Assert.Equal(2, list.Count);
        Assert.Equal(new Lms.Modules.Training.Application.ParticipantRecord("an@demo.vn", "An", 1800), list[0]);
        Assert.Equal("", list[1].Email);
        Lms.Infrastructure.Meetings.MeetingParsers.ZoomParticipants("""{"participants":[],"next_page_token":""}""", out var end);
        Assert.Equal("", end);
        Lms.Infrastructure.Meetings.MeetingParsers.ZoomParticipants("""{}""", out var none);
        Assert.Null(none);
    }

    [Fact]
    public void Teams_Reports_Parse()
    {
        // Dạng JSON theo tài liệu Graph: attendanceReports và attendanceReport?$expand=attendanceRecords
        const string list = """{"value":[{"id":"r1","totalParticipantCount":2},{"id":"r2"}]}""";
        Assert.Equal(["r1", "r2"], Lms.Infrastructure.Meetings.MeetingParsers.TeamsReportIds(list));
        Assert.Empty(Lms.Infrastructure.Meetings.MeetingParsers.TeamsReportIds("""{"value":[]}"""));
        const string report = """
            {"id":"r1","attendanceRecords":[
              {"emailAddress":"binh@demo.vn","totalAttendanceInSeconds":2400,"role":"Attendee","identity":{"displayName":"Bình"}},
              {"emailAddress":null,"totalAttendanceInSeconds":120,"identity":{"displayName":"Ẩn danh"}}]}
            """;
        var recs = Lms.Infrastructure.Meetings.MeetingParsers.TeamsAttendance(report);
        Assert.Equal(new Lms.Modules.Training.Application.ParticipantRecord("binh@demo.vn", "Bình", 2400), recs[0]);
        Assert.Null(recs[1].Email);
        Assert.Equal(120, recs[1].DurationSeconds);
    }
}
