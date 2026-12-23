using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

public sealed record ExamInfo(Exam Exam, int QuestionCount, int AttemptsUsed, decimal? BestPercent, bool Passed, bool CanStart, string? Reason, Guid? InProgressAttemptId,
    IReadOnlyList<ExamAttempt> MyAttempts);
public sealed record TakeOption(Guid Id, string Text);
public sealed record TakeQuestion(Guid AttemptQuestionId, int Number, QuestionType Type, string Text, decimal Points, IReadOnlyList<TakeOption> Options,
    IReadOnlySet<Guid> Selected, string? TextAnswer);
/// <summary>Cấu hình giám sát gửi cho trình làm bài (JS đọc từ data-attribute).</summary>
public sealed record TakeProctor(bool Enabled, bool RequireFullscreen, bool Camera, int MaxViolations, int Violations);
public sealed record TakeView(ExamAttempt Attempt, string ExamTitle, int? RemainingSeconds, IReadOnlyList<TakeQuestion> Questions, TakeProctor Proctor);
public sealed record ResultQuestion(int Number, string Text, QuestionType Type, decimal Points, decimal? Awarded, bool? IsCorrect,
    IReadOnlyList<(string Text, bool Selected, bool Correct)> Options, string? TextAnswer, string? Explanation, string? GraderComment);
public sealed record ResultView(ExamAttempt Attempt, Exam Exam, bool ShowScore, bool ShowDetails, IReadOnlyList<ResultQuestion> Questions);
public sealed record PendingReviewItem(Guid AttemptQuestionId, Guid AttemptId, string ExamTitle, Guid UserId, string QuestionText, string? Answer, decimal Points, DateTime SubmittedAt);

/// <summary>Làm bài thi: bắt đầu lượt, lưu đáp án (tự lưu), nộp bài, chấm tự động/chấm tay, xem kết quả.</summary>
public sealed class AttemptService(DbContext db, IClock clock, IEventBus events, INotificationService notifications, Lms.Modules.Learning.Application.ProgressService progress)
{
    /// <summary>Thời gian ân hạn khi nộp bài trễ do mạng chậm.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    public async Task<ExamInfo> GetInfoAsync(Guid userId, Guid examId, CancellationToken ct = default)
    {
        var exam = await db.Set<Exam>().AsNoTracking().Include(e => e.Questions).Include(e => e.RandomRules).FirstOrDefaultAsync(e => e.Id == examId, ct)
                   ?? throw new NotFoundException("đề thi");
        var attempts = await db.Set<ExamAttempt>().AsNoTracking().Where(a => a.ExamId == examId && a.UserId == userId).OrderBy(a => a.AttemptNo).ToListAsync(ct);
        var now = clock.UtcNow;
        var inProgress = attempts.FirstOrDefault(a => a.Status == AttemptStatus.InProgress);
        var done = attempts.Where(a => a.Status != AttemptStatus.InProgress).ToList();
        var passed = done.Any(a => a.Passed);
        string? reason = null;
        if (exam.Status != ExamStatus.Published) reason = "Đề thi chưa mở.";
        else if (exam.AvailableFrom > now) reason = "Chưa đến thời gian mở đề.";
        else if (exam.AvailableTo < now) reason = "Đề thi đã đóng.";
        else if (passed) reason = "Bạn đã đạt bài thi này.";
        else if (inProgress is null && exam.MaxAttempts > 0 && done.Count >= exam.MaxAttempts) reason = $"Bạn đã dùng hết {exam.MaxAttempts} lượt thi.";
        // Chỉ thi qua bài thi của khoá đã ghi danh và đã mở (thứ tự bài, lộ trình) — chặn gọi thẳng API bằng id đề
        if (reason is null && inProgress is null) reason = await AccessReasonAsync(userId, examId, ct);
        return new ExamInfo(exam, exam.Questions.Count + exam.RandomRules.Sum(r => r.Count), done.Count,
            done.Count > 0 ? done.Max(a => a.ScorePercent) : null, passed, reason is null || inProgress is not null && !passed && exam.Status == ExamStatus.Published,
            reason, inProgress?.Id, attempts);
    }

    /// <summary>Null nếu có ít nhất một bài thi dùng đề này đang mở với người học; ngược lại lý do (lấy của bài đầu tiên).</summary>
    private async Task<string?> AccessReasonAsync(Guid userId, Guid examId, CancellationToken ct)
    {
        var lessonIds = await db.Set<Lms.Modules.Learning.Domain.Lesson>().AsNoTracking().Where(l => l.ExamId == examId).Select(l => l.Id).ToListAsync(ct);
        if (lessonIds.Count == 0) return "Đề thi chưa gắn vào bài học nào.";
        string? first = null;
        foreach (var id in lessonIds)
        {
            var r = await progress.LessonBlockReasonAsync(userId, id, ct);
            if (r is null) return null;
            first ??= r;
        }
        return first;
    }

    /// <summary>proctorConsent: học viên đã đồng ý điều khoản giám sát — bắt buộc khi đề thi bật giám sát (làm bài qua trình duyệt web).</summary>
    public async Task<ExamAttempt> StartAsync(Guid userId, Guid examId, bool proctorConsent = false, CancellationToken ct = default)
    {
        var info = await GetInfoAsync(userId, examId, ct);
        if (info.InProgressAttemptId is { } existing)
        {
            var a = await db.Set<ExamAttempt>().FirstAsync(x => x.Id == existing, ct);
            if (a.DeadlineAt is null || a.DeadlineAt + Grace > clock.UtcNow) return a;
            await FinishAsync(a, ct); // lượt cũ đã hết giờ → nộp tự động
            info = await GetInfoAsync(userId, examId, ct);
        }
        if (!info.CanStart || info.Reason is not null) throw new ValidationException(info.Reason ?? "Không thể bắt đầu bài thi.");

        var exam = await db.Set<Exam>().Include(e => e.Questions).ThenInclude(q => q.Question).ThenInclude(q => q!.Options).Include(e => e.RandomRules)
            .FirstAsync(e => e.Id == examId, ct);
        if (exam.ProctorEnabled && !proctorConsent)
            throw new ValidationException("Bài thi có giám sát: bạn cần đồng ý điều khoản giám sát và làm bài trên trình duyệt web.");
        var rng = new Random();
        var fixedQ = exam.Questions.Where(q => q.Question is { IsActive: true }).OrderBy(q => q.SortOrder)
            .Select(q => new PickedQuestion(q.QuestionId, q.PointsOverride ?? q.Question!.Points)).ToList();
        var rules = new List<(IReadOnlyList<PickedQuestion>, int)>();
        foreach (var r in exam.RandomRules)
        {
            var pool = await db.Set<Question>().Where(q => q.BankId == r.BankId && q.IsActive && (r.Difficulty == null || q.Difficulty == r.Difficulty))
                .Select(q => new PickedQuestion(q.Id, q.Points)).ToListAsync(ct);
            rules.Add((pool, r.Count));
        }
        var picked = QuestionPicker.Pick(fixedQ, rules, exam.ShuffleQuestions, rng);
        if (picked.Count == 0) throw new ValidationException("Đề thi chưa có câu hỏi.");
        var ids = picked.Select(p => p.QuestionId).ToList();
        var questions = await db.Set<Question>().Include(q => q.Options).Where(q => ids.Contains(q.Id)).ToDictionaryAsync(q => q.Id, ct);

        var now = clock.UtcNow;
        var attempt = new ExamAttempt
        {
            ExamId = examId, UserId = userId, AttemptNo = info.MyAttempts.Count + 1, StartedAt = now, Status = AttemptStatus.InProgress,
            ProctorConsentAt = exam.ProctorEnabled ? now : null,
            DeadlineAt = exam.TimeLimitMinutes is { } m ? now.AddMinutes(m) : null,
        };
        if (exam.AvailableTo is { } close && (attempt.DeadlineAt is null || attempt.DeadlineAt > close)) attempt.DeadlineAt = close;
        var n = 0;
        foreach (var p in picked)
        {
            var q = questions[p.QuestionId];
            var options = q.Options.OrderBy(o => o.SortOrder).ToList();
            if (exam.ShuffleOptions && q.Type is QuestionType.SingleChoice or QuestionType.MultipleChoice) options = QuestionPicker.Shuffle(options, rng);
            attempt.Questions.Add(new AttemptQuestion
            {
                AttemptId = attempt.Id, QuestionId = q.Id, SortOrder = ++n, Points = p.Points,
                OptionOrder = string.Join(",", options.Select(o => o.Id)),
            });
        }
        db.Add(attempt);
        await db.SaveChangesAsync(ct);
        return attempt;
    }

    public async Task<TakeView> GetTakeViewAsync(Guid userId, Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await LoadOwnAsync(userId, attemptId, ct);
        if (attempt.Status != AttemptStatus.InProgress) throw new ValidationException("Bài thi đã nộp.");
        if (IsExpired(attempt)) { await FinishAsync(attempt, ct); throw new ValidationException("Đã hết giờ làm bài, hệ thống đã tự nộp bài."); }
        var exam = await db.Set<Exam>().AsNoTracking().FirstAsync(e => e.Id == attempt.ExamId, ct);
        var questions = await LoadQuestionsAsync(attempt, ct);
        var view = attempt.Questions.OrderBy(q => q.SortOrder).Select(aq =>
        {
            var q = questions[aq.QuestionId];
            var byId = q.Options.ToDictionary(o => o.Id);
            var opts = ParseIds(aq.OptionOrder).Where(byId.ContainsKey).Select(id => new TakeOption(id, byId[id].Text)).ToList();
            if (q.Type == QuestionType.FillBlank) opts = []; // không lộ đáp án điền khuyết
            return new TakeQuestion(aq.Id, aq.SortOrder, q.Type, q.Text, aq.Points, opts, ParseIds(aq.SelectedOptionIds).ToHashSet(), aq.TextAnswer);
        }).ToList();
        var remaining = attempt.DeadlineAt is { } d ? (int?)Math.Max(0, (int)(d - clock.UtcNow).TotalSeconds) : null;
        return new TakeView(attempt, exam.Title, remaining, view,
            new TakeProctor(exam.ProctorEnabled, exam.ProctorEnabled && exam.RequireFullscreen, exam.ProctorEnabled && exam.CameraSnapshots, exam.MaxViolations, attempt.ViolationCount));
    }

    public async Task SaveAnswerAsync(Guid userId, Guid attemptId, Guid attemptQuestionId, IReadOnlyCollection<Guid> selected, string? text, CancellationToken ct = default)
    {
        var attempt = await LoadOwnAsync(userId, attemptId, ct);
        if (attempt.Status != AttemptStatus.InProgress) throw new ValidationException("Bài thi đã nộp.");
        if (attempt.DeadlineAt is { } d && d + Grace < clock.UtcNow) throw new ValidationException("Đã hết giờ làm bài.");
        var aq = attempt.Questions.FirstOrDefault(q => q.Id == attemptQuestionId) ?? throw new NotFoundException("câu hỏi");
        var allowed = ParseIds(aq.OptionOrder).ToHashSet();
        aq.SelectedOptionIds = string.Join(",", selected.Where(allowed.Contains).Distinct());
        aq.TextAnswer = text is { Length: > 20000 } ? text[..20000] : text;
        await db.SaveChangesAsync(ct);
    }

    public async Task<ExamAttempt> SubmitAsync(Guid userId, Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await LoadOwnAsync(userId, attemptId, ct);
        if (attempt.Status != AttemptStatus.InProgress) return attempt;
        await FinishAsync(attempt, ct);
        return attempt;
    }

    /// <summary>Job nền: nộp tự động các lượt quá giờ.</summary>
    public async Task<int> AutoSubmitExpiredAsync(CancellationToken ct = default)
    {
        var limit = clock.UtcNow - Grace;
        var expired = await db.Set<ExamAttempt>().Include(a => a.Questions)
            .Where(a => a.Status == AttemptStatus.InProgress && a.DeadlineAt != null && a.DeadlineAt < limit).OrderBy(a => a.DeadlineAt).Take(200).ToListAsync(ct);
        foreach (var a in expired) await FinishAsync(a, ct);
        return expired.Count;
    }

    private async Task FinishAsync(ExamAttempt attempt, CancellationToken ct)
    {
        var exam = await db.Set<Exam>().FirstAsync(e => e.Id == attempt.ExamId, ct);
        var questions = await LoadQuestionsAsync(attempt, ct);
        foreach (var aq in attempt.Questions)
        {
            var q = questions[aq.QuestionId];
            var result = GradingEngine.Grade(ToGradable(q, aq.Points), new GradableAnswer(ParseIds(aq.SelectedOptionIds).ToList(), aq.TextAnswer), exam.PartialCredit);
            aq.IsCorrect = result.IsCorrect;
            aq.AwardedPoints = result.AwardedPoints;
        }
        attempt.SubmittedAt = clock.UtcNow;
        await ApplyTotalsAsync(attempt, exam, ct);
    }

    private async Task ApplyTotalsAsync(ExamAttempt attempt, Exam exam, CancellationToken ct)
    {
        var totals = GradingEngine.Summarize(attempt.Questions.Select(q => (q.Points, q.AwardedPoints)), exam.PassScorePercent);
        attempt.Score = totals.Score;
        attempt.MaxScore = totals.MaxScore;
        attempt.ScorePercent = totals.ScorePercent;
        attempt.Passed = totals.Passed;
        attempt.Status = totals.PendingReview ? AttemptStatus.PendingReview : AttemptStatus.Graded;
        var passed = attempt.Passed ? new ExamPassed(attempt.TenantId, attempt.UserId, attempt.ExamId, attempt.Id, attempt.ScorePercent, attempt.ScorePercent >= 100) : null;
        if (passed is not null) events.Stage(passed);
        await db.SaveChangesAsync(ct);
        if (passed is not null) await events.PublishAsync(passed, ct);
    }

    public async Task<ResultView> GetResultAsync(Guid userId, Guid attemptId, bool isGrader, CancellationToken ct = default)
    {
        var attempt = await db.Set<ExamAttempt>().AsNoTracking().Include(a => a.Questions).FirstOrDefaultAsync(a => a.Id == attemptId, ct) ?? throw new NotFoundException("bài thi");
        if (attempt.UserId != userId && !isGrader) throw new ForbiddenException();
        var exam = await db.Set<Exam>().AsNoTracking().FirstAsync(e => e.Id == attempt.ExamId, ct);
        var showScore = isGrader || exam.ResultVisibility == ResultVisibility.Immediately
                        || (exam.ResultVisibility == ResultVisibility.AfterClose && exam.AvailableTo < clock.UtcNow);
        var showDetails = isGrader || (showScore && exam.ShowCorrectAnswers);
        var questions = await LoadQuestionsAsync(attempt, ct);
        var list = attempt.Questions.OrderBy(q => q.SortOrder).Select(aq =>
        {
            var q = questions[aq.QuestionId];
            var selected = ParseIds(aq.SelectedOptionIds).ToHashSet();
            var byId = q.Options.ToDictionary(o => o.Id);
            var opts = (q.Type == QuestionType.FillBlank ? q.Options.Select(o => o.Id) : ParseIds(aq.OptionOrder)).Where(byId.ContainsKey)
                .Select(id => (byId[id].Text, selected.Contains(id), byId[id].IsCorrect)).ToList();
            return new ResultQuestion(aq.SortOrder, q.Text, q.Type, aq.Points, aq.AwardedPoints, aq.IsCorrect, opts, aq.TextAnswer, q.Explanation, aq.GraderComment);
        }).ToList();
        return new ResultView(attempt, exam, showScore, showDetails, list);
    }

    public async Task<List<PendingReviewItem>> PendingReviewAsync(CancellationToken ct = default)
    {
        var rows = await (from aq in db.Set<AttemptQuestion>()
                          join a in db.Set<ExamAttempt>() on aq.AttemptId equals a.Id
                          join e in db.Set<Exam>() on a.ExamId equals e.Id
                          join q in db.Set<Question>() on aq.QuestionId equals q.Id
                          where a.Status == AttemptStatus.PendingReview && aq.AwardedPoints == null
                          orderby a.SubmittedAt
                          select new PendingReviewItem(aq.Id, a.Id, e.Title, a.UserId, q.Text, aq.TextAnswer, aq.Points, a.SubmittedAt ?? a.StartedAt))
            .Take(500).ToListAsync(ct);
        return rows;
    }

    public async Task GradeManualAsync(Guid attemptQuestionId, decimal points, string? comment, Guid graderId, CancellationToken ct = default)
    {
        var aq = await db.Set<AttemptQuestion>().FirstOrDefaultAsync(q => q.Id == attemptQuestionId, ct) ?? throw new NotFoundException("câu trả lời");
        if (points < 0 || points > aq.Points) throw new ValidationException($"Điểm phải từ 0 đến {aq.Points:0.##}.");
        var attempt = await db.Set<ExamAttempt>().Include(a => a.Questions).FirstAsync(a => a.Id == aq.AttemptId, ct);
        if (attempt.UserId == graderId) throw new ForbiddenException("Không được tự chấm bài của mình.");
        var target = attempt.Questions.First(q => q.Id == attemptQuestionId);
        target.AwardedPoints = points;
        target.IsCorrect = points >= target.Points;
        target.GraderComment = comment;
        target.GradedBy = graderId;
        var exam = await db.Set<Exam>().FirstAsync(e => e.Id == attempt.ExamId, ct);
        var wasPending = attempt.Status == AttemptStatus.PendingReview;
        await ApplyTotalsAsync(attempt, exam, ct);
        if (wasPending && attempt.Status == AttemptStatus.Graded)
        {
            var (title, message, result) = GradedMessage(exam, attempt, clock.UtcNow);
            await notifications.NotifyAsync(attempt.UserId, title, message, $"/Learn/ExamResult?id={attempt.Id}", true,
                new EmailTemplateData(EmailKinds.ExamGraded, new Dictionary<string, string?> { ["BaiThi"] = exam.Title, ["KetQua"] = result }), ct);
        }
    }

    /// <summary>Nội dung thông báo khi chấm xong tự luận — chỉ ghi điểm nếu đề thi cho xem kết quả lúc này (Result = null khi ẩn).</summary>
    public static (string Title, string Message, string? Result) GradedMessage(Exam exam, ExamAttempt attempt, DateTime now)
    {
        var showScore = exam.ResultVisibility == ResultVisibility.Immediately
                        || (exam.ResultVisibility == ResultVisibility.AfterClose && exam.AvailableTo < now);
        var result = showScore ? $"{attempt.ScorePercent:0.#}% — {(attempt.Passed ? "Đạt" : "Chưa đạt")}" : null;
        var message = result is not null
            ? $"Bài thi \"{exam.Title}\" (lượt {attempt.AttemptNo}) đã được chấm: {result}."
            : $"Bài thi \"{exam.Title}\" (lượt {attempt.AttemptNo}) đã được chấm xong.";
        return ("Bài thi đã được chấm", message, result);
    }

    private async Task<ExamAttempt> LoadOwnAsync(Guid userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await db.Set<ExamAttempt>().Include(a => a.Questions).FirstOrDefaultAsync(a => a.Id == attemptId, ct) ?? throw new NotFoundException("bài thi");
        if (attempt.UserId != userId) throw new ForbiddenException();
        return attempt;
    }

    private bool IsExpired(ExamAttempt a) => a.DeadlineAt is { } d && d + Grace < clock.UtcNow;

    private async Task<Dictionary<Guid, Question>> LoadQuestionsAsync(ExamAttempt attempt, CancellationToken ct)
    {
        var ids = attempt.Questions.Select(q => q.QuestionId).Distinct().ToList();
        return await db.Set<Question>().AsNoTracking().Include(q => q.Options).Where(q => ids.Contains(q.Id)).ToDictionaryAsync(q => q.Id, ct);
    }

    private static GradableQuestion ToGradable(Question q, decimal points) =>
        new(q.Id, q.Type, points, q.Options.Select(o => new GradableOption(o.Id, o.Text, o.IsCorrect)).ToList());

    internal static IEnumerable<Guid> ParseIds(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty);
}
