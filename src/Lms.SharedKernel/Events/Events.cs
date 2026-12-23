namespace Lms.SharedKernel.Events;

/// <summary>
/// Sự kiện tích hợp giữa các module. Module phát không cần biết module nào nghe,
/// nhờ vậy các module ít phụ thuộc nhau (VD: Học tập phát CourseCompleted, Đào tạo và Tương tác tự xử lý).
/// </summary>
public interface IIntegrationEvent
{
    Guid TenantId { get; }
}

public interface IEventHandler<in TEvent> where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent e, CancellationToken ct);
}

public interface IEventBus
{
    /// <summary>
    /// Ghi sự kiện vào outbox: gọi TRƯỚC SaveChanges của thay đổi nghiệp vụ để hai thứ được lưu cùng một giao dịch,
    /// rồi gọi PublishAsync với đúng đối tượng đó sau khi lưu.
    /// </summary>
    void Stage<TEvent>(TEvent e) where TEvent : IIntegrationEvent;

    Task PublishAsync<TEvent>(TEvent e, CancellationToken ct = default) where TEvent : IIntegrationEvent;
}

public sealed record UserCreated(Guid TenantId, Guid UserId) : IIntegrationEvent;
/// <summary>
/// Người dùng đã được ẩn danh hoá (nghỉ việc, Nghị định 13/2023): mỗi module xoá hoặc thay dữ liệu cá nhân của người này, giữ kết quả học.
/// FormerName/FormerEmail: để tìm tên/email cũ nằm trong dữ liệu của người khác (thông báo gửi quản lý, nhật ký kiểm toán); chỉ tồn tại tạm trong outbox.
/// </summary>
public sealed record UserAnonymized(Guid TenantId, Guid UserId, string? FormerName = null, string? FormerEmail = null) : IIntegrationEvent;
public sealed record LessonCompleted(Guid TenantId, Guid UserId, Guid CourseId, Guid LessonId) : IIntegrationEvent;
public sealed record CourseCompleted(Guid TenantId, Guid UserId, Guid CourseId, Guid EnrollmentId, Guid CompletionId, DateTime CompletedAt, decimal? Score) : IIntegrationEvent;
public sealed record LearningPathCompleted(Guid TenantId, Guid UserId, Guid LearningPathId, Guid PathEnrollmentId, DateTime CompletedAt) : IIntegrationEvent;
public sealed record ExamPassed(Guid TenantId, Guid UserId, Guid ExamId, Guid AttemptId, decimal ScorePercent, bool Perfect) : IIntegrationEvent;
public sealed record SessionAttended(Guid TenantId, Guid UserId, Guid SessionId, Guid? LessonId) : IIntegrationEvent;
public sealed record CertificateIssued(Guid TenantId, Guid UserId, Guid CertificateId, string Code, string Title, DateTime IssuedAt, DateTime? ExpiresAt) : IIntegrationEvent;

/// <summary>Một bài thi trong khoá vừa sao chép từ khoá mẫu dùng chung: bài mới (doanh nghiệp đích) và đề thi gốc (doanh nghiệp nền tảng).</summary>
public sealed record CopiedExamLesson(Guid NewLessonId, Guid SourceExamId);

/// <summary>Học tập phát khi tạo khoá từ khoá mẫu dùng chung; Đánh giá sao chép ngân hàng câu hỏi + đề thi rồi gắn vào bài thi.</summary>
public sealed record SharedCourseCopied(Guid TenantId, Guid SourceTenantId, Guid CourseId, IReadOnlyList<CopiedExamLesson> ExamLessons) : IIntegrationEvent;
