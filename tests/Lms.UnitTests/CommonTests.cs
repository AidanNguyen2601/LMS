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
    public void Sanitizer_KeepsUploadedImageAndTable_DropsStyleAndScriptUrl()
    {
        var html = S.Sanitize("<table><thead><tr><th>A</th></tr></thead><tbody><tr><td colspan=\"2\" style=\"x:y\">1</td></tr></tbody></table><img src=\"/files/editor/abc/x_img.png\" alt=\"Sơ đồ\"><img src=\"javascript:alert(1)\">");
        Assert.Contains("<th>A</th>", html);
        Assert.Contains("colspan=\"2\"", html);
        Assert.DoesNotContain("style", html);
        Assert.Contains("src=\"/files/editor/abc/x_img.png\"", html);
        Assert.Contains("alt=\"Sơ đồ\"", html);
        Assert.DoesNotContain("javascript", html);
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

public class ScimParserTests
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void ParseUser_EntraStyle_WithEnterpriseExtension()
    {
        var d = Lms.Modules.Organization.Application.Scim.ScimParser.ParseUser(J("""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],
             "userName":"An.Nguyen@congty.vn","name":{"givenName":"An","familyName":"Nguyễn"},"displayName":"Nguyễn Văn An","active":true,
             "emails":[{"value":"an.nguyen@congty.vn","type":"work","primary":true},{"value":"an@gmail.com","type":"home"}],
             "title":"Kỹ sư","phoneNumbers":[{"value":"0901234567","type":"work"}],
             "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"NV001","department":"Phòng Công nghệ","manager":{"value":"3f0c2a7e-1b7d-4a53-9a5f-5d2f7f0a1111","displayName":"Sếp"}}}
            """));
        Assert.Equal("Nguyễn Văn An", d.FullName);
        Assert.Equal("an.nguyen@congty.vn", d.LoginEmail);
        Assert.True(d.Active);
        Assert.Equal("Kỹ sư", d.Title);
        Assert.Equal("0901234567", d.Phone);
        Assert.Equal("NV001", d.EmployeeNumber);
        Assert.Equal("Phòng Công nghệ", d.Department);
        Assert.Equal("3f0c2a7e-1b7d-4a53-9a5f-5d2f7f0a1111", d.ManagerId);
    }

    [Fact]
    public void ParseUser_FallsBackToNames_AndUserNameEmail()
    {
        var d = Lms.Modules.Organization.Application.Scim.ScimParser.ParseUser(J("""{"userName":"b@x.vn","name":{"givenName":"Bình","familyName":"Vũ"}}"""));
        Assert.Equal("Bình Vũ", d.FullName);
        Assert.Equal("b@x.vn", d.LoginEmail);
        Assert.Null(Lms.Modules.Organization.Application.Scim.ScimParser.ParseUser(J("""{"userName":"khong-phai-email"}""")).LoginEmail);
    }

    [Fact]
    public void Patch_EntraOperations_StringBoolean_PathsAndNoPath()
    {
        var d = new Lms.Modules.Organization.Application.Scim.ScimUserData();
        Lms.Modules.Organization.Application.Scim.ScimParser.ApplyPatch(J("""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
              {"op":"Replace","path":"active","value":"False"},
              {"op":"Replace","path":"emails[type eq \"work\"].value","value":"moi@x.vn"},
              {"op":"Replace","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department","value":"Nhân sự"},
              {"op":"add","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager","value":{"value":"11111111-1111-1111-1111-111111111111"}},
              {"op":"Replace","value":{"displayName":"Tên Mới","title":"Trưởng nhóm"}},
              {"op":"Remove","path":"phoneNumbers"},
              {"op":"Replace","path":"externalId","value":"ext-42"}]}
            """), d);
        Assert.False(d.Active);
        Assert.Equal("moi@x.vn", d.Email);
        Assert.Equal("Nhân sự", d.Department);
        Assert.Equal("11111111-1111-1111-1111-111111111111", d.ManagerId);
        Assert.Equal("Tên Mới", d.DisplayName);
        Assert.Equal("Trưởng nhóm", d.Title);
        Assert.Equal("", d.Phone);   // Remove → rỗng (xoá)
        Assert.Equal("ext-42", d.ExternalId);
    }

    [Theory]
    [InlineData("""{"Operations":[{"op":"explode","path":"active","value":true}]}""")]
    [InlineData("""{"Operations":[{"op":"replace","value":"khong-phai-doi-tuong"}]}""")]
    [InlineData("""{"x":1}""")]
    public void Patch_Invalid_Throws400(string json)
    {
        var ex = Assert.Throws<Lms.Modules.Organization.Application.Scim.ScimException>(() =>
            Lms.Modules.Organization.Application.Scim.ScimParser.ApplyPatch(J(json), new Lms.Modules.Organization.Application.Scim.ScimUserData()));
        Assert.Equal(400, ex.Status);
    }

    [Theory]
    [InlineData("userName eq \"an@x.vn\"", "username", "an@x.vn")]
    [InlineData("emails.value EQ \"B@X.vn\"", "emails.value", "B@X.vn")]
    public void ParseFilter_Eq(string filter, string attr, string value) =>
        Assert.Equal((attr, value), Lms.Modules.Organization.Application.Scim.ScimParser.ParseFilter(filter));

    [Fact]
    public void ParseFilter_EmptyIsNull_UnsupportedThrows()
    {
        Assert.Null(Lms.Modules.Organization.Application.Scim.ScimParser.ParseFilter(null));
        var ex = Assert.Throws<Lms.Modules.Organization.Application.Scim.ScimException>(() => Lms.Modules.Organization.Application.Scim.ScimParser.ParseFilter("userName co \"a\""));
        Assert.Equal("invalidFilter", ex.ScimType);
    }
}

public class HtmlTranslatorTests
{
    private static readonly Dictionary<string, string> Dict = new()
    {
        ["Tổng quan"] = "Overview", ["Đang học"] = "In progress", ["Tìm khoá học..."] = "Search courses...", ["Tên & mã"] = "Name & code",
        ["Đăng xuất"] = "Log out", ["Gửi"] = "Submit",
    };
    private static string T(string html) => Lms.SharedKernel.Text.HtmlTranslator.Translate(html, k => Dict.GetValueOrDefault(k));

    [Fact]
    public void Translates_ExactTextNodes_KeepingWhitespaceAndMarkup()
    {
        Assert.Equal("<a class=\"x\">\n   Overview  \n</a><span>In progress</span>", T("<a class=\"x\">\n   Tổng quan  \n</a><span>Đang học</span>"));
    }

    [Fact]
    public void Translates_Attributes_ButNotUnknownOnes()
    {
        Assert.Equal("""<input placeholder="Search courses..." title="Log out" data-x="Tổng quan" name="q">""", T("""<input placeholder="Tìm khoá học..." title="Đăng xuất" data-x="Tổng quan" name="q">"""));
    }

    [Fact]
    public void DoesNotTouchUserData_PartialMatches_Script_Style_Textarea_Pre_Comments()
    {
        const string html = """
            <td>Tổng quan an toàn thông tin</td><script>var a = "Tổng quan";</script><style>.x::after{content:"Tổng quan"}</style>
            <textarea>Tổng quan</textarea><pre>Tổng quan</pre><!-- Tổng quan --><p>Tổng quan an</p>
            """;
        Assert.Equal(html, T(html));
    }

    [Fact]
    public void DecodesEntities_BeforeLookup_AndEncodesResult()
    {
        Assert.Equal("<b>Name &amp; code</b>", T("<b>Tên &amp; mã</b>"));
        Assert.Equal("<b>Overview</b>", T("<b>T&#x1ED5;ng quan</b>"));   // Razor mã hoá chữ có dấu trong dữ liệu động
    }

    [Fact]
    public void GreaterThanInsideAttribute_DoesNotBreakTagParsing() =>
        Assert.Equal("""<a data-x="a>b" title="Log out">Overview</a>""", T("""<a data-x="a>b" title="Đăng xuất">Tổng quan</a>"""));

    [Fact]
    public void EmptyAndNoMatch_ReturnUnchanged()
    {
        Assert.Equal("", T(""));
        Assert.Equal("<p>Không có trong từ điển</p>", T("<p>Không có trong từ điển</p>"));
    }

    [Fact]
    public void Buttons_AreTranslated() => Assert.Equal("<button class=\"btn\">Submit</button>", T("<button class=\"btn\">Gửi</button>"));
}

public class HtmlTranslatorSegmentTests
{
    [Fact]
    public void LabelDotValue_TranslatesOnlyKnownSegments()
    {
        var d = new Dictionary<string, string> { ["Khoá học"] = "Course", ["Đăng nhập"] = "Sign in" };
        string T(string h) => Lms.SharedKernel.Text.HtmlTranslator.Translate(h, k => d.GetValueOrDefault(k));
        Assert.Equal("<title>Sign in · Công ty ABC</title>", T("<title>Đăng nhập · Công ty ABC</title>"));
        Assert.Equal("<span>Course · An toàn thông tin</span>", T("<span>Khoá học · An toàn thông tin</span>"));
        Assert.Equal("<span>Khác · Dữ liệu</span>", T("<span>Khác · Dữ liệu</span>"));
    }
}

public class EnglishResourceTests
{
    private static string FindResx()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Lms.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "Lms.Web", "Resources", "SharedResource.en.resx");
    }

    [Fact]
    public void Resx_IsWellFormed_NoDuplicateOrEmptyEntries()
    {
        var doc = System.Xml.Linq.XDocument.Load(FindResx());
        var items = doc.Root!.Elements("data").Select(d => ((string)d.Attribute("name")!, (string)d.Element("value")!)).ToList();
        Assert.True(items.Count > 300);
        Assert.Equal(items.Count, items.Select(i => i.Item1.ToLowerInvariant()).Distinct().Count());   // resx không phân biệt khoá chỉ khác hoa/thường
        Assert.All(items, i => Assert.False(string.IsNullOrWhiteSpace(i.Item2), $"Thiếu bản dịch: {i.Item1}"));
        Assert.All(items, i => Assert.Equal(i.Item1, i.Item1.Trim()));      // khoá khớp nguyên văn đã cắt khoảng trắng như HtmlTranslator tra cứu
        Assert.Contains(items, i => i.Item1 == "Tổng quan" && i.Item2 == "Overview");
    }
}

public class TranslationPatternsTests
{
    private static readonly Lms.SharedKernel.Text.TranslationPatterns P = Lms.SharedKernel.Text.TranslationPatterns.Build(new Dictionary<string, string>
    {
        ["Hạn: {0}"] = "Due: {0}", ["{0} bài"] = "{0} lessons", ["Câu {0}"] = "Question {0}", ["Xin chào, {s0}"] = "Hello, {s0}",
        ["{0}/{1} điểm"] = "{0}/{1} points", ["Nhận xét: {s0}"] = "Comment: {s0}", ["Tải tài liệu {s0}"] = "Download document {s0}",
        ["Hạn hoàn thành: {0}"] = "Due date: {0}", ["Khoá học"] = "KHONG_PHAI_MAU",
    });

    [Theory]
    [InlineData("Hạn: 05/01/2027", "Due: 05/01/2027")]
    [InlineData("Hạn hoàn thành: 05/01/2027", "Due date: 05/01/2027")]    // mẫu cụ thể hơn thắng
    [InlineData("12 bài", "12 lessons")]
    [InlineData("Câu 3", "Question 3")]
    [InlineData("10/10 điểm", "10/10 points")]
    [InlineData("9,5/10 điểm", "9,5/10 points")]
    [InlineData("Xin chào, Nguyễn Văn An", "Hello, Nguyễn Văn An")]
    [InlineData("Nhận xét: Làm tốt lắm, cần chú ý phần 2", "Comment: Làm tốt lắm, cần chú ý phần 2")]
    [InlineData("Tải tài liệu bao cao.docx", "Download document bao cao.docx")]
    public void Match_Translates(string text, string expected) => Assert.Equal(expected, P.Match(text));

    [Theory]
    [InlineData("Học 3 bài")]              // dữ liệu người dùng: {0} chỉ khớp số nên không bị dịch nhầm
    [InlineData("Hạn: chưa có")]
    [InlineData("Câu hỏi thường gặp")]
    [InlineData("Khoá học")]               // mục không có chỗ trống không phải mẫu
    [InlineData("Hạn: 05/01/2027 và thêm")]
    public void Match_Rejects_NonMatching(string text) => Assert.Null(P.Match(text));

    [Fact]
    public void Build_CountsOnlyPlaceholderEntries() => Assert.Equal(8, P.Count);
}

public class XlsxReaderTests
{
    [Fact]
    public void RoundTrip_WithOurWriter()
    {
        var bytes = Lms.SharedKernel.Text.XlsxWorkbook.Single("Chi phí", ["NgayChi", "NoiDung", "SoTien"], [["2026-03-15", "Thuê phòng & ăn nhẹ", 1500000], ["2026-03-16", "Tài liệu", 250000.5m]]);
        var rows = Lms.SharedKernel.Text.XlsxReader.ReadFirstSheet(new MemoryStream(bytes));
        Assert.Equal(3, rows.Count);
        Assert.Equal(["NgayChi", "NoiDung", "SoTien"], rows[0]);
        Assert.Equal("Thuê phòng & ăn nhẹ", rows[1][1]);
        Assert.Equal("1500000", rows[1][2]);
        var dict = Lms.SharedKernel.Text.XlsxReader.WithHeader(rows);
        Assert.Equal("Tài liệu", dict[1]["NoiDung"]);
    }

    [Fact]
    public void Reads_ExcelStyle_SharedStrings_SparseCells_AndRejectsGarbage()
    {
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new System.Text.UTF8Encoding(false)); w.Write(xml); }
            Add("xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"rId7\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId7\" Target=\"worksheets/sheet9.xml\" Type=\"x\"/></Relationships>");
            Add("xl/sharedStrings.xml", "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>Tên</t></si><si><r><t>Nguyễn </t></r><r><t>Văn A</t></r></si></sst>");
            Add("xl/worksheets/sheet9.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"inlineStr\"><is><t>Ghi chú</t></is></c></row><row r=\"2\"><c r=\"A2\" t=\"s\"><v>1</v></c><c r=\"B2\"><v>46096</v></c></row></sheetData></worksheet>");
        }
        ms.Position = 0;
        var rows = Lms.SharedKernel.Text.XlsxReader.ReadFirstSheet(ms);
        Assert.Equal(["Tên", "", "Ghi chú"], rows[0]);
        Assert.Equal(["Nguyễn Văn A", "46096"], rows[1]);
        Assert.Throws<InvalidDataException>(() => Lms.SharedKernel.Text.XlsxReader.ReadFirstSheet(new MemoryStream(new byte[] { 1, 2, 3, 4, 5 })));
    }
}

public class HtmlTranslatorWhitespaceTests
{
    [Fact]
    public void MultiLineText_MatchesSingleSpacedKey_AndKeepsSurroundingWhitespace()
    {
        var html = "<p class=\"x\">\n    Số liệu tính lại\n    tại cuối kỳ.\n</p><input placeholder=\"Tìm  theo tên\">";
        var dict = new Dictionary<string, string> { ["Số liệu tính lại tại cuối kỳ."] = "Recalculated at period end.", ["Tìm theo tên"] = "Search by name" };
        var result = Lms.SharedKernel.Text.HtmlTranslator.Translate(html, k => dict.GetValueOrDefault(k));
        Assert.Equal("<p class=\"x\">\n    Recalculated at period end.\n</p><input placeholder=\"Search by name\">", result);
    }

    [Fact]
    public void DataConfirm_IsTranslated_ButNotPartOfOtherAttributeNames()
    {
        var dict = new Dictionary<string, string> { ["Xoá khoá học này?"] = "Delete this course?", ["Tên"] = "Name" };
        var html = "<form data-confirm=\"Xoá khoá học này?\"><span data-title=\"Tên\" title=\"Tên\"></span></form>";
        Assert.Equal("<form data-confirm=\"Delete this course?\"><span data-title=\"Tên\" title=\"Name\"></span></form>",
            Lms.SharedKernel.Text.HtmlTranslator.Translate(html, k => dict.GetValueOrDefault(k)));
    }
}

/// <summary>Dịch văn bản thuần cho file xuất (Excel/CSV/PDF) và email theo ngôn ngữ người xem/người nhận.</summary>
public class ExportTranslationTests
{
    private static readonly Lms.SharedKernel.Text.TranslationPatterns Patterns = Lms.SharedKernel.Text.TranslationPatterns.Build(new Dictionary<string, string>
    {
        ["Lượt được giao: {0}"] = "Assigned: {0}", ["Quá hạn: {0}"] = "Overdue: {0}", ["Chứng chỉ \"{s0}\" (mã {s1})."] = "Certificate \"{s0}\" (ID {s1}).",
    });
    private static readonly Dictionary<string, string> Exact = new() { ["Họ tên"] = "Full name", ["Quá hạn"] = "Overdue", ["Chi tiết"] = "Details", ["Có"] = "Yes" };
    private static string? Lookup(string k) => Exact.GetValueOrDefault(k) ?? Patterns.Match(k);

    [Theory]
    [InlineData("Họ tên", "Full name")]
    [InlineData("Lượt được giao: 12  ·  Quá hạn: 3", "Assigned: 12  ·  Overdue: 3")]           // từng đoạn giữa dấu ·
    [InlineData("Công ty Demo  ·  Quá hạn: 3", "Công ty Demo  ·  Overdue: 3")]                  // đoạn dữ liệu giữ nguyên
    [InlineData("Chứng chỉ \"An toàn thông tin\" (mã CERT-1).", "Certificate \"An toàn thông tin\" (ID CERT-1).")]
    [InlineData("Nguyễn Văn An", "Nguyễn Văn An")]
    public void Plain_TranslatesExactPatternsAndDotSegments(string text, string expected) =>
        Assert.Equal(expected, Lms.SharedKernel.Text.HtmlTranslator.Plain(text, Lookup));

    [Fact]
    public void Csv_TranslatesHeadersAndMatchingCells_OnlyWhenAsked()
    {
        object?[][] rows = [["Nguyễn Văn An", "Quá hạn", true]];
        var en = System.Text.Encoding.UTF8.GetString(Lms.SharedKernel.Text.Csv.Write(["Họ tên", "Trạng thái", "Đạt"], rows, Lookup));
        Assert.Contains("Full name,Trạng thái,Đạt", en);
        Assert.Contains("Nguyễn Văn An,Overdue,Yes", en);
        var vi = System.Text.Encoding.UTF8.GetString(Lms.SharedKernel.Text.Csv.Write(["Họ tên"], [["Quá hạn"]]));   // file mẫu nhập liệu: không truyền translate
        Assert.Contains("Họ tên", vi);
        Assert.Contains("Quá hạn", vi);
    }

    [Fact]
    public void Xlsx_TranslatesSheetNameHeadersAndCells()
    {
        var bytes = Lms.SharedKernel.Text.XlsxWorkbook.Single("Chi tiết", ["Họ tên", "Trạng thái"], [["Nguyễn Văn An", "Quá hạn"]], Lookup);
        var rows = Lms.SharedKernel.Text.XlsxReader.ReadFirstSheet(new MemoryStream(bytes));
        Assert.Equal(["Full name", "Trạng thái"], rows[0]);
        Assert.Equal(["Nguyễn Văn An", "Overdue"], rows[1]);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        using var wb = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open());
        Assert.Contains("name=\"Details\"", wb.ReadToEnd());
    }

    [Fact]
    public void PdfReport_Translate_CoversTitleSummaryColumnsAndCells()
    {
        var r = new Lms.SharedKernel.Abstractions.PdfReport("Chi tiết", "Công ty  ·  Quá hạn: 1", ["Lượt được giao: 5  ·  Quá hạn: 1"],
            [new Lms.SharedKernel.Abstractions.PdfTable("Chi tiết", [new("Họ tên")], [["Quá hạn"]])]).Translate(Lookup);
        Assert.Equal("Details", r.Title);
        Assert.Equal("Công ty  ·  Overdue: 1", r.Subtitle);
        Assert.Equal("Assigned: 5  ·  Overdue: 1", r.SummaryLines[0]);
        Assert.Equal("Full name", r.Tables[0].Columns[0].Header);
        Assert.Equal("Overdue", r.Tables[0].Rows[0][0]);
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("EN", "en")]
    [InlineData("vi", "vi")]
    [InlineData("fr", null)]
    [InlineData(null, null)]
    public void UiLanguages_Normalize(string? input, string? expected) => Assert.Equal(expected, Lms.SharedKernel.Abstractions.UiLanguages.Normalize(input));
}

/// <summary>Chữ do JavaScript tạo: mọi lms.t('...') phải có trong JsStrings.cs, mọi khoá JsStrings và mọi câu data-confirm phải có bản dịch.</summary>
public class JsStringsTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Lms.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "Lms.Web");
    }

    private static HashSet<string> ResxKeys(string web) =>
        System.Xml.Linq.XDocument.Load(Path.Combine(web, "Resources", "SharedResource.en.resx")).Root!.Elements("data")
            .Select(d => ((string)d.Attribute("name")!).ToLowerInvariant()).ToHashSet();

    [Fact]
    public void JsKeys_AreListed_AndTranslated()
    {
        var web = Root();
        var jsStrings = File.ReadAllText(Path.Combine(web, "Infrastructure", "JsStrings.cs"));
        var keysBlock = jsStrings[jsStrings.IndexOf("Keys =", StringComparison.Ordinal)..jsStrings.IndexOf("];", StringComparison.Ordinal)];
        var listed = System.Text.RegularExpressions.Regex.Matches(keysBlock, "\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value.Replace("\\\"", "\"")).ToHashSet();
        Assert.True(listed.Count > 40);

        var sources = Directory.GetFiles(Path.Combine(web, "wwwroot", "js"), "*.js").Concat(Directory.GetFiles(Path.Combine(web, "Pages"), "*.cshtml", SearchOption.AllDirectories));
        var used = new List<string>();
        foreach (var f in sources)
            used.AddRange(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"lms\.t\('([^']*)'").Select(m => m.Groups[1].Value));
        Assert.All(used, k => Assert.True(listed.Contains(k), $"Thiếu trong JsStrings.Keys: {k}"));

        var resx = ResxKeys(web);
        Assert.All(listed, k => Assert.True(resx.Contains(k.ToLowerInvariant()), $"Thiếu bản dịch: {k}"));
    }

    [Fact]
    public void DataConfirm_Questions_AreTranslated()
    {
        var web = Root();
        var resx = ResxKeys(web);
        var confirms = Directory.GetFiles(Path.Combine(web, "Pages"), "*.cshtml", SearchOption.AllDirectories)
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "data-confirm=\"([^\"@]+)\"").Select(m => m.Groups[1].Value)).ToList();
        Assert.True(confirms.Count > 40);
        Assert.All(confirms, c => Assert.True(resx.Contains(System.Net.WebUtility.HtmlDecode(c).ToLowerInvariant()), $"Thiếu bản dịch: {c}"));
        Assert.All(Directory.GetFiles(Path.Combine(web, "Pages"), "*.cshtml", SearchOption.AllDirectories),
            f => Assert.DoesNotContain("return confirm(", File.ReadAllText(f)));   // câu xác nhận viết thẳng trong JS không dịch được
    }
}

/// <summary>Thông báo lỗi nghiệp vụ (ValidationException/ForbiddenException/ConflictException/NotFoundException với chuỗi cố định) phải có bản dịch tiếng Anh.</summary>
public class ErrorMessageTranslationTests
{
    [Fact]
    public void LiteralBusinessErrors_AreTranslated()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Lms.sln"))) dir = dir.Parent;
        var src = Path.Combine(dir!.FullName, "src");
        var resx = System.Xml.Linq.XDocument.Load(Path.Combine(src, "Lms.Web", "Resources", "SharedResource.en.resx")).Root!.Elements("data")
            .Select(d => ((string)d.Attribute("name")!).ToLowerInvariant()).ToHashSet();
        var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Migrations") && !f.Contains(Path.DirectorySeparatorChar + "Scim" + Path.DirectorySeparatorChar) && !Path.GetFileName(f).StartsWith("Xapi"));
        var missing = new List<string>();
        foreach (var f in files)
        {
            var code = File.ReadAllText(f);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(code, @"new (?:Validation|Forbidden|Conflict)Exception\(\s*""((?:[^""\\]|\\.)*)"""))
                missing.Add(m.Groups[1].Value.Replace("\\\"", "\""));
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(code, @"new NotFoundException\(\s*""((?:[^""\\]|\\.)*)"""))
                missing.Add($"Không tìm thấy {m.Groups[1].Value}.");
        }
        missing = missing.Where(k => k.Length > 0 && !k.EndsWith(' ') && !resx.Contains(k.ToLowerInvariant())).Distinct().ToList();
        Assert.True(missing.Count == 0, "Thiếu bản dịch lỗi: " + string.Join(" | ", missing));
    }
}

public class DynamicGroupRulesTests
{
    private static readonly Guid Root = Guid.NewGuid(), Child = Guid.NewGuid(), Other = Guid.NewGuid(), Jt = Guid.NewGuid();
    private static readonly Dictionary<Guid, Guid?> Parents = new() { [Root] = null, [Child] = Root, [Other] = null };
    private static readonly DateOnly Today = new(2026, 12, 23);
    private static DynamicCandidate U(Guid? dept = null, Guid? jt = null, DateOnly? hired = null, bool active = true) => new(Guid.NewGuid(), dept, jt, hired, active);

    [Fact]
    public void AllConditionsMustMatch()
    {
        var rule = new DynamicRule(Root, true, Jt, 90);
        Assert.True(DynamicGroupRules.Matches(U(Child, Jt, Today.AddDays(-10)), rule, Today, Parents));        // phòng con, đúng chức danh, mới vào
        Assert.False(DynamicGroupRules.Matches(U(Child, Jt, Today.AddDays(-91)), rule, Today, Parents));       // vào làm quá 90 ngày
        Assert.False(DynamicGroupRules.Matches(U(Other, Jt, Today), rule, Today, Parents));                    // khác phòng ban
        Assert.False(DynamicGroupRules.Matches(U(Child, null, Today), rule, Today, Parents));                  // khác chức danh
        Assert.False(DynamicGroupRules.Matches(U(Child, Jt, Today, active: false), rule, Today, Parents));     // ngừng hoạt động
        Assert.False(DynamicGroupRules.Matches(U(Child, Jt, Today.AddDays(5)), rule, Today, Parents));         // ngày vào làm tương lai
        Assert.False(DynamicGroupRules.Matches(U(Child), new DynamicRule(Root, false, null, null), Today, Parents));   // không gồm phòng con
        Assert.False(DynamicGroupRules.Matches(U(Root), new DynamicRule(null, true, null, null), Today, Parents));     // không có điều kiện nào
        Assert.True(DynamicGroupRules.Matches(U(hired: Today.AddDays(-90)), new DynamicRule(null, true, null, 90), Today, Parents));
    }
}

public class WebhookSsrfTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.20.0.5", true)]       // mạng Docker
    [InlineData("192.168.1.10", true)]
    [InlineData("169.254.169.254", true)]  // metadata đám mây
    [InlineData("100.64.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("::ffff:10.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2606:4700::1111", false)]
    public void IsPrivateAddress(string ip, bool expected) =>
        Assert.Equal(expected, Lms.Modules.Organization.Application.WebhookRules.IsPrivateAddress(System.Net.IPAddress.Parse(ip)));
}
