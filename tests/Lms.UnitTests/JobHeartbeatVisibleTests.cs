using Lms.Infrastructure.Jobs;
using Xunit;

namespace Lms.UnitTests;

public class JobHeartbeatVisibleTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static JobBeat Beat(string machine, int lastMinutesAgo, int firstMinutesAgo, string name = "Job") =>
        new(name, Now.AddMinutes(-lastMinutesAgo - 1), Now.AddMinutes(-lastMinutesAgo), TimeSpan.FromSeconds(1), 1, null, null, machine, Now.AddMinutes(-firstMinutesAgo));

    [Fact]
    public void ReplacedMachine_IsHidden_EvenIfRecent()
    {
        // "cu" chạy lần cuối 10 phút trước, "moi" bắt đầu 8 phút trước → cu đã bị thay
        var v = JobHeartbeat.Visible([Beat("cu", 10, 300), Beat("moi", 1, 8)], Now);
        Assert.Equal(["moi"], v.Select(b => b.Machine));
    }

    [Fact]
    public void MachinesRunningTogether_AreAllShown() =>
        Assert.Equal(2, JobHeartbeat.Visible([Beat("a", 3, 300), Beat("b", 6, 200)], Now).Count);

    [Fact]
    public void SilentMachine_IsHiddenAfterADay() =>
        Assert.Single(JobHeartbeat.Visible([Beat("a", 1, 3000), Beat("b", 1500, 3000)], Now));

    [Fact]
    public void OnlyMachine_IsShownEvenWhenSilent_SoStalledJobIsVisible() =>
        Assert.Single(JobHeartbeat.Visible([Beat("duy-nhat", 6000, 9000)], Now));

    [Fact]
    public void EachJob_KeepsItsNewestMachine()
    {
        var v = JobHeartbeat.Visible([Beat("cu", 300, 900, "A"), Beat("moi", 1, 100, "A"), Beat("cu", 300, 900, "B")], Now);
        Assert.Equal(["A:moi", "B:cu"], v.Select(b => b.Name + ":" + b.Machine));
    }
}
