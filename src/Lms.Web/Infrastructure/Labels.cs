using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Microsoft.AspNetCore.Html;

namespace Lms.Web.Infrastructure;

/// <summary>Nhãn tiếng Việt và màu badge cho các enum, dùng trong Razor.</summary>
public static class Labels
{
    public static string Of(Lms.Modules.Organization.Domain.DataExportStatus s) => s switch
    {
        Lms.Modules.Organization.Domain.DataExportStatus.Pending => "Đang chờ", Lms.Modules.Organization.Domain.DataExportStatus.Running => "Đang tạo file",
        Lms.Modules.Organization.Domain.DataExportStatus.Ready => "Sẵn sàng tải", Lms.Modules.Organization.Domain.DataExportStatus.Failed => "Thất bại", _ => "Đã hết hạn",
    };
    public static string Of(CourseStatus s) => s switch { CourseStatus.Draft => "Nháp", CourseStatus.Published => "Đã xuất bản", _ => "Lưu trữ" };
    public static string Of(PathStatus s) => s switch { PathStatus.Draft => "Nháp", PathStatus.Published => "Đã xuất bản", _ => "Lưu trữ" };
    public static string Of(ExamStatus s) => s switch { ExamStatus.Draft => "Nháp", ExamStatus.Published => "Đang mở", _ => "Lưu trữ" };
    public static string Of(CourseLevel l) => l switch { CourseLevel.Beginner => "Cơ bản", CourseLevel.Intermediate => "Trung cấp", _ => "Nâng cao" };
    public static string Of(CourseVisibility v) => v == CourseVisibility.Catalog ? "Công khai trong công ty" : "Chỉ người được giao";
    public static string Of(EnrollmentStatus s) => s switch { EnrollmentStatus.NotStarted => "Chưa học", EnrollmentStatus.InProgress => "Đang học", _ => "Hoàn thành" };
    public static string Of(EnrollmentSource s) => s switch { EnrollmentSource.Self => "Tự đăng ký", EnrollmentSource.Assigned => "Được giao", _ => "Quản trị ghi danh" };
    public static string Of(UserStatus s) => s == UserStatus.Active ? "Đang hoạt động" : "Ngưng";
    public static string Of(QuestionType t) => t switch
    {
        QuestionType.SingleChoice => "Một đáp án", QuestionType.MultipleChoice => "Nhiều đáp án", QuestionType.TrueFalse => "Đúng/Sai",
        QuestionType.FillBlank => "Điền khuyết", _ => "Tự luận",
    };
    public static string Of(Difficulty d) => d switch { Difficulty.Easy => "Dễ", Difficulty.Medium => "Trung bình", _ => "Khó" };
    public static string Of(AttemptStatus s) => s switch
    {
        AttemptStatus.InProgress => "Đang làm", AttemptStatus.Submitted => "Đã nộp", AttemptStatus.PendingReview => "Chờ chấm", _ => "Đã chấm",
    };
    public static string Of(ResultVisibility r) => r switch { ResultVisibility.Immediately => "Ngay sau khi nộp", ResultVisibility.AfterClose => "Sau khi đóng đề", _ => "Không hiển thị" };
    public static string Of(AssignmentStatus s) => s switch { AssignmentStatus.Active => "Đang áp dụng", AssignmentStatus.Paused => "Tạm dừng", _ => "Lưu trữ" };
    public static string Of(AudienceKind k) => k switch { AudienceKind.AllUsers => "Toàn công ty", AudienceKind.Department => "Phòng ban", AudienceKind.JobTitle => "Chức danh", AudienceKind.Group => "Nhóm người dùng", _ => "Cá nhân" };
    public static string Of(DueMode m) => m switch { DueMode.None => "Không có hạn", DueMode.FixedDate => "Ngày cố định", _ => "Số ngày sau khi giao" };
    public static string Of(SessionProvider p) => p switch { SessionProvider.Zoom => "Zoom", SessionProvider.Teams => "Microsoft Teams", _ => "Thủ công (dán link)" };
    public static string Of(SessionStatus s) => s switch { SessionStatus.Scheduled => "Sắp diễn ra", SessionStatus.Completed => "Đã diễn ra", _ => "Đã huỷ" };
    public static string Of(LessonType t) => t switch
    {
        LessonType.Video => "Video", LessonType.Document => "Tài liệu", LessonType.Text => "Bài đọc", LessonType.Package => "SCORM / xAPI",
        LessonType.Exam => "Bài thi", LessonType.LiveSession => "Lớp trực tuyến", _ => "Liên kết",
    };
    public static string Of(PackageStandard s) => s switch { PackageStandard.Scorm12 => "SCORM 1.2", PackageStandard.Scorm2004 => "SCORM 2004", PackageStandard.Cmi5 => "cmi5", _ => "xAPI (Tin Can)" };

    public static string Icon(LessonType t) => t switch
    {
        LessonType.Video => "play-circle", LessonType.Document => "file-earmark-text", LessonType.Text => "journal-text", LessonType.Package => "box-seam",
        LessonType.Exam => "patch-question", LessonType.LiveSession => "camera-video", _ => "link-45deg",
    };

    public static IHtmlContent Badge(string text, string tone) => new HtmlString($"<span class=\"badge rounded-pill text-bg-{tone}\">{System.Net.WebUtility.HtmlEncode(text)}</span>");

    public static IHtmlContent Badge(EnrollmentStatus s) => Badge(Of(s), s switch { EnrollmentStatus.Completed => "success", EnrollmentStatus.InProgress => "primary", _ => "secondary" });
    public static IHtmlContent Badge(CourseStatus s) => Badge(Of(s), s switch { CourseStatus.Published => "success", CourseStatus.Draft => "warning", _ => "secondary" });
    public static IHtmlContent Badge(ExamStatus s) => Badge(Of(s), s switch { ExamStatus.Published => "success", ExamStatus.Draft => "warning", _ => "secondary" });
    public static IHtmlContent Badge(PathStatus s) => Badge(Of(s), s switch { PathStatus.Published => "success", PathStatus.Draft => "warning", _ => "secondary" });
    public static IHtmlContent Badge(AttemptStatus s) => Badge(Of(s), s switch { AttemptStatus.Graded => "success", AttemptStatus.PendingReview => "warning", _ => "secondary" });
    public static IHtmlContent Badge(AssignmentStatus s) => Badge(Of(s), s switch { AssignmentStatus.Active => "success", AssignmentStatus.Paused => "warning", _ => "secondary" });
    public static IHtmlContent Badge(ComplianceState s) => Badge(ComplianceCalculator.Label(s), s switch
    {
        ComplianceState.CompletedOnTime => "success", ComplianceState.CompletedLate => "info", ComplianceState.Overdue => "danger",
        ComplianceState.InProgress => "primary", ComplianceState.Exempt => "light", _ => "secondary",
    });

    public static string Minutes(int minutes) => minutes <= 0 ? "" : minutes < 60 ? $"{minutes} phút" : $"{minutes / 60} giờ{(minutes % 60 > 0 ? $" {minutes % 60} phút" : "")}";
}

public static class Branding
{
    /// <summary>URL logo doanh nghiệp (null nếu chưa có). Tham số v đổi khi đổi logo → trình duyệt không dùng ảnh cũ.</summary>
    public static string? LogoUrl(Tenant? t) =>
        t?.LogoKey is { } key ? $"/files/logo/{t.Id}?v={Path.GetFileName(key)[..Math.Min(12, Path.GetFileName(key).Length)]}" : null;
}

/// <summary>Nhãn kế hoạch & ngân sách đào tạo.</summary>
public static class PlanLabels
{
    public static string Of(PlanStatus s) => s switch
    {
        PlanStatus.Draft => "Nháp", PlanStatus.Submitted => "Chờ duyệt", PlanStatus.Approved => "Đã duyệt", PlanStatus.Rejected => "Từ chối", _ => "Đã đóng",
    };
    public static IHtmlContent Badge(PlanStatus s) => Labels.Badge(Of(s), s switch
    {
        PlanStatus.Draft => "secondary", PlanStatus.Submitted => "warning", PlanStatus.Approved => "success", PlanStatus.Rejected => "danger", _ => "dark",
    });
    public static string Of(PlanItemStatus s) => s switch
    {
        PlanItemStatus.Planned => "Kế hoạch", PlanItemStatus.InProgress => "Đang thực hiện", PlanItemStatus.Done => "Hoàn thành", _ => "Huỷ",
    };
    public static IHtmlContent Badge(PlanItemStatus s) => Labels.Badge(Of(s), s switch
    {
        PlanItemStatus.Done => "success", PlanItemStatus.InProgress => "primary", PlanItemStatus.Cancelled => "secondary", _ => "light text-dark border",
    });
    public static string Of(DeliveryMethod d) => d switch
    {
        DeliveryMethod.Online => "Trực tuyến", DeliveryMethod.Classroom => "Tập trung", DeliveryMethod.Blended => "Kết hợp", _ => "Thuê ngoài",
    };
    public static string Of(ExpenseCategory c) => Lms.Modules.Training.Application.ExpenseLabels.Of(c);
    private static readonly System.Globalization.CultureInfo Vi = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
    /// <summary>Tiền VND: 12.500.000 đ</summary>
    public static string Money(decimal v) => v.ToString("#,0", Vi) + " đ";
}
