namespace Lms.Modules.Training.Application;

/// <summary>Luật thuần cho giảng viên: trùng lịch và chi phí giờ giảng.</summary>
public static class InstructorRules
{
    /// <summary>Hai buổi trùng lịch khi khoảng thời gian giao nhau (liền kề không tính là trùng).</summary>
    public static bool Overlaps(DateTime startA, int minutesA, DateTime startB, int minutesB) =>
        startA < startB.AddMinutes(minutesB) && startB < startA.AddMinutes(minutesA);

    /// <summary>Chi phí giờ giảng = đơn giá giờ × số giờ (làm tròn theo đồng).</summary>
    public static decimal Cost(decimal hourlyRate, int minutes) => Math.Round(hourlyRate * minutes / 60m, 0, MidpointRounding.AwayFromZero);
}
