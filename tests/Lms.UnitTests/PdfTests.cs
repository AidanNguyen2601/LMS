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
            "Trần Thị Đào Tạo", "Giám đốc Nhân sự", false));
        var head = Encoding.ASCII.GetString(bytes, 0, 8);
        Assert.Equal("%PDF-1.7", head);
        var text = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/Type0", text);
        Assert.Contains("/Identity-H", text);
        Assert.Contains("%%EOF", text);
    }

    [Fact]
    public void Render_English_UsesEnglishTitle()
    {
        if (!Fonts.Any(File.Exists)) return;
        var renderer = new CertificatePdfRenderer(new ConfigurationBuilder().Build());
        CertificateDocument Doc(string? lang) => new("Demo", "#0f6cbd", "Security", "An", "CERT-2026-ABCD2345", new DateTime(2026, 11, 26), null, null,
            "https://lms.local/Verify?code=CERT-2026-ABCD2345", null, null, true, false, lang);
        var title = "FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Certificate CERT-2026-ABCD2345"));   // tiêu đề tài liệu (Info) mã UTF-16
        Assert.Contains(title, Encoding.Latin1.GetString(renderer.Render(Doc("en"))));
        Assert.DoesNotContain(title, Encoding.Latin1.GetString(renderer.Render(Doc(null))));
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

public class FcmProtocolTests
{
    [Fact]
    public void BuildMessage_HasTokenNotificationAndStringData_AndTruncates()
    {
        var json = Lms.Infrastructure.Push.FcmProtocol.BuildMessage("tok123", new string('T', 300), new string('B', 900), "/Learn/Course?id=1");
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var m = doc.RootElement.GetProperty("message");
        Assert.Equal("tok123", m.GetProperty("token").GetString());
        Assert.Equal(120, m.GetProperty("notification").GetProperty("title").GetString()!.Length);
        Assert.Equal(500, m.GetProperty("notification").GetProperty("body").GetString()!.Length);
        Assert.Equal("/Learn/Course?id=1", m.GetProperty("data").GetProperty("link").GetString());
        Assert.Equal("HIGH", m.GetProperty("android").GetProperty("priority").GetString());
        Assert.False(System.Text.Json.JsonDocument.Parse(Lms.Infrastructure.Push.FcmProtocol.BuildMessage("t", "a", "b", null)).RootElement.GetProperty("message").GetProperty("data").TryGetProperty("link", out _));
    }

    [Theory]
    [InlineData(404, "{}", true)]
    [InlineData(400, """{"error":{"status":"INVALID_ARGUMENT","message":"The registration token is not a valid FCM registration token"}}""", true)]
    [InlineData(404, """{"error":{"status":"NOT_FOUND","details":[{"errorCode":"UNREGISTERED"}]}}""", true)]
    [InlineData(400, """{"error":{"status":"INVALID_ARGUMENT","message":"Invalid JSON payload"}}""", false)]   // lỗi do ta gửi sai, không xoá token
    [InlineData(500, "{}", false)]
    [InlineData(429, "{}", false)]
    public void IsUnregistered(int status, string body, bool expected) => Assert.Equal(expected, Lms.Infrastructure.Push.FcmProtocol.IsUnregistered(status, body));

    [Fact]
    public void BuildJwt_IsVerifiableRs256_WithExpectedClaims()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var now = new DateTime(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);
        var jwt = Lms.Infrastructure.Push.FcmProtocol.BuildJwt("sa@proj.iam.gserviceaccount.com", "https://oauth2.googleapis.com/token", rsa, now);
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        byte[] Dec(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
        Assert.True(rsa.VerifyData(System.Text.Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Dec(parts[2]), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
        using var claims = System.Text.Json.JsonDocument.Parse(Dec(parts[1]));
        var c = claims.RootElement;
        Assert.Equal("sa@proj.iam.gserviceaccount.com", c.GetProperty("iss").GetString());
        Assert.Equal("https://www.googleapis.com/auth/firebase.messaging", c.GetProperty("scope").GetString());
        Assert.Equal(new DateTimeOffset(now).ToUnixTimeSeconds() + 3600, c.GetProperty("exp").GetInt64());
        Assert.Contains("RS256", System.Text.Encoding.UTF8.GetString(Dec(parts[0])));
    }

    [Fact]
    public void ParseServiceAccount_ReadsFields_RejectsIncomplete()
    {
        var ok = Lms.Infrastructure.Push.FcmProtocol.ParseServiceAccount("""{"project_id":"lms-1","client_email":"a@b.c","private_key":"-----BEGIN PRIVATE KEY-----\nX\n-----END PRIVATE KEY-----\n"}""");
        Assert.Equal("lms-1", ok!.ProjectId);
        Assert.Equal("https://oauth2.googleapis.com/token", ok.TokenUri);
        Assert.Null(Lms.Infrastructure.Push.FcmProtocol.ParseServiceAccount("""{"project_id":"x"}"""));
        Assert.Null(Lms.Infrastructure.Push.FcmProtocol.ParseServiceAccount("không phải json"));
        Assert.Null(Lms.Infrastructure.Push.FcmProtocol.ParseServiceAccount(null));
    }
}

public class FfmpegLadderTests
{
    [Theory]
    [InlineData(1080, "1080,720,480")]
    [InlineData(900, "720,480")]       // không phóng to lên 1080
    [InlineData(360, "360")]           // nhỏ hơn mọi mức → giữ kích thước gốc
    [InlineData(361, "360")]           // làm chẵn
    [InlineData(null, "480")]          // không dò được → mức thấp nhất
    public void Ladder_NeverUpscales(int? source, string expected) =>
        Assert.Equal(expected, string.Join(",", Lms.Infrastructure.Video.FfmpegArgs.Ladder(source, Lms.Infrastructure.Video.FfmpegArgs.DefaultRenditions)));

    [Fact]
    public void BuildHlsLadder_MasterPlaylist_VariantsAndOptionalAudio()
    {
        var withAudio = Lms.Infrastructure.Video.FfmpegArgs.BuildHlsLadder("/in/a b.mp4", "/out", [720, 480], hasAudio: true);
        Assert.Equal("/in/a b.mp4", withAudio[withAudio.IndexOf("-i") + 1]);
        Assert.Equal("[0:v:0]split=2[s0][s1];[s0]scale=-2:720[v0];[s1]scale=-2:480[v1]", withAudio[withAudio.IndexOf("-filter_complex") + 1]);
        Assert.Equal("index.m3u8", withAudio[withAudio.IndexOf("-master_pl_name") + 1]);
        Assert.Equal("v:0,a:0 v:1,a:1", withAudio[withAudio.IndexOf("-var_stream_map") + 1]);
        Assert.Equal("2800k", withAudio[withAudio.IndexOf("-b:v:0") + 1]);
        Assert.EndsWith(Path.Combine("v%v", "index.m3u8"), withAudio[^1]);
        var silent = Lms.Infrastructure.Video.FfmpegArgs.BuildHlsLadder("/in/x.mp4", "/out", [480], hasAudio: false);
        Assert.DoesNotContain("0:a:0", silent);
        Assert.Equal("v:0", silent[silent.IndexOf("-var_stream_map") + 1]);
    }

    [Fact]
    public void ParseProbe_ReadsHeightAndAudio()
    {
        Assert.Equal((1080, true), Lms.Infrastructure.Video.FfmpegArgs.ParseProbe("video,1080\naudio,\n"));
        Assert.Equal((720, false), Lms.Infrastructure.Video.FfmpegArgs.ParseProbe("video,720\n"));
        Assert.Equal((null, true), Lms.Infrastructure.Video.FfmpegArgs.ParseProbe("audio,\n"));
    }
}
