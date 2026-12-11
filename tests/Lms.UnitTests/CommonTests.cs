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
