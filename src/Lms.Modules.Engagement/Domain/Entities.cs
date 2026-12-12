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
