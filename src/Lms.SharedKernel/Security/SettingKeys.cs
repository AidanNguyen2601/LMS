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
    /// <summary>Bắt buộc xác thực 2 lớp: off (mặc định) / all (mọi người dùng mật khẩu) / roles (chỉ vai trò chọn ở Require2faRoles).</summary>
    public const string Require2fa = "security.require_2fa";
    /// <summary>Danh sách Id vai trò (phân tách dấu phẩy) bị bắt buộc 2FA khi Require2fa = roles.</summary>
    public const string Require2faRoles = "security.require_2fa_roles";
    /// <summary>Tự ẩn danh hoá nhân viên đã ngưng hoạt động sau số tháng này (trống/0 = tắt).</summary>
    public const string AnonymizeAfterMonths = "privacy.anonymize_after_months";
    /// <summary>Tự đăng xuất phiên web không hoạt động sau số phút này (trống/0 = tắt; phiên vẫn hết hạn sau 10 giờ).</summary>
    public const string IdleTimeoutMinutes = "security.idle_timeout_minutes";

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
