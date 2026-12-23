using Lms.Modules.Organization.Application;
using Xunit;

namespace Lms.UnitTests;

public class LoginSessionRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36", "Chrome · Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge · Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1", "Safari · iPhone")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14.5; rv:133.0) Gecko/20100101 Firefox/133.0", "Firefox · macOS")]
    [InlineData("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36", "Chrome · Android")]
    [InlineData(null, "Thiết bị không xác định")]
    public void DeviceLabel_IsReadable(string? ua, string expected) => Assert.Equal(expected, LoginSessionRules.DeviceLabel(ua));

    [Fact]
    public void Idle_And_Active()
    {
        Assert.False(LoginSessionRules.IsIdle(Now.AddMinutes(-50), 0, Now));            // tắt
        Assert.False(LoginSessionRules.IsIdle(Now.AddMinutes(-20), 30, Now));
        Assert.True(LoginSessionRules.IsIdle(Now.AddMinutes(-31), 30, Now));
        Assert.True(LoginSessionRules.IsActive(Now.AddHours(-9), null, 0, Now));
        Assert.False(LoginSessionRules.IsActive(Now.AddHours(-11), null, 0, Now));     // cookie hết hạn sau 10 giờ
        Assert.False(LoginSessionRules.IsActive(Now, Now, 0, Now));                    // đã đăng xuất
    }
}
