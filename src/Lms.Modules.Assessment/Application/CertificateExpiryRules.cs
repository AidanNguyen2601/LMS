namespace Lms.Modules.Assessment.Application;

/// <summary>Luật nhắc chứng chỉ hết hạn: mức 1 trước 30 ngày, mức 2 trước 7 ngày, mức 3 khi đã hết hạn. Mỗi mức chỉ gửi một lần.</summary>
public static class CertificateExpiryRules
{
    public const int FirstWarningDays = 30, SecondWarningDays = 7;

    /// <summary>Mức nhắc cần có ở thời điểm <paramref name="now"/> (0 = chưa đến lúc nhắc).</summary>
    public static int LevelDue(DateTime? expiresAt, DateTime now)
    {
        if (expiresAt is not { } e) return 0;
        if (e <= now) return 3;
        var left = e - now;
        if (left <= TimeSpan.FromDays(SecondWarningDays)) return 2;
        if (left <= TimeSpan.FromDays(FirstWarningDays)) return 1;
        return 0;
    }
}
