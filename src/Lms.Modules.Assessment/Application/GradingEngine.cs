using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Text;

namespace Lms.Modules.Assessment.Application;

public sealed record GradableOption(Guid Id, string Text, bool IsCorrect);
public sealed record GradableQuestion(Guid Id, QuestionType Type, decimal Points, IReadOnlyList<GradableOption> Options);
public sealed record GradableAnswer(IReadOnlyCollection<Guid> SelectedOptionIds, string? Text);
public sealed record GradeResult(bool? IsCorrect, decimal? AwardedPoints, bool NeedsManualReview);
public sealed record AttemptTotals(decimal Score, decimal MaxScore, decimal ScorePercent, bool Passed, bool PendingReview);

/// <summary>Chấm điểm tự động. Thuần C# để kiểm thử dễ (tests/Lms.UnitTests/GradingEngineTests.cs).</summary>
public static class GradingEngine
{
    public static GradeResult Grade(GradableQuestion q, GradableAnswer answer, bool partialCredit)
    {
        var correct = q.Options.Where(o => o.IsCorrect).Select(o => o.Id).ToHashSet();
        var selected = answer.SelectedOptionIds.ToHashSet();
        switch (q.Type)
        {
            case QuestionType.SingleChoice:
            case QuestionType.TrueFalse:
            {
                var ok = selected.Count == 1 && correct.Contains(selected.First());
                return new GradeResult(ok, ok ? q.Points : 0, false);
            }
            case QuestionType.MultipleChoice:
            {
                if (correct.Count == 0) return new GradeResult(false, 0, false);
                var exact = selected.SetEquals(correct);
                if (exact || !partialCredit) return new GradeResult(exact, exact ? q.Points : 0, false);
                // Điểm từng phần: (số đúng đã chọn − số sai đã chọn) / tổng số đúng, không âm
                var right = selected.Count(correct.Contains);
                var wrong = selected.Count - right;
                var ratio = Math.Max(0m, (right - wrong) / (decimal)correct.Count);
                return new GradeResult(false, Math.Round(q.Points * ratio, 2), false);
            }
            case QuestionType.FillBlank:
            {
                var given = TextUtil.NormalizeAnswer(answer.Text);
                var ok = given.Length > 0 && q.Options.Where(o => o.IsCorrect).Any(o => TextUtil.NormalizeAnswer(o.Text) == given);
                return new GradeResult(ok, ok ? q.Points : 0, false);
            }
            case QuestionType.Essay:
                return string.IsNullOrWhiteSpace(answer.Text) ? new GradeResult(false, 0, false) : new GradeResult(null, null, true);
            default:
                return new GradeResult(false, 0, false);
        }
    }

    public static AttemptTotals Summarize(IEnumerable<(decimal Points, decimal? Awarded)> questions, decimal passScorePercent)
    {
        var list = questions.ToList();
        var max = list.Sum(q => q.Points);
        var score = list.Sum(q => q.Awarded ?? 0);
        var pending = list.Any(q => q.Awarded is null);
        var percent = max <= 0 ? 0 : Math.Round(score * 100 / max, 2);
        return new AttemptTotals(score, max, percent, !pending && percent >= passScorePercent, pending);
    }
}

public sealed record PickedQuestion(Guid QuestionId, decimal Points);

/// <summary>Chọn câu hỏi cho một lượt thi: câu cố định + câu ngẫu nhiên theo quy tắc, không trùng.</summary>
public static class QuestionPicker
{
    public static List<PickedQuestion> Pick(IReadOnlyList<PickedQuestion> fixedQuestions,
        IReadOnlyList<(IReadOnlyList<PickedQuestion> Pool, int Count)> randomRules, bool shuffle, Random rng)
    {
        var result = new List<PickedQuestion>(fixedQuestions);
        var used = fixedQuestions.Select(q => q.QuestionId).ToHashSet();
        foreach (var (pool, count) in randomRules)
        {
            var available = pool.Where(q => !used.Contains(q.QuestionId)).ToList();
            if (available.Count < count)
                throw new SharedKernel.Errors.ValidationException($"Ngân hàng không đủ câu hỏi cho quy tắc ngẫu nhiên (cần {count}, còn {available.Count}).");
            foreach (var q in Shuffle(available, rng).Take(count)) { result.Add(q); used.Add(q.QuestionId); }
        }
        return shuffle ? Shuffle(result, rng) : result;
    }

    public static List<T> Shuffle<T>(IEnumerable<T> items, Random rng)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }
}
