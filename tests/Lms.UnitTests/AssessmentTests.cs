using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;

namespace Lms.UnitTests;

public class GradingEngineTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid();

    private static GradableQuestion Q(QuestionType type, decimal points, params (Guid Id, string Text, bool Correct)[] opts) =>
        new(Guid.NewGuid(), type, points, opts.Select(o => new GradableOption(o.Id, o.Text, o.Correct)).ToList());

    [Fact]
    public void SingleChoice_Correct_GetsFullPoints()
    {
        var q = Q(QuestionType.SingleChoice, 2, (A, "a", true), (B, "b", false));
        var r = GradingEngine.Grade(q, new GradableAnswer([A], null), false);
        Assert.Equal(true, r.IsCorrect);
        Assert.Equal(2m, r.AwardedPoints);
    }

    [Fact]
    public void SingleChoice_MultipleSelected_IsWrong()
    {
        var q = Q(QuestionType.SingleChoice, 1, (A, "a", true), (B, "b", false));
        Assert.Equal(0m, GradingEngine.Grade(q, new GradableAnswer([A, B], null), false).AwardedPoints);
    }

    [Fact]
    public void MultipleChoice_AllOrNothing()
    {
        var q = Q(QuestionType.MultipleChoice, 3, (A, "a", true), (B, "b", true), (C, "c", false));
        Assert.Equal(3m, GradingEngine.Grade(q, new GradableAnswer([A, B], null), false).AwardedPoints);
        Assert.Equal(0m, GradingEngine.Grade(q, new GradableAnswer([A], null), false).AwardedPoints);
    }

    [Fact]
    public void MultipleChoice_PartialCredit_SubtractsWrongChoices()
    {
        var q = Q(QuestionType.MultipleChoice, 4, (A, "a", true), (B, "b", true), (C, "c", false), (D, "d", false));
        Assert.Equal(2m, GradingEngine.Grade(q, new GradableAnswer([A], null), true).AwardedPoints);      // 1/2
        Assert.Equal(0m, GradingEngine.Grade(q, new GradableAnswer([A, C], null), true).AwardedPoints);   // (1-1)/2
        Assert.Equal(0m, GradingEngine.Grade(q, new GradableAnswer([C, D], null), true).AwardedPoints);   // không âm
    }

    [Theory]
    [InlineData("2FA", true)]
    [InlineData("  2fa ", true)]
    [InlineData("mfa", true)]
    [InlineData("otp", false)]
    [InlineData("", false)]
    public void FillBlank_NormalizesCaseAndSpaces(string answer, bool expected)
    {
        var q = Q(QuestionType.FillBlank, 1, (A, "2FA", true), (B, "MFA", true));
        Assert.Equal(expected, GradingEngine.Grade(q, new GradableAnswer([], answer), false).IsCorrect);
    }

    [Fact]
    public void Essay_NeedsManualReview_UnlessBlank()
    {
        var q = Q(QuestionType.Essay, 5);
        Assert.True(GradingEngine.Grade(q, new GradableAnswer([], "Bài làm"), false).NeedsManualReview);
        Assert.Equal(0m, GradingEngine.Grade(q, new GradableAnswer([], "  "), false).AwardedPoints);
    }

    [Fact]
    public void Summarize_PendingReviewIsNotPassed()
    {
        var t = GradingEngine.Summarize([(1m, 1m), (1m, null)], 50);
        Assert.True(t.PendingReview);
        Assert.False(t.Passed);
    }

    [Fact]
    public void Summarize_ComputesPercentAndPass()
    {
        var t = GradingEngine.Summarize([(2m, 2m), (2m, 1m), (1m, 0m)], 60);
        Assert.Equal(3m, t.Score);
        Assert.Equal(5m, t.MaxScore);
        Assert.Equal(60m, t.ScorePercent);
        Assert.True(t.Passed);
    }
}

public class QuestionPickerTests
{
    private static List<PickedQuestion> Pool(int n) => Enumerable.Range(0, n).Select(_ => new PickedQuestion(Guid.NewGuid(), 1)).ToList();

    [Fact]
    public void Pick_FixedPlusRandom_NoDuplicates()
    {
        var pool = Pool(10);
        var fixedQ = pool.Take(3).ToList();
        var picked = QuestionPicker.Pick(fixedQ, [(pool, 5)], shuffle: true, new Random(42));
        Assert.Equal(8, picked.Count);
        Assert.Equal(8, picked.Select(p => p.QuestionId).Distinct().Count());
    }

    [Fact]
    public void Pick_NotEnoughQuestions_Throws()
    {
        Assert.Throws<Lms.SharedKernel.Errors.ValidationException>(() => QuestionPicker.Pick([], [(Pool(2), 3)], false, new Random(1)));
    }

    [Fact]
    public void Pick_WithoutShuffle_KeepsFixedOrderFirst()
    {
        var fixedQ = Pool(3);
        var picked = QuestionPicker.Pick(fixedQ, [], false, new Random(1));
        Assert.Equal(fixedQ[0].QuestionId, picked[0].QuestionId);
        Assert.Equal(fixedQ[2].QuestionId, picked[2].QuestionId);
    }
}

public class QuestionCsvParserTests
{
    [Fact]
    public void Parse_AllTypes()
    {
        const string csv = "Loai,CauHoi,DapAn,Diem,DoKho,GiaiThich\n" +
                           "mot,Thủ đô?,*Hà Nội|Huế,1,de,\n" +
                           "nhieu,Số chẵn?,*2|3|*4,2,tb,\n" +
                           "dungsai,Trời xanh,Sai,1,kho,\n" +
                           "dien,2+2?,4|bốn,1,,\n" +
                           "tuluan,Trình bày...,,5,kho,\n" +
                           "mot,Lỗi: 2 đáp án đúng,*a|*b,1,,\n";
        var (questions, errors) = QuestionCsvParser.Parse(csv);
        Assert.Equal(5, questions.Count);
        Assert.Single(errors);
        Assert.Equal(QuestionType.TrueFalse, questions[2].Type);
        Assert.False(questions[2].Options.First(o => o.Text == "Đúng").IsCorrect);
        Assert.Equal(Difficulty.Hard, questions[2].Difficulty);
        Assert.True(questions[3].Options.All(o => o.IsCorrect));
        Assert.Equal(2m, questions[1].Points);
    }
}

public class GradedNotificationTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ShowsScore_WhenResultVisibleImmediately()
    {
        var exam = new Exam { Title = "Tự luận", ResultVisibility = ResultVisibility.Immediately };
        var (_, msg, _) = AttemptService.GradedMessage(exam, new ExamAttempt { AttemptNo = 1, ScorePercent = 85, Passed = true }, Now);
        Assert.Contains("85%", msg);
        Assert.Contains("Đạt", msg);
    }

    [Fact]
    public void HidesScore_WhenResultNeverShown()
    {
        var exam = new Exam { Title = "Tự luận", ResultVisibility = ResultVisibility.Never };
        var (_, msg, _) = AttemptService.GradedMessage(exam, new ExamAttempt { AttemptNo = 2, ScorePercent = 40 }, Now);
        Assert.DoesNotContain("40", msg);
    }

    [Fact]
    public void HidesScore_AfterClose_WhileExamStillOpen()
    {
        var exam = new Exam { Title = "Tự luận", ResultVisibility = ResultVisibility.AfterClose, AvailableTo = Now.AddDays(1) };
        var (_, msg, _) = AttemptService.GradedMessage(exam, new ExamAttempt { AttemptNo = 1, ScorePercent = 90 }, Now);
        Assert.DoesNotContain("90", msg);
    }
}

public class PathCertificateReferenceTests
{
    [Fact]
    public void SameCompletion_SameReference_DifferentCycle_NewReference()
    {
        var pe = Guid.NewGuid();
        var t1 = new DateTime(2026, 1, 10, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(PathCertificateHandler.CompletionReference(pe, t1), PathCertificateHandler.CompletionReference(pe, t1));
        Assert.NotEqual(PathCertificateHandler.CompletionReference(pe, t1), PathCertificateHandler.CompletionReference(pe, t1.AddYears(1)));
        Assert.NotEqual(PathCertificateHandler.CompletionReference(pe, t1), PathCertificateHandler.CompletionReference(Guid.NewGuid(), t1));
    }
}

public class ProctorRulesTests
{
    private static readonly DateTime T = new(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ProctorEventType.TabHidden, false, true)]
    [InlineData(ProctorEventType.WindowBlur, false, true)]
    [InlineData(ProctorEventType.FullscreenExit, false, false)]  // không yêu cầu toàn màn hình → chỉ ghi nhận
    [InlineData(ProctorEventType.FullscreenExit, true, true)]
    [InlineData(ProctorEventType.CopyPaste, true, false)]
    [InlineData(ProctorEventType.ContextMenu, true, false)]
    [InlineData(ProctorEventType.CameraDenied, true, false)]
    public void IsViolationType_ByType(ProctorEventType type, bool requireFullscreen, bool expected) =>
        Assert.Equal(expected, ProctorRules.IsViolationType(type, requireFullscreen));

    [Fact]
    public void Counts_DedupsLeaveEventsWithinWindow()
    {
        Assert.True(ProctorRules.Counts(ProctorEventType.TabHidden, false, T, null));
        Assert.False(ProctorRules.Counts(ProctorEventType.WindowBlur, false, T.AddSeconds(1), T));   // cùng một lần chuyển tab
        Assert.True(ProctorRules.Counts(ProctorEventType.TabHidden, false, T.AddSeconds(4), T));
        Assert.True(ProctorRules.Counts(ProctorEventType.FullscreenExit, true, T.AddSeconds(1), T)); // thoát toàn màn hình không bị gộp
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(5, 0, false)]   // 0 = chỉ ghi nhận
    [InlineData(2, 3, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 3, true)]
    public void ShouldAutoSubmit(int violations, int max, bool expected) => Assert.Equal(expected, ProctorRules.ShouldAutoSubmit(violations, max));
}
