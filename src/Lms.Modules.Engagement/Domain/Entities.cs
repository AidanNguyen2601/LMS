using Lms.SharedKernel.Domain;

namespace Lms.Modules.Engagement.Domain;

public enum PointReason { LessonCompleted = 1, CourseCompleted = 2, ExamPassed = 3, PerfectScore = 4, PathCompleted = 5, Manual = 9 }

[NotAudited]
public sealed class PointTransaction : TenantEntity
{
    public Guid UserId { get; set; }
    public int Points { get; set; }
    public PointReason Reason { get; set; }
    /// <summary>Id đối tượng gây ra điểm (bài, khoá, lượt thi) — chống cộng trùng.</summary>
    public Guid RefId { get; set; }
    public string? Note { get; set; }
}

public enum BadgeRule { FirstCourse = 1, CoursesCompleted = 2, PointsReached = 3, PerfectExams = 4, PathsCompleted = 5 }

public sealed class Badge : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Tên biểu tượng Bootstrap Icons, VD: "trophy", "star-fill".</summary>
    public string Icon { get; set; } = "award";
    public string Color { get; set; } = "#f59f00";
    public BadgeRule Rule { get; set; }
    public int Threshold { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}

public sealed class UserBadge : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid BadgeId { get; set; }
    public DateTime AwardedAt { get; set; }
}

[NotAudited]
public sealed class Notification : TenantEntity
{
    public Guid UserId { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public bool EmailSent { get; set; }
}

public enum DevicePlatform { Android = 1, Ios = 2, Web = 3 }

/// <summary>Thiết bị di động/trình duyệt của người dùng nhận thông báo đẩy (token FCM). Một token chỉ thuộc một người dùng tại một thời điểm.</summary>
[NotAudited]
public sealed class DeviceToken : TenantEntity
{
    public Guid UserId { get; set; }
    public DevicePlatform Platform { get; set; }
    public string Token { get; set; } = "";
    public string? DeviceName { get; set; }
    public DateTime LastSeenAt { get; set; }
}

/// <summary>Người dùng tắt thông báo đẩy (push) cho một loại thông báo (mã EmailKinds). Có dòng = đã tắt; không có dòng = vẫn nhận.</summary>
[NotAudited]
public sealed class PushOptOut : TenantEntity
{
    public Guid UserId { get; set; }
    public string Kind { get; set; } = "";
}

// ---------- Khảo sát độc lập và đo mức độ gắn kết ----------

public enum SurveyStatus { Draft = 0, Open = 1, Closed = 2 }
public enum SurveyQuestionType { Rating = 1, Text = 2, Choice = 3 }

/// <summary>Khảo sát gửi cho toàn bộ hoặc một số phòng ban. Ẩn danh: câu trả lời không gắn với người trả lời (chỉ ghi nhận "đã tham gia" để không trả lời hai lần).</summary>
public sealed class Survey : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public bool Anonymous { get; set; } = true;
    /// <summary>Khảo sát gắn kết: tính chỉ số gắn kết từ các câu hỏi chấm điểm.</summary>
    public bool IsEngagement { get; set; }
    public SurveyStatus Status { get; set; } = SurveyStatus.Draft;
    public DateTime? OpenedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    /// <summary>Tự đóng khi đến thời điểm này.</summary>
    public DateTime? CloseAt { get; set; }
    public List<SurveyQuestion> Questions { get; set; } = [];
    public List<SurveyAudience> Audience { get; set; } = [];
}

/// <summary>Phòng ban được khảo sát (kể cả phòng ban con). Không có dòng nào = toàn doanh nghiệp.</summary>
public sealed class SurveyAudience : TenantEntity
{
    public Guid SurveyId { get; set; }
    public Guid DepartmentId { get; set; }
}

public sealed class SurveyQuestion : TenantEntity
{
    public Guid SurveyId { get; set; }
    public string Text { get; set; } = "";
    public SurveyQuestionType Type { get; set; } = SurveyQuestionType.Rating;
    /// <summary>Các lựa chọn (mỗi dòng một lựa chọn) cho câu hỏi dạng chọn.</summary>
    public string? Options { get; set; }
    public bool IsRequired { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Ghi nhận một người đã tham gia (không chứa câu trả lời).</summary>
[NotAudited]
public sealed class SurveyParticipation : TenantEntity
{
    public Guid SurveyId { get; set; }
    public Guid UserId { get; set; }
    public DateTime SubmittedAt { get; set; }
}

[NotAudited]
public sealed class SurveyResponse : TenantEntity
{
    public Guid SurveyId { get; set; }
    /// <summary>Chỉ có khi khảo sát không ẩn danh.</summary>
    public Guid? UserId { get; set; }
    /// <summary>Phòng ban của người trả lời lúc trả lời (để thống kê theo phòng ban; chỉ hiện khi đủ nhóm tối thiểu).</summary>
    public Guid? DepartmentId { get; set; }
    public List<SurveyAnswer> Answers { get; set; } = [];
}

[NotAudited]
public sealed class SurveyAnswer : TenantEntity
{
    public Guid ResponseId { get; set; }
    public Guid QuestionId { get; set; }
    public int? Rating { get; set; }
    public string? Text { get; set; }
    public string? Choice { get; set; }
}

public enum EmailStatus { Pending = 0, Sent = 1, Failed = 2 }

/// <summary>
/// Email chờ gửi (hàng đợi): thông báo ghi email vào đây cùng giao dịch, worker nền gửi song song và gửi lại khi lỗi.
/// Nội dung đã soạn sẵn theo mẫu và ngôn ngữ người nhận. Bản ghi đã gửi/lỗi tự xoá sau 30 ngày.
/// </summary>
[NotAudited]
public sealed class EmailMessage : TenantEntity
{
    public Guid? NotificationId { get; set; }
    public Guid? UserId { get; set; }
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string HtmlBody { get; set; } = "";
    public string? AttachmentName { get; set; }
    public string? AttachmentType { get; set; }
    public byte[]? AttachmentContent { get; set; }
    public EmailStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
}
