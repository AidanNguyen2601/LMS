using Lms.Modules.Learning.Domain;

namespace Lms.Modules.Learning.Application;

public sealed record CatalogItem(Guid Id, string Code, string Title, string? Summary, string? Category, CourseLevel Level, int EstimatedMinutes,
    int LessonCount, string? ThumbnailKey, EnrollmentStatus? MyStatus, int MyProgress, DateTime? DueAt);

public sealed record OutlineLesson(Guid Id, string Title, LessonType Type, int DurationMinutes, bool IsRequired, bool IsPreview,
    EnrollmentStatus Status, int ProgressPercent, bool Unlocked);

public sealed record OutlineSection(Guid Id, string Title, IReadOnlyList<OutlineLesson> Lessons);

public sealed record CourseDetail(Course Course, string? CategoryName, IReadOnlyList<OutlineSection> Sections, Enrollment? Enrollment,
    bool CanEnroll, bool CanView, int LessonCount, int TotalMinutes, string? PathLock = null);

public sealed record PlayerModel(CourseDetail Detail, Lesson Lesson, LessonProgress? Progress, Guid? PreviousLessonId, Guid? NextLessonId,
    ContentPackage? Package, bool TrackProgress);

public sealed record MyCourseItem(Guid EnrollmentId, Guid CourseId, string Title, string? ThumbnailKey, EnrollmentStatus Status, int ProgressPercent,
    EnrollmentSource Source, DateTime? DueAt, DateTime? CompletedAt, DateTime? LastAccessedAt, Guid? LastLessonId);

public sealed record MyPathItem(Guid PathEnrollmentId, Guid PathId, string Title, EnrollmentStatus Status, int ProgressPercent, DateTime? DueAt, int CourseCount);

public sealed record TranscriptItem(Guid CourseId, string CourseTitle, DateTime CompletedAt, decimal? Score, DateTime? ExpiresAt, Guid? CertificateId, int Cycle);

public sealed record EnrollmentRow(Guid EnrollmentId, Guid UserId, string FullName, string Email, string? Department, EnrollmentSource Source,
    EnrollmentStatus Status, int ProgressPercent, DateTime EnrolledAt, DateTime? DueAt, DateTime? CompletedAt, DateTime? LastAccessedAt);

public sealed class CourseInput
{
    /// <summary>Phiên bản đang sửa (xmin) — form gửi lại để phát hiện người khác đã lưu trước.</summary>
    public uint? Version { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public string? Description { get; set; }
    public Guid? CategoryId { get; set; }
    public CourseLevel Level { get; set; } = CourseLevel.Beginner;
    public int EstimatedMinutes { get; set; }
    public CourseVisibility Visibility { get; set; } = CourseVisibility.Catalog;
    public bool SelfEnrollAllowed { get; set; } = true;
    public bool SequentialLessons { get; set; }
    public bool CertificateEnabled { get; set; } = true;
    public int? CertificateValidityMonths { get; set; }
    public string? Tags { get; set; }
}

public sealed class LessonInput
{
    public Guid SectionId { get; set; }
    public string Title { get; set; } = "";
    public LessonType Type { get; set; } = LessonType.Text;
    public int DurationMinutes { get; set; }
    public bool IsRequired { get; set; } = true;
    public bool IsPreview { get; set; }
    public string? Body { get; set; }
    public string? MediaUrl { get; set; }
    public string? ExternalUrl { get; set; }
    public Guid? PackageId { get; set; }
    public Guid? ExamId { get; set; }
    public Guid? SessionId { get; set; }
    public int MinWatchPercent { get; set; } = 90;
}

public sealed record CourseListItem(Guid Id, string Code, string Title, string? Category, CourseStatus Status, int LessonCount, int EnrollmentCount,
    int CompletedCount, DateTime? UpdatedAt);
public sealed record TemplateItem(Guid Id, string Code, string Title, string? Summary, string? Category, int SectionCount, int LessonCount, int EstimatedMinutes);
