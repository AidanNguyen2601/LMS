using Lms.SharedKernel.Domain;

namespace Lms.Modules.Training.Domain;

public enum AssignmentTargetType { Course = 1, LearningPath = 2 }
public enum DueMode { None = 0, FixedDate = 1, DaysAfterAssigned = 2 }
public enum AssignmentStatus { Active = 1, Paused = 2, Archived = 3 }

/// <summary>Giao đào tạo: một khoá học/lộ trình cho một nhóm đối tượng, có hạn, nhắc nhở, đào tạo lại định kỳ.</summary>
public sealed class TrainingAssignment : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public AssignmentTargetType TargetType { get; set; } = AssignmentTargetType.Course;
    public Guid? CourseId { get; set; }
    public Guid? LearningPathId { get; set; }
    public bool IsMandatory { get; set; } = true;
    public DueMode DueMode { get; set; } = DueMode.DaysAfterAssigned;
    public DateTime? DueDate { get; set; }
    public int? DueDays { get; set; } = 30;
    /// <summary>Đào tạo lại sau N tháng kể từ ngày hoàn thành (VD: an toàn lao động 12 tháng).</summary>
    public int? RecurrenceMonths { get; set; }
    public AssignmentStatus Status { get; set; } = AssignmentStatus.Active;
    /// <summary>Tự giao cho nhân viên mới thuộc đối tượng (job nền đồng bộ định kỳ).</summary>
    public bool AutoAssignNewUsers { get; set; } = true;
    public string ReminderDaysBefore { get; set; } = "7,3,1";
    public int OverdueReminderEveryDays { get; set; } = 3;
    public bool EscalateToManager { get; set; } = true;
    public bool NotifyOnAssign { get; set; } = true;
    public DateTime? LastSyncedAt { get; set; }
    public List<AssignmentAudience> Audiences { get; set; } = [];
}

public enum AudienceKind { AllUsers = 1, Department = 2, JobTitle = 3, User = 4, Group = 5 }

public sealed class AssignmentAudience : TenantEntity
{
    public Guid AssignmentId { get; set; }
    public AudienceKind Kind { get; set; }
    public Guid? RefId { get; set; }
    public bool IncludeSubDepartments { get; set; } = true;
}

public enum TargetStatus { Assigned = 0, Completed = 2, Exempt = 3 }

/// <summary>Một người được giao trong một chu kỳ.</summary>
public sealed class AssignmentTarget : TenantEntity
{
    public Guid AssignmentId { get; set; }
    public Guid UserId { get; set; }
    public int Cycle { get; set; } = 1;
    public DateTime AssignedAt { get; set; }
    public DateTime? DueAt { get; set; }
    public TargetStatus Status { get; set; }
    public DateTime? CompletedAt { get; set; }
    public Guid? EnrollmentId { get; set; }
    public Guid? PathEnrollmentId { get; set; }
    public string? ExemptReason { get; set; }
}

public enum ReminderKind { Assigned = 1, DueSoon = 2, Overdue = 3, ManagerEscalation = 4, SessionUpcoming = 5 }

[NotAudited]
public sealed class ReminderLog : TenantEntity
{
    public Guid? TargetId { get; set; }
    public ReminderKind Kind { get; set; }
    public string DedupKey { get; set; } = "";
    public DateTime SentAt { get; set; }
    public Guid RecipientUserId { get; set; }
}

public enum SessionProvider { Manual = 1, Zoom = 2, Teams = 3 }
public enum SessionStatus { Scheduled = 1, Completed = 2, Cancelled = 3 }

/// <summary>Trạng thái chỗ của người đăng ký: đã có chỗ, chờ duyệt, hoặc ở danh sách chờ khi lớp đầy.</summary>
public enum AttendeeStatus { Confirmed = 0, PendingApproval = 1, Waitlist = 2 }

/// <summary>Lớp học trực tuyến/tập trung (ILT/VILT).</summary>
public sealed class VirtualSession : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid? CourseId { get; set; }
    public SessionProvider Provider { get; set; } = SessionProvider.Manual;
    public DateTime StartAt { get; set; }
    public int DurationMinutes { get; set; } = 60;
    public string? JoinUrl { get; set; }
    public string? HostUrl { get; set; }
    public string? ExternalId { get; set; }
    public string? Location { get; set; }
    public Guid? InstructorId { get; set; }
    /// <summary>Hồ sơ giảng viên (để tính giờ giảng, chi phí, đánh giá, trùng lịch).</summary>
    public Guid? InstructorProfileId { get; set; }
    /// <summary>Khoản chi phí giảng viên đã ghi vào kế hoạch ngân sách (chống ghi hai lần).</summary>
    public Guid? InstructorExpenseId { get; set; }
    public int? Capacity { get; set; }
    /// <summary>Cho học viên tự đăng ký (lớp xuất hiện ở "Lớp mở đăng ký").</summary>
    public bool SelfRegistration { get; set; }
    /// <summary>Đăng ký phải được quản lý trực tiếp (hoặc bộ phận đào tạo) duyệt.</summary>
    public bool RequireApproval { get; set; }
    /// <summary>Khoá bí mật sinh mã điểm danh QR đổi theo phút.</summary>
    public string CheckInSecret { get; set; } = "";
    public SessionStatus Status { get; set; } = SessionStatus.Scheduled;
    /// <summary>Lần nhập điểm danh từ báo cáo Zoom/Teams thành công gần nhất.</summary>
    public DateTime? AttendanceImportedAt { get; set; }
    /// <summary>Lần thử lấy báo cáo gần nhất (job tự điểm danh không gọi dồn dập khi báo cáo chưa sẵn sàng).</summary>
    public DateTime? AttendanceImportAttemptAt { get; set; }
    public List<SessionAttendee> Attendees { get; set; } = [];
}

public sealed class SessionAttendee : TenantEntity
{
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public DateTime RegisteredAt { get; set; }
    public bool Attended { get; set; }
    public DateTime? CheckedInAt { get; set; }
    /// <summary>Số giây có mặt theo báo cáo Zoom/Teams (null = điểm danh tay).</summary>
    public int? AttendedSeconds { get; set; }
    public AttendeeStatus Status { get; set; } = AttendeeStatus.Confirmed;
    /// <summary>Đánh giá sau lớp: nội dung/tổ chức và giảng viên (1–5), nhận xét.</summary>
    public int? Rating { get; set; }
    public int? InstructorRating { get; set; }
    public string? Feedback { get; set; }
}

public enum PlanStatus { Draft = 0, Submitted = 1, Approved = 2, Rejected = 3, Closed = 4 }

/// <summary>Kế hoạch đào tạo năm (toàn công ty hoặc một phòng ban) kèm ngân sách. Quy trình: Nháp → Gửi duyệt → Đã duyệt/Từ chối → Đóng.</summary>
public sealed class TrainingPlan : TenantEntity
{
    public int Year { get; set; }
    public string Title { get; set; } = "";
    /// <summary>Null = toàn doanh nghiệp.</summary>
    public Guid? DepartmentId { get; set; }
    public decimal BudgetAmount { get; set; }
    public string? Notes { get; set; }
    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public Guid? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public List<TrainingPlanItem> Items { get; set; } = [];
}

public enum DeliveryMethod { Online = 1, Classroom = 2, Blended = 3, External = 4 }
public enum PlanItemStatus { Planned = 0, InProgress = 1, Done = 2, Cancelled = 3 }

/// <summary>Một hạng mục trong kế hoạch: chương trình đào tạo, thời gian, số học viên, chi phí dự kiến; gắn đợt giao để theo dõi thực hiện.</summary>
public sealed class TrainingPlanItem : TenantEntity
{
    public Guid PlanId { get; set; }
    public string Title { get; set; } = "";
    public Guid? CourseId { get; set; }
    public Guid? LearningPathId { get; set; }
    /// <summary>Đợt giao đào tạo thực hiện hạng mục (lấy số người hoàn thành).</summary>
    public Guid? AssignmentId { get; set; }
    /// <summary>Tháng dự kiến (1–12).</summary>
    public int PlannedMonth { get; set; } = 1;
    public DeliveryMethod Delivery { get; set; } = DeliveryMethod.Online;
    public string? Provider { get; set; }
    public int TargetLearners { get; set; }
    public decimal EstimatedCost { get; set; }
    public PlanItemStatus Status { get; set; } = PlanItemStatus.Planned;
    public int SortOrder { get; set; }
}

public enum ExpenseCategory { Instructor = 1, Venue = 2, Material = 3, Travel = 4, ExternalCourse = 5, Platform = 6, Other = 9 }

/// <summary>Chi phí đào tạo thực tế (chứng từ). Gắn hạng mục nếu có; không gắn = chi phí chung của kế hoạch.</summary>
public sealed class TrainingExpense : TenantEntity
{
    public Guid PlanId { get; set; }
    public Guid? ItemId { get; set; }
    public DateOnly SpentOn { get; set; }
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Other;
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Vendor { get; set; }
    public string? InvoiceNo { get; set; }
    /// <summary>Phòng ban chịu chi phí (một trong các phòng ban đã được phân bổ ngân sách); null = chung.</summary>
    public Guid? DepartmentId { get; set; }
}

// ---------- Đánh giá sau đào tạo (Kirkpatrick) ----------

/// <summary>Cấp đánh giá Kirkpatrick: 1 Phản ứng (học viên), 3 Hành vi (quản lý). Cấp 2 lấy từ điểm thi, cấp 4 từ chỉ số kết quả.</summary>
public enum EvaluationLevel { Reaction = 1, Behavior = 3 }
public enum EvaluationQuestionType { Rating = 1, Text = 2 }

/// <summary>Mẫu phiếu đánh giá (bộ câu hỏi), dùng lại cho nhiều khoá học.</summary>
public sealed class EvaluationForm : TenantEntity
{
    public string Title { get; set; } = "";
    public EvaluationLevel Level { get; set; } = EvaluationLevel.Reaction;
    public string? Intro { get; set; }
    public bool IsActive { get; set; } = true;
    public List<EvaluationQuestion> Questions { get; set; } = [];
}

public sealed class EvaluationQuestion : TenantEntity
{
    public Guid FormId { get; set; }
    public string Text { get; set; } = "";
    public EvaluationQuestionType Type { get; set; } = EvaluationQuestionType.Rating;
    public bool IsRequired { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Thiết lập đánh giá của một khoá học: phiếu cấp 1, phiếu cấp 3 (sau N ngày), đề kiểm tra đầu vào (so sánh cấp 2).</summary>
public sealed class CourseEvaluationSetting : TenantEntity
{
    public Guid CourseId { get; set; }
    public Guid? ReactionFormId { get; set; }
    public Guid? BehaviorFormId { get; set; }
    public int BehaviorDelayDays { get; set; } = 60;
    /// <summary>Đề thi kiểm tra đầu vào (module Thi) — so sánh với điểm thi cuối khoá.</summary>
    public Guid? PreTestExamId { get; set; }
}

public enum EvaluationRequestStatus { Pending = 0, Submitted = 1, Cancelled = 2 }

/// <summary>Một phiếu cần trả lời: cấp 1 cho học viên, cấp 3 cho quản lý trực tiếp (về nhân viên SubjectUserId).</summary>
public sealed class EvaluationRequest : TenantEntity
{
    public Guid FormId { get; set; }
    public EvaluationLevel Level { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Lần hoàn thành khoá học (CourseCompletion) sinh ra phiếu — mỗi lần hoàn thành một phiếu mỗi cấp.</summary>
    public Guid CompletionId { get; set; }
    /// <summary>Nhân viên được đánh giá (học viên).</summary>
    public Guid SubjectUserId { get; set; }
    /// <summary>Người trả lời: học viên (cấp 1) hoặc quản lý (cấp 3).</summary>
    public Guid RespondentId { get; set; }
    public DateTime AvailableAt { get; set; }
    public bool Notified { get; set; }
    /// <summary>Số lần đã nhắc lại phiếu chưa trả lời và thời điểm nhắc gần nhất (xem EvaluationReminderRules).</summary>
    public int ReminderCount { get; set; }
    public DateTime? LastReminderAt { get; set; }
    public EvaluationRequestStatus Status { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public List<EvaluationAnswer> Answers { get; set; } = [];
}

[NotAudited]
public sealed class EvaluationAnswer : TenantEntity
{
    public Guid RequestId { get; set; }
    public Guid QuestionId { get; set; }
    public int? Rating { get; set; }
    public string? Text { get; set; }
}

/// <summary>Cấp 4 — Kết quả: chỉ số kinh doanh gắn với khoá học (VD: số sự cố bảo mật/tháng, tỷ lệ khiếu nại).</summary>
public sealed class ResultMetric : TenantEntity
{
    public Guid CourseId { get; set; }
    public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public decimal Baseline { get; set; }
    public decimal Target { get; set; }
    public decimal? Actual { get; set; }
    public DateOnly? MeasuredOn { get; set; }
    public string? Note { get; set; }
    /// <summary>Giá trị quy đổi (đồng) của mỗi đơn vị cải thiện theo hướng mục tiêu, trong kỳ đo — dùng tính lợi ích/ROI (cấp 5). Null = chưa quy đổi.</summary>
    public decimal? ValuePerUnit { get; set; }
}

/// <summary>Phân bổ một phần ngân sách kế hoạch cho một phòng ban (con của phạm vi kế hoạch). Khoá theo trạng thái kế hoạch như ngân sách.</summary>
public sealed class TrainingPlanAllocation : TenantEntity
{
    public Guid PlanId { get; set; }
    public Guid DepartmentId { get; set; }
    public decimal Amount { get; set; }
}

// ---------- Đề xuất đào tạo (nhân viên/quản lý đề xuất, có luồng duyệt) ----------

public enum TrainingRequestStatus { Pending = 0, Approved = 1, Rejected = 2, Cancelled = 3 }

/// <summary>Đề xuất đào tạo của nhân viên (khoá nội bộ hoặc khoá/hội thảo bên ngoài). Quản lý trực tiếp hoặc bộ phận đào tạo duyệt; duyệt xong ghi danh khoá nội bộ và/hoặc ghi chi phí vào kế hoạch ngân sách.</summary>
public sealed class TrainingRequest : TenantEntity
{
    public Guid UserId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>Khoá nội bộ trong hệ thống (nếu có).</summary>
    public Guid? CourseId { get; set; }
    public string? Provider { get; set; }
    public string? Url { get; set; }
    public DateOnly? StartDate { get; set; }
    public decimal EstimatedCost { get; set; }
    public string Reason { get; set; } = "";
    public TrainingRequestStatus Status { get; set; } = TrainingRequestStatus.Pending;
    /// <summary>Quản lý trực tiếp của người đề xuất tại thời điểm gửi (người nhận thông báo duyệt).</summary>
    public Guid? ManagerId { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    /// <summary>Kế hoạch ngân sách và chi phí đã ghi khi duyệt.</summary>
    public Guid? PlanId { get; set; }
    public Guid? ExpenseId { get; set; }
}

// ---------- Giảng viên và đối tác đào tạo ----------

public enum InstructorKind { Internal = 1, External = 2 }

/// <summary>Hồ sơ giảng viên: nội bộ (gắn tài khoản) hoặc thuê ngoài/đối tác; kèm chuyên môn và đơn giá giờ giảng để tính chi phí.</summary>
public sealed class InstructorProfile : TenantEntity
{
    public InstructorKind Kind { get; set; } = InstructorKind.Internal;
    /// <summary>Tài khoản hệ thống (giảng viên nội bộ).</summary>
    public Guid? UserId { get; set; }
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    /// <summary>Đơn vị/đối tác của giảng viên ngoài.</summary>
    public string? Organization { get; set; }
    public string? Expertise { get; set; }
    public decimal HourlyRate { get; set; }
    public string? Bio { get; set; }
    public bool IsActive { get; set; } = true;
}

// ---------- Khung năng lực ----------

/// <summary>Một năng lực/kỹ năng (VD: Quản lý dự án). Cấp độ từ 1 đến 5.</summary>
public sealed class Competency : TenantEntity
{
    public const int MaxLevel = 5;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Khoá học giúp đạt tới một cấp độ của năng lực (hoàn thành khoá = đạt cấp GrantsLevel).</summary>
public sealed class CompetencyCourse : TenantEntity
{
    public Guid CompetencyId { get; set; }
    public Guid CourseId { get; set; }
    public int GrantsLevel { get; set; }
}

/// <summary>Cấp độ năng lực yêu cầu của một chức danh.</summary>
public sealed class JobTitleCompetency : TenantEntity
{
    public Guid JobTitleId { get; set; }
    public Guid CompetencyId { get; set; }
    public int RequiredLevel { get; set; }
}

/// <summary>Cấp độ do quản lý/bộ phận đào tạo đánh giá cho một người (mỗi người một dòng cho mỗi năng lực, lần đánh giá mới nhất).</summary>
public sealed class UserCompetency : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid CompetencyId { get; set; }
    public int Level { get; set; }
    public Guid AssessedBy { get; set; }
    public DateTime AssessedAt { get; set; }
    public string? Note { get; set; }
}

// ---------- Kế hoạch phát triển cá nhân (IDP) ----------

public enum DevelopmentPlanStatus { Draft = 0, Submitted = 1, Approved = 2, Rejected = 3 }
public enum DevelopmentGoalStatus { Planned = 0, InProgress = 1, Done = 2, Cancelled = 3 }

/// <summary>Kế hoạch phát triển cá nhân theo năm: nhân viên đặt mục tiêu, quản lý duyệt, theo dõi tiến độ.</summary>
public sealed class DevelopmentPlan : TenantEntity
{
    public Guid UserId { get; set; }
    public int Year { get; set; }
    public DevelopmentPlanStatus Status { get; set; } = DevelopmentPlanStatus.Draft;
    public DateTime? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public List<DevelopmentGoal> Goals { get; set; } = [];
}

public sealed class DevelopmentGoal : TenantEntity
{
    public Guid PlanId { get; set; }
    public string Title { get; set; } = "";
    public Guid? CompetencyId { get; set; }
    /// <summary>Khoá học thực hiện mục tiêu: hoàn thành khoá thì mục tiêu tự tính là hoàn thành.</summary>
    public Guid? CourseId { get; set; }
    public DateOnly? TargetDate { get; set; }
    public DevelopmentGoalStatus Status { get; set; } = DevelopmentGoalStatus.Planned;
    public string? Note { get; set; }
    public int SortOrder { get; set; }
}

// ---------- Báo cáo gửi định kỳ ----------
public enum ReportFrequency { Weekly = 0, Monthly = 1 }
public enum ReportScope { Organization = 0, Team = 1 }

/// <summary>Đăng ký nhận báo cáo tuân thủ đào tạo qua chuông + email theo tuần/tháng (toàn doanh nghiệp hoặc nhân viên cấp dưới).</summary>
public sealed class ReportSubscription : TenantEntity
{
    public Guid UserId { get; set; }
    public ReportScope Scope { get; set; }
    public ReportFrequency Frequency { get; set; }
    public bool Active { get; set; } = true;
    public DateTime? LastSentAt { get; set; }
}

// ---------- Báo cáo tự dựng ----------
public enum ReportDataset { Assignments = 0, Enrollments = 1, ExamAttempts = 2, Certificates = 3, Expenses = 4 }

/// <summary>Định nghĩa báo cáo do người dùng tự dựng (chỉ chủ báo cáo xem); phạm vi dữ liệu theo quyền của chủ báo cáo tại lúc chạy.</summary>
public sealed class CustomReport : TenantEntity
{
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public ReportDataset Dataset { get; set; }
    /// <summary>Khoá cột, cách nhau dấu phẩy (xem CustomReportRules).</summary>
    public string Columns { get; set; } = "";
    public Guid? DepartmentId { get; set; }
    /// <summary>Chỉ thành viên của nhóm người dùng (null = không lọc).</summary>
    public Guid? GroupId { get; set; }
    public string? Status { get; set; }
    /// <summary>Chỉ lấy dữ liệu giao/ghi danh trong N ngày gần đây; null = tất cả.</summary>
    public int? Days { get; set; }
    public string? GroupBy { get; set; }
    /// <summary>Gửi CSV qua email theo lịch; null = không gửi.</summary>
    public ReportFrequency? Schedule { get; set; }
    public DateTime? LastSentAt { get; set; }
}

// ---------- Kế hoạch kế nhiệm ----------
public enum SuccessionCriticality { Low = 0, Medium = 1, High = 2 }
/// <summary>Mức sẵn sàng đảm nhận vị trí.</summary>
public enum SuccessionReadiness { ReadyNow = 0, OneToTwoYears = 1, ThreeOrMoreYears = 2 }

/// <summary>Vị trí then chốt cần có người kế nhiệm. Năng lực yêu cầu lấy từ ma trận của chức danh đích.</summary>
public sealed class SuccessionPlan : TenantEntity
{
    public string Title { get; set; } = "";
    /// <summary>Chức danh của vị trí (xác định năng lực yêu cầu để đo mức sẵn sàng).</summary>
    public Guid JobTitleId { get; set; }
    /// <summary>Người đang giữ vị trí (null = đang trống).</summary>
    public Guid? IncumbentId { get; set; }
    public SuccessionCriticality Criticality { get; set; } = SuccessionCriticality.Medium;
    public string? Notes { get; set; }
}

public sealed class SuccessionCandidate : TenantEntity
{
    public Guid PlanId { get; set; }
    public Guid UserId { get; set; }
    public SuccessionReadiness Readiness { get; set; } = SuccessionReadiness.OneToTwoYears;
    public string? Note { get; set; }
}
