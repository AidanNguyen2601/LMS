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
