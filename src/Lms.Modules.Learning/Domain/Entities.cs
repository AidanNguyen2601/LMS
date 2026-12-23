using Lms.SharedKernel.Domain;

namespace Lms.Modules.Learning.Domain;

public sealed class Category : TenantEntity
{
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Description { get; set; }
    public Guid? ParentId { get; set; }
    public int SortOrder { get; set; }
}

public enum CourseStatus { Draft = 0, Published = 1, Archived = 2 }
public enum CourseLevel { Beginner = 1, Intermediate = 2, Advanced = 3 }
/// <summary>Catalog: ai cũng thấy và tự ghi danh được. AssignedOnly: chỉ người được giao/ghi danh mới thấy.</summary>
public enum CourseVisibility { Catalog = 1, AssignedOnly = 2 }

public sealed class Course : TenantEntity
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string? ThumbnailKey { get; set; }
    public CourseLevel Level { get; set; } = CourseLevel.Beginner;
    public int EstimatedMinutes { get; set; }
    public CourseStatus Status { get; set; } = CourseStatus.Draft;
    public CourseVisibility Visibility { get; set; } = CourseVisibility.Catalog;
    /// <summary>Khoá mẫu (thư viện nội dung): ẩn khỏi danh mục học viên, chỉ dùng để tạo khoá học mới bằng cách sao chép.</summary>
    public bool IsTemplate { get; set; }
    /// <summary>Khoá mẫu của quản trị nền tảng chia sẻ cho mọi doanh nghiệp (chỉ áp dụng cho khoá thuộc doanh nghiệp nền tảng).</summary>
    public bool IsSharedTemplate { get; set; }
    public bool SelfEnrollAllowed { get; set; } = true;
    /// <summary>Bắt buộc học tuần tự: phải xong bài bắt buộc trước mới mở bài sau.</summary>
    public bool SequentialLessons { get; set; }
    public bool CertificateEnabled { get; set; } = true;
    /// <summary>Chứng chỉ hết hạn sau N tháng (đào tạo định kỳ: an toàn lao động, PCCC...). Null = vĩnh viễn.</summary>
    public int? CertificateValidityMonths { get; set; }
    public Guid? OwnerId { get; set; }
    public string? Tags { get; set; }
    public DateTime? PublishedAt { get; set; }
    public List<CourseSection> Sections { get; set; } = [];
    public List<Lesson> Lessons { get; set; } = [];
}

public sealed class CourseSection : TenantEntity
{
    public Guid CourseId { get; set; }
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
}

public enum LessonType
{
    Video = 1,        // video tải lên hoặc link (YouTube/Vimeo/mp4)
    Document = 2,     // PDF, Word, PowerPoint
    Text = 3,         // nội dung soạn trực tiếp
    Package = 4,      // gói SCORM 1.2 / 2004 / xAPI
    Exam = 5,         // bài thi (module Thi)
    LiveSession = 6,  // lớp học trực tuyến Zoom/Teams
    ExternalLink = 7, // liên kết ngoài
}

/// <summary>Trạng thái chuyển video sang HLS (phát theo từng đoạn, tua nhanh, hợp mạng yếu).</summary>
public enum HlsStatus { None = 0, Pending = 1, Processing = 2, Ready = 3, Failed = 4 }
/// <summary>Trạng thái tạo bản PDF để xem trực tiếp tài liệu Office (Word, PowerPoint, Excel) trên trình duyệt.</summary>
public enum PreviewStatus { None = 0, Pending = 1, Processing = 2, Ready = 3, Failed = 4 }

public sealed class Lesson : TenantEntity
{
    public Guid CourseId { get; set; }
    public Guid SectionId { get; set; }
    public string Title { get; set; } = "";
    public LessonType Type { get; set; }
    public int SortOrder { get; set; }
    public int DurationMinutes { get; set; }
    public bool IsRequired { get; set; } = true;
    /// <summary>Cho xem thử khi chưa ghi danh.</summary>
    public bool IsPreview { get; set; }
    public string? Body { get; set; }
    public string? MediaUrl { get; set; }
    public string? FileKey { get; set; }
    public string? FileName { get; set; }
    /// <summary>Bản HLS của video tải lên (thư mục chứa index.m3u8 + các đoạn .ts). Chỉ dùng khi Ready; không sẵn sàng thì phát file gốc.</summary>
    public HlsStatus HlsStatus { get; set; }
    public string? HlsKey { get; set; }
    public string? HlsError { get; set; }
    /// <summary>Bản PDF của tài liệu Office (file .pdf trong kho lưu trữ). Chỉ dùng khi Ready; chưa xong/lỗi thì học viên tải file gốc.</summary>
    public PreviewStatus PreviewStatus { get; set; }
    public string? PreviewKey { get; set; }
    public string? PreviewError { get; set; }
    public string? ExternalUrl { get; set; }
    public Guid? PackageId { get; set; }
    public Guid? ExamId { get; set; }
    public Guid? SessionId { get; set; }
    /// <summary>Video: xem tối thiểu bao nhiêu % thì tính hoàn thành.</summary>
    public int MinWatchPercent { get; set; } = 90;
}

public enum PathStatus { Draft = 0, Published = 1, Archived = 2 }

public sealed class LearningPath : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public PathStatus Status { get; set; } = PathStatus.Draft;
    public bool IsSequential { get; set; } = true;
    public bool CertificateEnabled { get; set; } = true;
    public CourseVisibility Visibility { get; set; } = CourseVisibility.Catalog;
    public List<LearningPathItem> Items { get; set; } = [];
}

public sealed class LearningPathItem : TenantEntity
{
    public Guid PathId { get; set; }
    public Guid CourseId { get; set; }
    public Course? Course { get; set; }
    public int SortOrder { get; set; }
    public bool IsRequired { get; set; } = true;
}

public enum EnrollmentStatus { NotStarted = 0, InProgress = 1, Completed = 2 }
public enum EnrollmentSource { Self = 1, Assigned = 2, Admin = 3 }

public sealed class Enrollment : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Course? Course { get; set; }
    public EnrollmentSource Source { get; set; }
    public EnrollmentStatus Status { get; set; }
    public int ProgressPercent { get; set; }
    public DateTime EnrolledAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? DueAt { get; set; }
    public DateTime? LastAccessedAt { get; set; }
    public Guid? LastLessonId { get; set; }
    /// <summary>Chu kỳ học (tăng khi đào tạo lại định kỳ).</summary>
    public int Cycle { get; set; } = 1;
    /// <summary>Chỉ được ghi danh qua lộ trình (không giao/đăng ký trực tiếp) → áp dụng khoá tuần tự của lộ trình.</summary>
    public bool ViaPathOnly { get; set; }
    /// <summary>Đợt khai giảng đã đăng ký (nếu có).</summary>
    public Guid? IntakeId { get; set; }
}

[NotAudited]
public sealed class LessonProgress : TenantEntity
{
    public Guid EnrollmentId { get; set; }
    public Guid UserId { get; set; }
    public Guid LessonId { get; set; }
    public EnrollmentStatus Status { get; set; }
    public int ProgressPercent { get; set; }
    public int TimeSpentSeconds { get; set; }
    public int PositionSeconds { get; set; }
    public int MaxPositionSeconds { get; set; }
    public int DurationSeconds { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime LastAccessedAt { get; set; }
}

/// <summary>Lịch sử hoàn thành (bảng điểm/transcript) — nguồn dữ liệu cho báo cáo tuân thủ và chứng chỉ.</summary>
public sealed class CourseCompletion : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Guid EnrollmentId { get; set; }
    public int Cycle { get; set; }
    public DateTime CompletedAt { get; set; }
    public decimal? Score { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public Guid? CertificateId { get; set; }
}

public sealed class PathEnrollment : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid PathId { get; set; }
    public LearningPath? Path { get; set; }
    public EnrollmentSource Source { get; set; }
    public EnrollmentStatus Status { get; set; }
    public int ProgressPercent { get; set; }
    public DateTime EnrolledAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? DueAt { get; set; }
}

public enum PackageStandard { Scorm12 = 1, Scorm2004 = 2, Xapi = 3, Cmi5 = 4 }

public sealed class ContentPackage : TenantEntity
{
    public string Title { get; set; } = "";
    public PackageStandard Standard { get; set; }
    public string StorageFolder { get; set; } = "";
    public string LaunchPath { get; set; } = "";
    /// <summary>xAPI: activity id gốc trong tincan.xml. cmi5: id của AU.</summary>
    public string? ActivityId { get; set; }
    /// <summary>cmi5: điều kiện hoàn thành của AU (Passed, Completed, CompletedAndPassed, CompletedOrPassed, NotApplicable).</summary>
    public string? MoveOn { get; set; }
    /// <summary>cmi5: điểm đạt (0–1) truyền cho AU qua LMS.LaunchData.</summary>
    public decimal? MasteryScore { get; set; }
    public long SizeBytes { get; set; }
    public string OriginalFileName { get; set; } = "";
    /// <summary>cmi5 nhiều AU: tên AU (gói tên "Tên gói — tên AU") và thứ tự AU trong cmi5.xml. Các AU cùng gói dùng chung StorageFolder.</summary>
    public string? UnitTitle { get; set; }
    public int SortOrder { get; set; }
}

[NotAudited]
public sealed class ScormRuntime : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid LessonId { get; set; }
    public Guid PackageId { get; set; }
    public string DataJson { get; set; } = "{}";
    public string? CompletionStatus { get; set; }
    public string? SuccessStatus { get; set; }
    public decimal? ScoreRaw { get; set; }
}

[NotAudited]
public sealed class XapiStatement : TenantEntity
{
    public Guid StatementId { get; set; }
    public Guid? UserId { get; set; }
    public string Verb { get; set; } = "";
    public string ActivityId { get; set; } = "";
    public Guid? Registration { get; set; }
    public string Raw { get; set; } = "{}";
    public DateTime Timestamp { get; set; }
    /// <summary>Định danh người thực hiện (actor) dạng chuẩn hoá — lọc agent=.</summary>
    public string? ActorKey { get; set; }
    /// <summary>Mọi activity liên quan (object, contextActivities, sub-statement), mỗi id một dòng, có dòng trống bao hai đầu — lọc related_activities.</summary>
    public string RelatedActivities { get; set; } = "";
    /// <summary>Mọi agent liên quan (actor, object, authority, instructor, team...) — lọc related_agents.</summary>
    public string RelatedAgents { get; set; } = "";
    /// <summary>Đã bị vô hiệu bởi statement "voided" (xAPI §4.3): không trả trong truy vấn thường, chỉ lấy được qua voidedStatementId.</summary>
    public bool Voided { get; set; }
}

/// <summary>Mã fetch của cmi5 (dùng một lần, có hạn): chỉ lưu băm SHA-256 — máy chủ nào cũng đổi được (không cần sticky session).</summary>
[NotAudited]
public sealed class Cmi5FetchToken : TenantEntity
{
    public string TokenHash { get; set; } = "";
    public Guid UserId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public enum XapiDocumentKind { State = 1, ActivityProfile = 2, AgentProfile = 3 }

/// <summary>
/// Tài liệu của xAPI Document API (State / Activity Profile / Agent Profile). Khoá duy nhất dùng giá trị rỗng thay cho null
/// (UserId = Guid.Empty cho Activity Profile; ActivityId/DocId rỗng khi không áp dụng; Registration = Guid.Empty khi không có).
/// </summary>
[NotAudited]
public sealed class XapiDocument : TenantEntity
{
    public XapiDocumentKind Kind { get; set; }
    public Guid UserId { get; set; }
    public string ActivityId { get; set; } = "";
    public Guid Registration { get; set; }
    public string DocId { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public byte[] Content { get; set; } = [];
    public string ETag { get; set; } = "";
}

/// <summary>
/// Đợt khai giảng (cohort) của một khoá học: khoảng thời gian cho phép đăng ký, sĩ số tối đa và hạn hoàn thành chung.
/// Khoá học có ít nhất một đợt thì học viên chỉ tự đăng ký được qua một đợt đang mở (giao bắt buộc/ghi danh bởi quản trị không bị ảnh hưởng).
/// </summary>
public sealed class CourseIntake : TenantEntity
{
    public Guid CourseId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Mở đăng ký từ (null = mở ngay).</summary>
    public DateTime? OpenAt { get; set; }
    /// <summary>Đóng đăng ký lúc (null = không giới hạn).</summary>
    public DateTime? CloseAt { get; set; }
    /// <summary>Hạn hoàn thành chung cho cả đợt; thành hạn của ghi danh (null = không hạn).</summary>
    public DateTime? EndAt { get; set; }
    /// <summary>Sĩ số tối đa (null = không giới hạn).</summary>
    public int? Capacity { get; set; }
}

// ---------- Hỏi đáp theo khoá học và ghi chú cá nhân ----------

/// <summary>Câu hỏi trong diễn đàn hỏi đáp của một khoá học (học viên đã ghi danh hoặc người quản lý khoá học đặt câu hỏi).</summary>
public sealed class CourseThread : TenantEntity
{
    public Guid CourseId { get; set; }
    /// <summary>Bài học liên quan (nếu hỏi từ một bài).</summary>
    public Guid? LessonId { get; set; }
    public Guid UserId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>Đã có câu trả lời được chọn là đúng.</summary>
    public bool Resolved { get; set; }
    public DateTime LastActivityAt { get; set; }
}

public sealed class CourseReply : TenantEntity
{
    public Guid ThreadId { get; set; }
    public Guid UserId { get; set; }
    public string Body { get; set; } = "";
    /// <summary>Người hỏi (hoặc quản lý khoá) chọn là câu trả lời đúng.</summary>
    public bool Accepted { get; set; }
}

/// <summary>Ghi chú riêng của học viên trên một bài học (kèm đánh dấu để xem lại).</summary>
public sealed class LessonNote : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Guid LessonId { get; set; }
    public string Text { get; set; } = "";
    public bool Bookmarked { get; set; }
}
