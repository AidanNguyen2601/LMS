using Lms.Modules.Assessment.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

public sealed record ExamListItem(Guid Id, string Title, ExamStatus Status, int FixedCount, int RandomCount, int? TimeLimitMinutes,
    decimal PassScorePercent, int AttemptCount, int PassedCount);

public sealed class ExamInput
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public decimal PassScorePercent { get; set; } = 70;
    public int MaxAttempts { get; set; } = 3;
    public bool ShuffleQuestions { get; set; } = true;
    public bool ShuffleOptions { get; set; } = true;
    public bool PartialCredit { get; set; }
    public ResultVisibility ResultVisibility { get; set; } = ResultVisibility.Immediately;
    public bool ShowCorrectAnswers { get; set; } = true;
    public DateTime? AvailableFrom { get; set; }
    public DateTime? AvailableTo { get; set; }
    public bool ProctorEnabled { get; set; }
    public bool RequireFullscreen { get; set; }
    public int MaxViolations { get; set; }
    public bool CameraSnapshots { get; set; }
}

public sealed record AttemptRow(Guid Id, Guid UserId, string FullName, string? Department, int AttemptNo, DateTime StartedAt, DateTime? SubmittedAt,
    AttemptStatus Status, decimal ScorePercent, bool Passed, int ViolationCount = 0);

public sealed class ExamAdminService(DbContext db, UserDirectory directory)
{
    public Task<List<ExamListItem>> ListAsync(CancellationToken ct = default) =>
        db.Set<Exam>().AsNoTracking().Where(e => e.Status != ExamStatus.Archived).OrderByDescending(e => e.CreatedAt)
            .Select(e => new ExamListItem(e.Id, e.Title, e.Status, e.Questions.Count, e.RandomRules.Sum(r => r.Count), e.TimeLimitMinutes, e.PassScorePercent,
                db.Set<ExamAttempt>().Count(a => a.ExamId == e.Id && a.Status != AttemptStatus.InProgress),
                db.Set<ExamAttempt>().Count(a => a.ExamId == e.Id && a.Passed)))
            .ToListAsync(ct);

    public Task<List<LookupItem>> LookupAsync(CancellationToken ct = default) =>
        db.Set<Exam>().Where(e => e.Status != ExamStatus.Archived).OrderBy(e => e.Title).Select(e => new LookupItem(e.Id, e.Title)).ToListAsync(ct);

    public async Task<Exam> GetAsync(Guid id, CancellationToken ct = default)
    {
        var exam = await db.Set<Exam>().Include(e => e.Questions).ThenInclude(q => q.Question).Include(e => e.RandomRules)
            .FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("đề thi");
        exam.Questions = exam.Questions.OrderBy(q => q.SortOrder).ToList();
        return exam;
    }

    public async Task<Exam> SaveAsync(Guid? id, ExamInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, nameof(input.Title), "Tên đề thi")
            .Require(input.PassScorePercent is >= 0 and <= 100, nameof(input.PassScorePercent), "Điểm đạt từ 0 đến 100%.")
            .Require(input.TimeLimitMinutes is null or > 0, nameof(input.TimeLimitMinutes), "Thời gian làm bài phải > 0 phút.")
            .Require(input.MaxAttempts >= 0, nameof(input.MaxAttempts), "Số lượt thi không hợp lệ.")
            .Require(input.MaxViolations is >= 0 and <= 50, nameof(input.MaxViolations), "Số lần vi phạm tối đa từ 0 đến 50.")
            .Require(input.AvailableFrom is null || input.AvailableTo is null || input.AvailableFrom < input.AvailableTo, nameof(input.AvailableTo), "Thời gian đóng phải sau thời gian mở.")
            .ThrowIfInvalid();
        var exam = id is { } e ? await GetAsync(e, ct) : new Exam();
        exam.Title = input.Title.Trim(); exam.Description = input.Description; exam.TimeLimitMinutes = input.TimeLimitMinutes;
        exam.PassScorePercent = input.PassScorePercent; exam.MaxAttempts = input.MaxAttempts; exam.ShuffleQuestions = input.ShuffleQuestions;
        exam.ShuffleOptions = input.ShuffleOptions; exam.PartialCredit = input.PartialCredit; exam.ResultVisibility = input.ResultVisibility;
        exam.ShowCorrectAnswers = input.ShowCorrectAnswers; exam.AvailableFrom = input.AvailableFrom; exam.AvailableTo = input.AvailableTo;
        exam.ProctorEnabled = input.ProctorEnabled; exam.RequireFullscreen = input.ProctorEnabled && input.RequireFullscreen;
        exam.MaxViolations = input.ProctorEnabled ? input.MaxViolations : 0; exam.CameraSnapshots = input.ProctorEnabled && input.CameraSnapshots;
        if (id is null) db.Add(exam);
        await db.SaveChangesAsync(ct);
        return exam;
    }

    public async Task AddQuestionsAsync(Guid examId, IEnumerable<Guid> questionIds, CancellationToken ct = default)
    {
        var exam = await GetAsync(examId, ct);
        var order = exam.Questions.Select(q => q.SortOrder).DefaultIfEmpty(0).Max();
        foreach (var qid in questionIds.Distinct().Where(q => exam.Questions.All(x => x.QuestionId != q)))
            exam.Questions.Add(new ExamQuestion { ExamId = examId, QuestionId = qid, SortOrder = ++order });
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveQuestionAsync(Guid examId, Guid examQuestionId, CancellationToken ct = default)
    {
        var exam = await GetAsync(examId, ct);
        var q = exam.Questions.FirstOrDefault(x => x.Id == examQuestionId) ?? throw new NotFoundException("câu hỏi trong đề");
        db.Remove(q);
        await db.SaveChangesAsync(ct);
    }

    public async Task AddRandomRuleAsync(Guid examId, Guid bankId, Difficulty? difficulty, int count, CancellationToken ct = default)
    {
        if (count <= 0) throw new ValidationException("Số câu phải > 0.");
        var available = await db.Set<Question>().CountAsync(q => q.BankId == bankId && q.IsActive && (difficulty == null || q.Difficulty == difficulty), ct);
        if (available < count) throw new ValidationException($"Ngân hàng chỉ có {available} câu phù hợp.");
        var exam = await GetAsync(examId, ct);
        exam.RandomRules.Add(new ExamRandomRule { ExamId = examId, BankId = bankId, Difficulty = difficulty, Count = count });
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveRandomRuleAsync(Guid examId, Guid ruleId, CancellationToken ct = default)
    {
        var exam = await GetAsync(examId, ct);
        var r = exam.RandomRules.FirstOrDefault(x => x.Id == ruleId) ?? throw new NotFoundException("quy tắc");
        db.Remove(r);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetStatusAsync(Guid examId, ExamStatus status, CancellationToken ct = default)
    {
        var exam = await GetAsync(examId, ct);
        if (status == ExamStatus.Published && exam.Questions.Count + exam.RandomRules.Sum(r => r.Count) == 0)
            throw new ValidationException("Đề thi chưa có câu hỏi.");
        exam.Status = status;
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<AttemptRow>> AttemptsAsync(Guid examId, CancellationToken ct = default)
    {
        var attempts = await db.Set<ExamAttempt>().AsNoTracking().Where(a => a.ExamId == examId).OrderByDescending(a => a.StartedAt).Take(1000).ToListAsync(ct);
        var users = (await directory.GetManyAsync(attempts.Select(a => a.UserId), ct)).ToDictionary(u => u.Id);
        return attempts.Select(a => new AttemptRow(a.Id, a.UserId, users.GetValueOrDefault(a.UserId)?.FullName ?? "?", users.GetValueOrDefault(a.UserId)?.DepartmentName,
            a.AttemptNo, a.StartedAt, a.SubmittedAt, a.Status, a.ScorePercent, a.Passed, a.ViolationCount)).ToList();
    }
}
