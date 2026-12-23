using Lms.Infrastructure.Export;
using Xunit;

namespace Lms.UnitTests;

public class TenantExportRulesTests
{
    [Theory]
    [InlineData("PasswordHash", true)]
    [InlineData("SecurityStamp", true)]
    [InlineData("TwoFactorSecret", true)]
    [InlineData("TwoFactorRecoveryCodes", true)]
    [InlineData("Secret", true)]
    [InlineData("CheckInSecret", true)]
    [InlineData("TokenHash", true)]
    [InlineData("Token", true)]
    [InlineData("Email", false)]
    [InlineData("MustChangePassword", false)]
    [InlineData("AllowPasswordLogin", false)]
    [InlineData("DedupKey", false)]
    [InlineData("FileKey", false)]
    public void SecretColumns_AreDropped(string column, bool secret) => Assert.Equal(secret, TenantExportRules.IsSecretColumn(column));

    [Theory]
    [InlineData("scim.token_hash", true)]
    [InlineData("zoom.client_secret", true)]
    [InlineData("smtp.password", true)]
    [InlineData("reminder.days_before", false)]
    [InlineData("saml.cert", false)]
    public void SecretSettings_AreDropped(string key, bool secret) => Assert.Equal(secret, TenantExportRules.IsSecretSetting(key));

    [Fact]
    public void Format_IsMachineReadable()
    {
        Assert.Equal("2026-12-23T03:04:05Z", TenantExportRules.Format(new DateTime(2026, 12, 23, 3, 4, 5, DateTimeKind.Utc)));
        Assert.Equal("12.5", TenantExportRules.Format(12.5m));
        Assert.Equal("true", TenantExportRules.Format(true));
        Assert.Equal("", TenantExportRules.Format(DBNull.Value));
        Assert.Equal("AQI=", TenantExportRules.Format(new byte[] { 1, 2 }));
        Assert.Equal("a|b", TenantExportRules.Format(new[] { "a", "b" }));
    }

    [Fact]
    public void Escape_QuotesAndBlocksFormulas()
    {
        Assert.Equal("\"a,b\"", TenantExportRules.Escape("a,b", true));
        Assert.Equal("'=1+1", TenantExportRules.Escape("=1+1", true));
        Assert.Equal("-5", TenantExportRules.Escape("-5", false));
        Assert.Equal("\"x \"\"y\"\"\"", TenantExportRules.Escape("x \"y\"", true));
    }
}

public class TenantImportRulesTests
{
    [Fact]
    public void ParseCsv_KeepsSpaces_QuotesAndNewlines()
    {
        var rows = TenantImportRules.ParseCsv("\uFEFFId,Name,Note\r\n1, có khoảng trắng ,\"dòng 1\ndòng \"\"2\"\"\"\n2,,\n");
        Assert.Equal(3, rows.Count);
        Assert.Equal(" có khoảng trắng ", rows[1][1]);
        Assert.Equal("dòng 1\ndòng \"2\"", rows[1][2]);
        Assert.Equal(["2", "", ""], rows[2]);
    }

    [Fact]
    public void RoundTrip_ExportEscape_ThenParse()
    {
        var original = "=SUM(A1), \"x\"";
        var line = "a," + TenantExportRules.Escape(original, true);
        var parsed = TenantImportRules.ParseCsv(line)[0][1];
        Assert.Equal(original, TenantImportRules.ToCopy(parsed, "text", true));   // bỏ dấu ' chống công thức
    }

    [Theory]
    [InlineData("", "text", true, null)]
    [InlineData("", "text", false, "")]
    [InlineData("", "uuid", true, null)]
    [InlineData("'-ghi chú", "text", true, "-ghi chú")]
    [InlineData("'-5", "integer", false, "'-5")]
    [InlineData("AQI=", "bytea", false, "\\x0102")]
    [InlineData("2026-12-23T03:04:05Z", "timestamp with time zone", false, "2026-12-23T03:04:05Z")]
    public void ToCopy_MapsValues(string value, string type, bool nullable, string? expected) =>
        Assert.Equal(expected, TenantImportRules.ToCopy(value, type, nullable));

    [Fact]
    public void FillFor_GivesValidDefaults()
    {
        var now = new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("false", TenantImportRules.FillFor("boolean", now));
        Assert.Equal(32, TenantImportRules.FillFor("character varying", now).Length);
        Assert.NotEqual(TenantImportRules.FillFor("text", now), TenantImportRules.FillFor("text", now));
        Assert.Equal("\"a\"\"b\"", TenantImportRules.Quote("a\"b"));
        Assert.Equal("", TenantImportRules.Quote(null));
    }
}
