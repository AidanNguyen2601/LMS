using Lms.Modules.Engagement.Application;
using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Text;

namespace Lms.UnitTests;

public class TextAndCsvTests
{
    [Theory]
    [InlineData("An toàn lao động 2026", "an-toan-lao-dong-2026")]
    [InlineData("Đào tạo  –  Hội nhập!", "dao-tao-hoi-nhap")]
    public void Slugify_Vietnamese(string input, string expected) => Assert.Equal(expected, TextUtil.Slugify(input));

    [Fact]
    public void Csv_QuotesNewlinesAndSemicolon()
    {
        var rows = Csv.Parse("a;b;c\n\"x;1\";\"dòng\nhai\";\"có \"\"ngoặc\"\"\"\n");
        Assert.Equal(2, rows.Count);
        Assert.Equal("x;1", rows[1][0]);
        Assert.Equal("dòng\nhai", rows[1][1]);
        Assert.Equal("có \"ngoặc\"", rows[1][2]);
    }

    [Fact]
    public void Csv_Write_HasBom_AndBlocksFormulaInjection()
    {
        var bytes = Csv.Write(["Tên"], [["=HYPERLINK(\"x\")"], [-5]]);
        Assert.Equal(0xEF, bytes[0]);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Contains("'=HYPERLINK", text);
        Assert.Contains("\n-5", text.Replace("\r", ""));
    }
}

public class OrganizationTests
{
    [Theory]
    [InlineData("Abcdefg1", true)]
    [InlineData("abcdefg1", false)]
    [InlineData("ABCDEFG1", false)]
    [InlineData("Abcdefgh", false)]
    [InlineData("Ab1", false)]
    public void PasswordPolicy(string pwd, bool valid) => Assert.Equal(valid, Lms.Modules.Organization.Application.PasswordPolicy.Validate(pwd).Count == 0);

    [Fact]
    public void TemporaryPassword_SatisfiesPolicy()
    {
        for (var i = 0; i < 50; i++) Assert.Empty(Lms.Modules.Organization.Application.PasswordPolicy.Validate(Lms.Modules.Organization.Application.PasswordPolicy.GenerateTemporary()));
    }

    [Fact]
    public void UserCsv_ParsesVietnameseHeaders_AndReportsErrors()
    {
        const string csv = "MaNV,HoTen,Email,MaPhongBan,MaChucDanh,EmailQuanLy,NgayVaoLam,TrangThai\n" +
                           "NV1,Nguyễn Văn A,a@cty.vn,IT,NV,,15/03/2025,1\n" +
                           "NV2,Trần B,khong-hop-le,IT,NV,,,1\n" +
                           "NV3,Lê C,a@cty.vn,IT,NV,,,0\n" +
                           "NV4,Phạm D,d@cty.vn,,,a@cty.vn,2026-01-02,0\n";
        var r = UserCsvImporter.Parse(csv);
        Assert.Equal(2, r.Rows.Count);
        Assert.Equal(2, r.Errors.Count);
        Assert.Equal(new DateOnly(2025, 3, 15), r.Rows[0].HireDate);
        Assert.False(r.Rows[1].Active);
        Assert.Equal("a@cty.vn", r.Rows[1].ManagerEmail);
    }
}

public class BadgeEvaluatorTests
{
    [Fact]
    public void Eligible_SkipsOwnedAndInactive()
    {
        var first = new Badge { Rule = BadgeRule.FirstCourse };
        var five = new Badge { Rule = BadgeRule.CoursesCompleted, Threshold = 5 };
        var points = new Badge { Rule = BadgeRule.PointsReached, Threshold = 100 };
        var inactive = new Badge { Rule = BadgeRule.FirstCourse, IsActive = false };
        var result = BadgeEvaluator.Eligible([first, five, points, inactive], new LearnerStats(2, 150, 0, 0), new HashSet<Guid> { first.Id });
        Assert.Single(result);
        Assert.Equal(points.Id, result[0]);
    }
}

public class ImageSnifferTests
{
    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, ".png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, ".jpg")]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' }, ".gif")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, ".webp")]
    public void Detects_KnownImages(byte[] header, string ext) =>
        Assert.Equal(ext, Lms.Modules.Organization.Application.ImageSniffer.Detect(header));

    [Fact]
    public void Rejects_SvgAndText() =>
        Assert.Null(Lms.Modules.Organization.Application.ImageSniffer.Detect("<svg onload=alert(1)>"u8));
}

public class XlsxTests
{
    private static Dictionary<string, System.Xml.Linq.XDocument> Open(byte[] bytes)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var s = e.Open(); return System.Xml.Linq.XDocument.Load(s); });
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void ColumnName_Works(int index, string expected) => Assert.Equal(expected, Lms.SharedKernel.Text.XlsxWorkbook.ColumnName(index));

    [Fact]
    public void Workbook_HasValidPartsAndTypedCells()
    {
        var bytes = new Lms.SharedKernel.Text.XlsxWorkbook()
            .AddSheet("Chi tiết", ["Họ tên", "Tiến độ", "Hạn", "Tỷ lệ"],
                [["Nguyễn Văn <A> & \"B\"", 75, new DateTime(2026, 12, 31, 17, 0, 0), 92.5m], ["=HYPERLINK(\"x\")", null, null, 0m]])
            .AddSheet("Chi tiết", ["X"], []) // trùng tên → tự đổi
            .ToBytes();
        var parts = Open(bytes);
        Assert.Contains("xl/workbook.xml", parts.Keys);
        Assert.Contains("xl/worksheets/sheet2.xml", parts.Keys);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var names = parts["xl/workbook.xml"].Descendants(ns + "sheet").Select(s => (string)s.Attribute("name")!).ToList();
        Assert.Equal(["Chi tiết", "Chi tiết (2)"], names);

        var cells = parts["xl/worksheets/sheet1.xml"].Descendants(ns + "c").ToDictionary(c => (string)c.Attribute("r")!);
        Assert.Equal("Nguyễn Văn <A> & \"B\"", cells["A2"].Value);
        Assert.Equal("75", cells["B2"].Element(ns + "v")!.Value);                    // số thật, không phải chữ
        Assert.Equal("2", (string)cells["C2"].Attribute("s")!);                       // kiểu ngày giờ
        Assert.Equal(new DateTime(2026, 12, 31, 17, 0, 0).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture), cells["C2"].Element(ns + "v")!.Value);
        Assert.Equal("inlineStr", (string)cells["A3"].Attribute("t")!);              // công thức chỉ là chữ, Excel không chạy
        Assert.NotNull(parts["xl/worksheets/sheet1.xml"].Descendants(ns + "autoFilter").SingleOrDefault());
    }

    [Fact]
    public void InvalidXmlChars_AreStripped()
    {
        var bytes = Lms.SharedKernel.Text.XlsxWorkbook.Single("S", ["A"], [["a\u0001b\u0008c"]]);
        Assert.Equal("abc", Open(bytes)["xl/worksheets/sheet1.xml"].Descendants().First(e => e.Name.LocalName == "c" && (string?)e.Attribute("r") == "A2").Value);
    }
}

public class EmailTemplateTests
{
    private static readonly Dictionary<string, string?> V = new() { ["HoTen"] = "Nguyễn <b>An</b>", ["Han"] = "31/12/2026", ["Trong"] = null };

    [Fact]
    public void Render_ReplacesKnown_BlanksUnknown_AllowsSpaces() =>
        Assert.Equal("Chào Nguyễn <b>An</b>, hạn 31/12/2026 .", EmailTemplates.Render("Chào {{HoTen}}, hạn {{ Han }} {{KhongCo}}{{Trong}}.", V));

    [Fact]
    public void ToHtml_EncodesAndKeepsParagraphs()
    {
        var html = EmailTemplates.ToHtml("Dòng 1 <script>x</script>\nDòng 2\n\nĐoạn 2");
        Assert.Equal("<p>Dòng 1 &lt;script&gt;x&lt;/script&gt;<br>Dòng 2</p><p>Đoạn 2</p>", html);
    }

    [Fact]
    public void CleanSubject_RemovesLineBreaks() =>
        Assert.Equal("A B", EmailTemplates.CleanSubject("A\r\nBcc: x@y.z".Replace("Bcc: x@y.z", "B")));

    [Fact]
    public void Layout_RejectsUnsafeColor() =>
        Assert.DoesNotContain("javascript", EmailTemplates.Layout("Org", "javascript:alert(1)", null, "", "", "https://x", ""));
}

public class RichTextTests
{
    private static readonly Lms.Infrastructure.Security.HtmlContentSanitizer S = new();

    [Theory]
    [InlineData("<p>a<script>alert(1)</script></p>", "<p>a</p>")]
    [InlineData("<p onclick=\"x()\">a</p>", "<p>a</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">x</a>", "<a>x</a>")]
    [InlineData("<iframe src=\"https://evil\"></iframe><p>ok</p>", "<p>ok</p>")]
    [InlineData("<p style=\"position:fixed\" class=\"x\">a</p>", "<p>a</p>")]
    [InlineData("<img src=\"x\" onerror=\"alert(1)\">", "<img src=\"x\">")]
    public void Sanitizer_RemovesDangerousContent(string input, string expected) => Assert.Equal(expected, S.Sanitize(input));

    [Fact]
    public void Sanitizer_KeepsFormatting_AndHardensBlankLinks()
    {
        var html = S.Sanitize("<h2>T</h2><p><strong>b</strong> <em>i</em> <a href=\"https://x.vn\" target=\"_blank\">l</a></p><ul><li>1</li></ul>");
        Assert.Contains("<h2>T</h2>", html);
        Assert.Contains("<strong>b</strong>", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
        Assert.Contains("<ul><li>1</li></ul>", html);
    }

    [Fact]
    public void Clean_ConvertsLegacyPlainText_AndEncodes() =>
        Assert.Equal("<p>Nếu 1 &lt; 2 &amp; 3<br>Dòng 2</p><p>Đoạn 2</p>", Lms.SharedKernel.Text.RichText.Clean("Nếu 1 < 2 & 3\nDòng 2\n\nĐoạn 2", S));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("<p><br></p>")]
    public void Clean_EmptyContent_IsNull(string? input) => Assert.Null(Lms.SharedKernel.Text.RichText.Clean(input, S));

    [Fact]
    public void IsHtml_DetectsTags() => Assert.True(Lms.SharedKernel.Text.RichText.IsHtml("x <p>y</p>"));

    [Fact]
    public void IsHtml_PlainComparisonIsNotHtml() => Assert.False(Lms.SharedKernel.Text.RichText.IsHtml("a < b và c > d"));
}

public class TotpTests
{
    private static readonly byte[] RfcSecret = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
    private static DateTime At(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;

    [Theory] // RFC 6238 phụ lục B (SHA1, 8 chữ số)
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    public void Code_MatchesRfcVectors(long unix, string expected) =>
        Assert.Equal(expected, Lms.Modules.Organization.Application.Totp.Code(RfcSecret, Lms.Modules.Organization.Application.Totp.StepAt(At(unix)), 8));

    [Fact]
    public void Verify_AllowsOneStepDrift_RejectsReplayAndGarbage()
    {
        var now = At(1_800_000_000);
        var step = Lms.Modules.Organization.Application.Totp.StepAt(now);
        var prev = Lms.Modules.Organization.Application.Totp.Code(RfcSecret, step - 1);
        Assert.Equal(step - 1, Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, prev, now));
        Assert.Equal(step - 1, Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, prev[..3] + " " + prev[3..], now)); // cho phép dấu cách
        Assert.Null(Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, prev, now, lastUsedStep: step - 1));          // dùng lại
        Assert.Null(Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, Lms.Modules.Organization.Application.Totp.Code(RfcSecret, step - 3), now));
        Assert.Null(Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, "12345", now));
        Assert.Null(Lms.Modules.Organization.Application.Totp.Verify(RfcSecret, null, now));
    }

    [Theory] // RFC 4648
    [InlineData("foobar", "MZXW6YTBOI")]
    [InlineData("f", "MY")]
    [InlineData("fooba", "MZXW6YTB")]
    public void Base32_RoundTrip(string text, string b32)
    {
        Assert.Equal(b32, Lms.Modules.Organization.Application.Totp.ToBase32(System.Text.Encoding.ASCII.GetBytes(text)));
        Assert.Equal(text, System.Text.Encoding.ASCII.GetString(Lms.Modules.Organization.Application.Totp.FromBase32(b32.ToLowerInvariant() + "==")));
    }

    [Fact]
    public void RecoveryCodes_AreUnique_AndHashIgnoresFormatting()
    {
        var codes = Lms.Modules.Organization.Application.Totp.NewRecoveryCodes();
        Assert.Equal(10, codes.Distinct().Count());
        Assert.Matches("^[a-z2-9]{4}-[a-z2-9]{4}$", codes[0]);
        Assert.Equal(Lms.Modules.Organization.Application.Totp.HashRecoveryCode("abcd-efgh"), Lms.Modules.Organization.Application.Totp.HashRecoveryCode(" ABCDEFGH "));
    }

    [Fact]
    public void ProvisioningUri_HasSecretAndIssuer()
    {
        var uri = Lms.Modules.Organization.Application.Totp.ProvisioningUri("Công ty A", "an@a.vn", RfcSecret);
        Assert.StartsWith("otpauth://totp/", uri);
        Assert.Contains("secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", uri);
        Assert.Contains("issuer=C%C3%B4ng%20ty%20A", uri);
    }
}
