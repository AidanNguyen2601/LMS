namespace Lms.SharedKernel.Security;

public sealed record PermissionInfo(string Code, string Group, string Name);

/// <summary>
/// Danh sách quyền theo tính năng. Gán quyền cho vai trò ở màn hình Vai trò.
/// Học viên không cần quyền riêng để học, thi, xem chứng chỉ của mình.
/// </summary>
public static class Permissions
{
    public const string CoursesManage = "courses.manage";
    public const string EnrollmentsManage = "enrollments.manage";
    public const string AssessmentsManage = "assessments.manage";
    public const string AssessmentsGrade = "assessments.grade";
    public const string TrainingManage = "training.manage";
    public const string SessionsManage = "sessions.manage";
    public const string TrainingPlanManage = "training.plan";
    public const string TrainingPlanApprove = "training.plan.approve";
    public const string ReportsView = "reports.view";
    public const string ReportsTeam = "reports.team";
    public const string UsersManage = "users.manage";
    public const string OrgManage = "org.manage";
    public const string RolesManage = "roles.manage";
    public const string SettingsManage = "settings.manage";
    public const string GamificationManage = "gamification.manage";
    public const string AuditView = "audit.view";

    public static readonly IReadOnlyList<PermissionInfo> All =
    [
        new(CoursesManage, "Khoá học", "Tạo, sửa khoá học, bài giảng, danh mục, lộ trình, gói SCORM"),
        new(EnrollmentsManage, "Khoá học", "Ghi danh học viên vào khoá học"),
        new(AssessmentsManage, "Thi & đánh giá", "Quản lý ngân hàng câu hỏi và đề thi"),
        new(AssessmentsGrade, "Thi & đánh giá", "Chấm bài tự luận"),
        new(TrainingManage, "Đào tạo", "Giao khoá học bắt buộc, hạn hoàn thành, nhắc nhở"),
        new(SessionsManage, "Đào tạo", "Quản lý lớp học trực tuyến (Zoom/Teams) và điểm danh"),
        new(TrainingPlanManage, "Đào tạo", "Lập kế hoạch đào tạo năm, dự toán và ghi nhận chi phí"),
        new(TrainingPlanApprove, "Đào tạo", "Duyệt / từ chối / mở lại kế hoạch và ngân sách đào tạo"),
        new(ReportsView, "Báo cáo", "Xem báo cáo toàn doanh nghiệp"),
        new(ReportsTeam, "Báo cáo", "Xem báo cáo nhân viên cấp dưới"),
        new(UsersManage, "Hệ thống", "Quản lý người dùng, nhập từ file"),
        new(OrgManage, "Hệ thống", "Quản lý phòng ban, chức danh"),
        new(RolesManage, "Hệ thống", "Quản lý vai trò và phân quyền"),
        new(SettingsManage, "Hệ thống", "Cấu hình doanh nghiệp, SSO, thương hiệu"),
        new(GamificationManage, "Hệ thống", "Cấu hình điểm thưởng, huy hiệu"),
        new(AuditView, "Hệ thống", "Xem nhật ký thao tác"),
    ];

    public static bool IsKnown(string code) => All.Any(p => p.Code == code);
}

/// <summary>Vai trò mẫu tạo cho mỗi doanh nghiệp mới.</summary>
public static class DefaultRoles
{
    public const string Admin = "Quản trị hệ thống";
    public const string TrainingManager = "Quản lý đào tạo";
    public const string Instructor = "Giảng viên";
    public const string DepartmentManager = "Quản lý phòng ban";
    public const string Learner = "Học viên";

    public static IReadOnlyList<(string Name, string Description, string[] Permissions)> Definitions =>
    [
        (Admin, "Toàn quyền trong doanh nghiệp", Permissions.All.Select(p => p.Code).ToArray()),
        (TrainingManager, "Quản lý chương trình đào tạo, giao khoá học, báo cáo",
            [Permissions.CoursesManage, Permissions.EnrollmentsManage, Permissions.AssessmentsManage, Permissions.AssessmentsGrade,
             Permissions.TrainingManage, Permissions.SessionsManage, Permissions.TrainingPlanManage, Permissions.ReportsView, Permissions.ReportsTeam, Permissions.GamificationManage]),
        (Instructor, "Soạn bài giảng, đề thi, chấm bài, dạy lớp trực tuyến",
            [Permissions.CoursesManage, Permissions.AssessmentsManage, Permissions.AssessmentsGrade, Permissions.SessionsManage]),
        (DepartmentManager, "Theo dõi tiến độ học của nhân viên cấp dưới", [Permissions.ReportsTeam]),
        (Learner, "Học và thi", []),
    ];
}
