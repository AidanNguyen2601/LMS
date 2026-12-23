using Lms.Infrastructure.Persistence;
using Xunit;

namespace Lms.UnitTests;

public class AuditRetentionRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, 5)]
    [InlineData("", 5)]
    [InlineData("3", 3)]
    [InlineData("0", 0)]
    [InlineData("99", 5)]
    [InlineData("abc", 5)]
    public void Years_FromSetting(string? s, int expected) => Assert.Equal(expected, AuditRetentionRules.Years(s));

    [Fact]
    public void Cutoff_AndDue()
    {
        Assert.Equal(new DateTime(2021, 12, 23, 0, 0, 0, DateTimeKind.Utc), AuditRetentionRules.Cutoff(5, Now));
        Assert.Null(AuditRetentionRules.Cutoff(0, Now));          // giữ vĩnh viễn
        Assert.True(AuditRetentionRules.Due(null, Now));
        Assert.False(AuditRetentionRules.Due(Now.AddHours(-3), Now));
        Assert.True(AuditRetentionRules.Due(Now.AddHours(-21), Now));
    }
}
