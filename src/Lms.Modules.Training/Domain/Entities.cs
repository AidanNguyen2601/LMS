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

public enum AudienceKind { AllUsers = 1, Department = 2, JobTitle = 3, User = 4 }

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
    public int? Capacity { get; set; }
    public SessionStatus Status { get; set; } = SessionStatus.Scheduled;
    public List<SessionAttendee> Attendees { get; set; } = [];
}

public sealed class SessionAttendee : TenantEntity
{
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public DateTime RegisteredAt { get; set; }
    public bool Attended { get; set; }
    public DateTime? CheckedInAt { get; set; }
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
}
