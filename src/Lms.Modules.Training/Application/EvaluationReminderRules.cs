namespace Lms.Modules.Training.Application;

/// <summary>
/// Quy tắc nhắc lại phiếu đánh giá chưa trả lời: nhắc lần đầu sau 3 ngày kể từ khi phiếu mở, rồi cách nhau 3 ngày,
/// tối đa 2 lần (tránh làm phiền; sau đó phiếu vẫn nằm trong danh sách việc cần làm).
/// </summary>
public static class EvaluationReminderRules
{
    public const int FirstAfterDays = 3;
    public const int RepeatEveryDays = 3;
    public const int MaxReminders = 2;

    public static bool ShouldRemind(DateTime availableAtUtc, DateTime? lastReminderAtUtc, int reminderCount, DateTime nowUtc)
    {
        if (reminderCount >= MaxReminders) return false;
        var since = lastReminderAtUtc is { } last ? last.AddDays(RepeatEveryDays) : availableAtUtc.AddDays(FirstAfterDays);
        return nowUtc >= since;
    }
}
