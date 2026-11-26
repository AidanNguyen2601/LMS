namespace Lms.SharedKernel.Security;

/// <summary>Khoá cấu hình theo doanh nghiệp (bảng TenantSettings) và giá trị mặc định.</summary>
public static class SettingKeys
{
    public const string PointsLesson = "gamification.points.lesson";
    public const string PointsCourse = "gamification.points.course";
    public const string PointsExamPass = "gamification.points.exam_pass";
    public const string PointsPerfectBonus = "gamification.points.perfect_bonus";
    public const string PointsPath = "gamification.points.path";
    public const string GamificationEnabled = "gamification.enabled";
    public const string CertificateSignerName = "certificate.signer_name";
    public const string CertificateSignerTitle = "certificate.signer_title";
    public const string ReminderDaysBefore = "reminder.days_before";

    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [PointsLesson] = "10",
        [PointsCourse] = "100",
        [PointsExamPass] = "50",
        [PointsPerfectBonus] = "50",
        [PointsPath] = "200",
        [GamificationEnabled] = "1",
        [CertificateSignerName] = "",
        [CertificateSignerTitle] = "Giám đốc Nhân sự",
        [ReminderDaysBefore] = "7,3,1",
    };
}
