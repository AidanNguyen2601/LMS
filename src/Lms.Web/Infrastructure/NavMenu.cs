using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;

namespace Lms.Web.Infrastructure;

public sealed record NavItem(string Title, string Page, string Icon, string? Permission = null, bool PlatformOnly = false);
public sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

/// <summary>Menu bên trái. Trang mới → thêm vào đây (mục chỉ hiện khi có quyền).</summary>
public static class NavMenu
{
    public static readonly IReadOnlyList<NavGroup> Groups =
    [
        new("Học tập",
        [
            new("Tổng quan", "/Index", "house"),
            new("Thư viện khoá học", "/Learn/Catalog", "collection-play"),
            new("Gợi ý cho bạn", "/Learn/Recommendations", "stars"),
            new("Ghi chú của tôi", "/Learn/Notes", "journal-text"),
            new("Học tập của tôi", "/Learn/MyLearning", "mortarboard"),
            new("Lộ trình", "/Learn/Paths", "signpost-split"),
            new("Lớp trực tuyến", "/Learn/Sessions", "camera-video"),
            new("Phiếu đánh giá", "/Learn/Evaluations", "ui-checks"),
            new("Khảo sát", "/Learn/Surveys", "chat-square-text"),
            new("Năng lực của tôi", "/Learn/Competencies", "bullseye"),
            new("Kế hoạch phát triển", "/Learn/Development", "signpost-2"),
            new("Đề xuất đào tạo", "/Learn/Requests", "send-plus"),
            new("Bảng xếp hạng", "/Learn/Leaderboard", "trophy"),
        ]),
        new("Quản lý đào tạo",
        [
            new("Khoá học", "/Admin/Courses/Index", "book", Permissions.CoursesManage),
            new("Khoá mẫu", "/Admin/Courses/Templates", "collection", Permissions.CoursesManage),
            new("Danh mục", "/Admin/Categories", "tags", Permissions.CoursesManage),
            new("Lộ trình", "/Admin/Paths/Index", "diagram-3", Permissions.CoursesManage),
            new("Gói SCORM/xAPI", "/Admin/Packages", "box-seam", Permissions.CoursesManage),
            new("Ngân hàng câu hỏi", "/Admin/QuestionBanks/Index", "question-square", Permissions.AssessmentsManage),
            new("Đề thi", "/Admin/Exams/Index", "clipboard-check", Permissions.AssessmentsManage),
            new("Chấm bài tự luận", "/Admin/Grading", "pencil-square", Permissions.AssessmentsGrade),
            new("Kế hoạch & ngân sách", "/Admin/Plans/Index", "piggy-bank", Permissions.TrainingPlanManage),
            new("Giao đào tạo", "/Admin/Assignments/Index", "send-check", Permissions.TrainingManage),
            new("Khung năng lực", "/Admin/Competencies", "bullseye", Permissions.TrainingManage),
            new("Ma trận năng lực", "/Admin/CompetencyMatrix", "grid-3x3", Permissions.TrainingManage),
            new("Kế nhiệm", "/Admin/Succession", "diagram-3", Permissions.TrainingManage),
            new("Chứng chỉ đã cấp", "/Admin/Certificates", "patch-check", Permissions.TrainingManage),
            new("Đánh giá sau đào tạo", "/Admin/Evaluations/Index", "clipboard2-pulse", Permissions.TrainingManage),
            new("Khảo sát & gắn kết", "/Admin/Surveys", "chat-square-heart", Permissions.TrainingManage),
            new("Lớp học trực tuyến", "/Admin/Sessions/Index", "calendar-event", Permissions.SessionsManage),
            new("Giảng viên", "/Admin/Instructors", "person-video3", Permissions.SessionsManage),
            new("Huy hiệu", "/Admin/Badges", "award", Permissions.GamificationManage),
        ]),
        new("Báo cáo",
        [
            new("Bảng điều khiển", "/Reports/Dashboard", "speedometer2", Permissions.ReportsView),
            new("Tuân thủ đào tạo", "/Reports/Compliance", "clipboard-data", Permissions.ReportsView),
            new("Tuân thủ theo kỳ", "/Reports/History", "graph-up", Permissions.ReportsView),
            new("Thống kê khoá học", "/Reports/Courses", "bar-chart", Permissions.ReportsView),
            new("Nhân viên của tôi", "/Reports/Team", "people", Permissions.ReportsTeam),
            new("Năng lực nhân viên", "/Reports/Competencies", "graph-up-arrow", Permissions.ReportsTeam),
            new("Báo cáo định kỳ", "/Reports/Subscriptions", "envelope-paper", Permissions.ReportsTeam),
            new("Báo cáo tự dựng", "/Reports/Custom", "table", Permissions.ReportsTeam),
        ]),
        new("Hệ thống",
        [
            new("Người dùng", "/Admin/Users/Index", "person-gear", Permissions.UsersManage),
            new("Phòng ban", "/Admin/Departments", "diagram-2", Permissions.OrgManage),
            new("Nhóm người dùng", "/Admin/Groups", "people", Permissions.UsersManage),
            new("Chức danh", "/Admin/JobTitles", "person-badge", Permissions.OrgManage),
            new("Vai trò & quyền", "/Admin/Roles", "shield-lock", Permissions.RolesManage),
            new("Cấu hình", "/Admin/Settings", "gear", Permissions.SettingsManage),
            new("Mẫu email", "/Admin/EmailTemplates", "envelope-paper", Permissions.SettingsManage),
            new("Webhook", "/Admin/Webhooks", "broadcast", Permissions.SettingsManage),
            new("Sự kiện lỗi", "/Admin/FailedEvents", "exclamation-triangle", Permissions.SettingsManage),
            new("Xuất dữ liệu", "/Admin/Export", "box-arrow-down", Permissions.SettingsManage),
            new("Nhật ký thao tác", "/Admin/Audit", "journal-check", Permissions.AuditView),
            new("Doanh nghiệp (nền tảng)", "/Platform/Tenants", "buildings", null, true),
            new("Theo dõi hệ thống", "/Platform/Monitor", "activity", null, true),
        ]),
    ];

    public static IEnumerable<NavGroup> For(ICurrentUser user) =>
        Groups.Select(g => new NavGroup(g.Title, g.Items.Where(i => i.PlatformOnly ? user.IsPlatformAdmin : i.Permission is null || user.HasPermission(i.Permission)).ToList()))
            .Where(g => g.Items.Count > 0);
}
