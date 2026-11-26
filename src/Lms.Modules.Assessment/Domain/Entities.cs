using Lms.SharedKernel.Domain;

namespace Lms.Modules.Assessment.Domain;

public sealed class QuestionBank : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
}

public enum QuestionType
{
    SingleChoice = 1,   // một đáp án đúng
    MultipleChoice = 2, // nhiều đáp án đúng
    TrueFalse = 3,      // đúng/sai
    FillBlank = 4,      // điền đáp án (so khớp, không phân biệt hoa thường)
    Essay = 5,          // tự luận, chấm tay
}

public enum Difficulty { Easy = 1, Medium = 2, Hard = 3 }

public sealed class Question : TenantEntity
{
    public Guid BankId { get; set; }
    public QuestionType Type { get; set; }
    public string Text { get; set; } = "";
    public string? Explanation { get; set; }
    public Difficulty Difficulty { get; set; } = Difficulty.Medium;
    public decimal Points { get; set; } = 1;
    public string? Tags { get; set; }
    public bool IsActive { get; set; } = true;
    public List<QuestionOption> Options { get; set; } = [];
}

/// <summary>Phương án trả lời. Với câu điền khuyết: mỗi option IsCorrect là một đáp án được chấp nhận.</summary>
public sealed class QuestionOption : TenantEntity
{
    public Guid QuestionId { get; set; }
    public string Text { get; set; } = "";
    public bool IsCorrect { get; set; }
    public int SortOrder { get; set; }
}

public enum ExamStatus { Draft = 0, Published = 1, Archived = 2 }
public enum ResultVisibility { Immediately = 1, AfterClose = 2, Never = 3 }

public sealed class Exam : TenantEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public decimal PassScorePercent { get; set; } = 70;
    /// <summary>0 = không giới hạn.</summary>
    public int MaxAttempts { get; set; } = 3;
    public bool ShuffleQuestions { get; set; } = true;
    public bool ShuffleOptions { get; set; } = true;
    /// <summary>Câu nhiều đáp án: cho điểm từng phần thay vì đúng hết mới có điểm.</summary>
    public bool PartialCredit { get; set; }
    public ResultVisibility ResultVisibility { get; set; } = ResultVisibility.Immediately;
    public bool ShowCorrectAnswers { get; set; } = true;
    public DateTime? AvailableFrom { get; set; }
    public DateTime? AvailableTo { get; set; }
    public ExamStatus Status { get; set; } = ExamStatus.Draft;
    public List<ExamQuestion> Questions { get; set; } = [];
    public List<ExamRandomRule> RandomRules { get; set; } = [];
}

public sealed class ExamQuestion : TenantEntity
{
    public Guid ExamId { get; set; }
    public Guid QuestionId { get; set; }
    public Question? Question { get; set; }
    public int SortOrder { get; set; }
    public decimal? PointsOverride { get; set; }
}

/// <summary>Lấy ngẫu nhiên N câu từ ngân hàng (lọc theo độ khó) cho mỗi lượt thi.</summary>
public sealed class ExamRandomRule : TenantEntity
{
    public Guid ExamId { get; set; }
    public Guid BankId { get; set; }
    public Difficulty? Difficulty { get; set; }
    public int Count { get; set; }
}

public enum AttemptStatus { InProgress = 0, Submitted = 1, PendingReview = 2, Graded = 3 }

public sealed class ExamAttempt : TenantEntity
{
    public Guid ExamId { get; set; }
    public Guid UserId { get; set; }
    public int AttemptNo { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public AttemptStatus Status { get; set; }
    public decimal Score { get; set; }
    public decimal MaxScore { get; set; }
    public decimal ScorePercent { get; set; }
    public bool Passed { get; set; }
    public List<AttemptQuestion> Questions { get; set; } = [];
}

/// <summary>Câu hỏi trong một lượt thi (chụp lại thứ tự câu, thứ tự đáp án, điểm) và câu trả lời của thí sinh.</summary>
public sealed class AttemptQuestion : TenantEntity
{
    public Guid AttemptId { get; set; }
    public Guid QuestionId { get; set; }
    public int SortOrder { get; set; }
    public decimal Points { get; set; }
    /// <summary>Thứ tự hiển thị đáp án (Guid cách nhau dấu phẩy).</summary>
    public string OptionOrder { get; set; } = "";
    public string? SelectedOptionIds { get; set; }
    public string? TextAnswer { get; set; }
    public bool? IsCorrect { get; set; }
    public decimal? AwardedPoints { get; set; }
    public string? GraderComment { get; set; }
    public Guid? GradedBy { get; set; }
}

public enum CertificateSource { Course = 1, LearningPath = 2 }

public sealed class Certificate : TenantEntity
{
    public Guid UserId { get; set; }
    public CertificateSource SourceType { get; set; }
    public Guid SourceId { get; set; }
    /// <summary>Mã tra cứu công khai, VD: CERT-2026-7KQ2M9XA.</summary>
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string RecipientName { get; set; } = "";
    public DateTime IssuedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public decimal? Score { get; set; }
    public bool Revoked { get; set; }
    public string? RevokedReason { get; set; }
    /// <summary>Phân biệt chứng chỉ của các lần đào tạo lại (Completion/PathEnrollment).</summary>
    public Guid ReferenceId { get; set; }
}
