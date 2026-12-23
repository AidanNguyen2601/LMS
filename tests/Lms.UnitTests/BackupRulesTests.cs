using Lms.Infrastructure.Jobs;
using Lms.Modules.Organization.Domain;
using Xunit;

namespace Lms.UnitTests;

public class BackupRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static BackupCheck B(string kind, bool ok, double hoursAgo, int verifyDays = 7) =>
        new() { Kind = kind, Ok = ok, CreatedAt = Now.AddHours(-hoursAgo), IntervalHours = 24, VerifyDays = verifyDays, Message = ok ? "" : "lỗi đĩa" };

    [Fact]
    public void NoRecords_NoAlert() => Assert.Empty(BackupRules.Problems(new(null, null, null, null), Now));

    [Fact]
    public void Healthy_NoAlert()
    {
        var b = B("backup", true, 3);
        Assert.Empty(BackupRules.Problems(new(b, b, B("verify", true, 3), B("verify", true, 3)), Now));
    }

    [Fact]
    public void FailedBackup_IsReported()
    {
        var p = BackupRules.Problems(new(B("backup", false, 1), B("backup", true, 25), B("verify", true, 25), B("verify", true, 25)), Now);
        Assert.Contains(p, x => x.Contains("thất bại") && x.Contains("lỗi đĩa"));
    }

    [Fact]
    public void StoppedBackup_IsReported_AfterTwoIntervals()
    {
        Assert.Empty(BackupRules.Problems(new(B("backup", true, 40), B("backup", true, 40), B("verify", true, 40), B("verify", true, 40)), Now));
        Assert.Contains(BackupRules.Problems(new(B("backup", true, 51), B("backup", true, 51), B("verify", true, 51), B("verify", true, 51)), Now), x => x.StartsWith("Sao lưu đã ngừng"));
    }

    [Fact]
    public void FailedOrMissingVerify_IsReported()
    {
        var b = B("backup", true, 3);
        Assert.Contains(BackupRules.Problems(new(b, b, B("verify", false, 3), null), Now), x => x.Contains("Kiểm tra khôi phục bản sao lưu thất bại"));
        Assert.Contains(BackupRules.Problems(new(b, b, null, null), Now), x => x.StartsWith("Chưa kiểm tra khôi phục"));
        Assert.Contains(BackupRules.Problems(new(b, b, B("verify", true, 24 * 15), B("verify", true, 24 * 15)), Now), x => x.StartsWith("Chưa kiểm tra khôi phục"));
        Assert.Empty(BackupRules.Problems(new(B("backup", true, 3, 0), B("backup", true, 3, 0), null, null), Now));   // tắt kiểm tra
    }
}
