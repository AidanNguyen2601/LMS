using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Xunit;

namespace Lms.UnitTests;

public class AnonymizationRulesTests
{
    [Fact]
    public void Replacements_AreStable_AndNeverDeliverable()
    {
        var id = Guid.Parse("01a2a2d7-b6e3-74c7-aa72-09cc8881f64d");
        Assert.Equal("Người dùng đã ẩn danh 01a2a2", AnonymizationRules.NameFor(id));
        Assert.Equal("an-danh-01a2a2d7b6e374c7aa7209cc8881f64d@an-danh.invalid", AnonymizationRules.EmailFor(id));
    }

    [Theory]
    [InlineData(UserStatus.Inactive, false, false, false, null)]
    [InlineData(UserStatus.Active, false, false, false, "Chỉ ẩn danh hoá được người dùng đã ngưng hoạt động (nghỉ việc).")]
    [InlineData(UserStatus.Inactive, true, false, false, "Không ẩn danh hoá tài khoản quản trị nền tảng.")]
    [InlineData(UserStatus.Inactive, false, true, false, "Tài khoản đã được ẩn danh hoá.")]
    [InlineData(UserStatus.Inactive, false, false, true, "Không thể tự ẩn danh hoá tài khoản của mình.")]
    public void BlockReason(UserStatus status, bool platformAdmin, bool already, bool self, string? expected) =>
        Assert.Equal(expected, AnonymizationRules.BlockReason(status, platformAdmin, already, self));

    [Theory]
    [InlineData(null, false)]
    [InlineData("An", false)]
    [InlineData("Lê Văn A", true)]
    public void OnlyLongNames_AreSearchedInOthersData(string? s, bool expected) => Assert.Equal(expected, AnonymizationRules.IsSearchable(s));

    [Fact]
    public void Deactivating_RecordsTime_ReactivatingClearsIt()
    {
        var u = new User();
        Assert.Null(u.DeactivatedAt);
        u.Status = UserStatus.Inactive;
        Assert.NotNull(u.DeactivatedAt);
        u.Status = UserStatus.Active;
        Assert.Null(u.DeactivatedAt);
    }
}
