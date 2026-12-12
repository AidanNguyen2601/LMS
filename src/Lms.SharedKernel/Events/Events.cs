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
public sealed record LessonCompleted(Guid TenantId, Guid UserId, Guid CourseId, Guid LessonId) : IIntegrationEvent;
public sealed record CourseCompleted(Guid TenantId, Guid UserId, Guid CourseId, Guid EnrollmentId, Guid CompletionId, DateTime CompletedAt, decimal? Score) : IIntegrationEvent;
public sealed record LearningPathCompleted(Guid TenantId, Guid UserId, Guid LearningPathId, Guid PathEnrollmentId, DateTime CompletedAt) : IIntegrationEvent;
public sealed record ExamPassed(Guid TenantId, Guid UserId, Guid ExamId, Guid AttemptId, decimal ScorePercent, bool Perfect) : IIntegrationEvent;
public sealed record SessionAttended(Guid TenantId, Guid UserId, Guid SessionId, Guid? LessonId) : IIntegrationEvent;
public sealed record CertificateIssued(Guid TenantId, Guid UserId, Guid CertificateId, string Code, string Title, DateTime IssuedAt, DateTime? ExpiresAt) : IIntegrationEvent;
