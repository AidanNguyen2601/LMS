using System.Net.Mail;
using System.Net.Sockets;
using Lms.Infrastructure.Email;
using Xunit;

namespace Lms.UnitTests;

public class SendCircuitTests
{
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Opens_after_threshold_failures_and_closes_after_timeout()
    {
        var c = new SendCircuit(3, TimeSpan.FromMinutes(2));
        Assert.False(c.Failure(T0));
        Assert.False(c.Failure(T0));
        Assert.False(c.IsOpen(T0));
        Assert.True(c.Failure(T0));            // lần thứ 3 → ngắt
        Assert.True(c.IsOpen(T0.AddMinutes(1)));
        Assert.False(c.IsOpen(T0.AddMinutes(2)));
    }

    [Fact]
    public void Success_resets_failure_count()
    {
        var c = new SendCircuit(2);
        c.Failure(T0);
        c.Success();
        Assert.False(c.Failure(T0));
        Assert.False(c.IsOpen(T0));
    }

    [Fact]
    public void Connection_failures_are_recognised()
    {
        Assert.True(SmtpEmailSender.IsConnectionFailure(new SmtpException("x", new SocketException(11001))));
        Assert.True(SmtpEmailSender.IsConnectionFailure(new SmtpException("x", new IOException("reset"))));
        Assert.False(SmtpEmailSender.IsConnectionFailure(new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, "a@b.c")));
    }
}

public class EmailRetryPolicyTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(5, 180)]
    public void Retries_WithBackoff(int attempts, int minutes)
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now.AddMinutes(minutes), Lms.Modules.Engagement.Application.EmailRetryPolicy.NextAttempt(attempts, now));
    }

    [Fact]
    public void GivesUp_AfterMaxAttempts() =>
        Assert.Null(Lms.Modules.Engagement.Application.EmailRetryPolicy.NextAttempt(Lms.Modules.Engagement.Application.EmailRetryPolicy.MaxAttempts, DateTime.UtcNow));
}
