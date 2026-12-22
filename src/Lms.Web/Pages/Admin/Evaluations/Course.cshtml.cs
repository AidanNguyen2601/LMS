using Lms.Infrastructure.Persistence;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Admin.Evaluations;

/// <summary>Thiết lập đánh giá của khoá học và báo cáo 4 cấp Kirkpatrick.</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class CourseModel(EvaluationService evaluations, KnowledgeStatsService knowledge, LmsDbContext db, ReportExports exports) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty] public MetricInput Metric { get; set; } = new();
    public CourseEvaluationReport R { get; private set; } = null!;
    public KnowledgeStat K { get; private set; } = null!;
    public List<EvaluationForm> Forms { get; private set; } = [];
    public List<(Guid Id, string Title)> Exams { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostSettingsAsync(Guid? reactionFormId, Guid? behaviorFormId, int behaviorDelayDays, Guid? preTestExamId) =>
        RunAsync(() => evaluations.SaveSettingAsync(Id, reactionFormId, behaviorFormId, behaviorDelayDays, preTestExamId, Ct), Self, "Đã lưu thiết lập đánh giá.", LoadAsync);

    public Task<IActionResult> OnPostMetricAsync(Guid? metricId) =>
        RunAsync(() => evaluations.SaveMetricAsync(Id, metricId, Metric, Ct), () => Redirect($"?id={Id}#level4"), "Đã lưu chỉ số.", LoadAsync);

    public Task<IActionResult> OnPostDeleteMetricAsync(Guid metricId) =>
        RunAndRedirectAsync(() => evaluations.DeleteMetricAsync(Id, metricId, Ct), "Đã xoá chỉ số.", Self);

    public async Task<IActionResult> OnGetXlsxAsync()
    {
        await LoadAsync();
        var book = new XlsxWorkbook(Loc.Lookup);
        foreach (var (name, list) in new[] { ("Cấp 1 - Phản ứng", R.Reaction), ("Cấp 3 - Hành vi", R.Behavior) })
            book.AddSheet(name, ["Mẫu phiếu", "Câu hỏi", "Loại", "Số trả lời", "Điểm TB (1-5)", "1", "2", "3", "4", "5"],
                list.SelectMany(f => f.Stat.Questions.Select(q => new object?[]
                {
                    f.FormTitle, q.Text, q.Type == EvaluationQuestionType.Rating ? "Thang điểm" : "Tự luận", q.Responses, q.Average,
                    q.Distribution.ElementAtOrDefault(0), q.Distribution.ElementAtOrDefault(1), q.Distribution.ElementAtOrDefault(2), q.Distribution.ElementAtOrDefault(3), q.Distribution.ElementAtOrDefault(4),
                })));
        book.AddSheet("Góp ý (ẩn danh)", ["Cấp", "Câu hỏi", "Nội dung"],
            R.Reaction.Select(f => (1, f)).Concat(R.Behavior.Select(f => (3, f))).SelectMany(x => x.f.Stat.Questions.SelectMany(q => q.Comments.Select(c => new object?[] { x.Item1, q.Text, c }))));
        book.AddSheet("Cấp 2 - Kiến thức", ["Chỉ tiêu", "Giá trị"],
        [
            ["Học viên đã thi cuối khoá", K.Learners], ["Điểm TB cuối khoá (%)", K.PostAverage], ["Tỷ lệ đạt (%)", K.PassRate],
            ["Học viên làm kiểm tra đầu vào", K.PreLearners], ["Điểm TB đầu vào (%)", K.PreAverage], ["Số học viên có cả 2 điểm", K.Paired], ["Mức tiến bộ TB (điểm %)", K.PairedImprovement],
        ]);
        book.AddSheet("Cấp 4 - Kết quả", ["Chỉ số", "Đơn vị", "Ban đầu", "Mục tiêu", "Thực tế", "Ngày đo", "% đạt mục tiêu", "Ghi chú", "Giá trị quy đổi/đơn vị", "Lợi ích quy đổi"],
            R.Metrics.Select(m => new object?[] { m.Metric.Name, m.Metric.Unit, m.Metric.Baseline, m.Metric.Target, m.Metric.Actual, m.Metric.MeasuredOn, m.Achievement, m.Metric.Note, m.Metric.ValuePerUnit, m.Benefit }));
        if (R.Roi is { } roi)
            book.AddSheet("Cấp 5 - ROI", ["Chỉ tiêu", "Giá trị"], [["Lợi ích quy đổi", roi.Benefit], ["Chi phí đào tạo thực tế", roi.Cost], ["Lợi ích ròng", roi.NetBenefit], ["ROI %", roi.RoiPercent], ["BCR", roi.BenefitCostRatio]]);
        return File(book.ToBytes(), ReportExports.XlsxMime, exports.FileName("danh-gia-sau-dao-tao", "xlsx"));
    }

    private IActionResult Self() => RedirectToPage(new { id = Id });

    private async Task LoadAsync()
    {
        R = await evaluations.CourseReportAsync(Id, Ct);
        K = await knowledge.ForCourseAsync(Id, R.Setting?.PreTestExamId, Ct);
        Forms = (await evaluations.FormsAsync(Ct)).Where(f => f.IsActive || f.Id == R.Setting?.ReactionFormId || f.Id == R.Setting?.BehaviorFormId).ToList();
        Exams = (await db.Set<Exam>().AsNoTracking().Where(e => e.Status != ExamStatus.Archived).OrderBy(e => e.Title).Select(e => new { e.Id, e.Title }).ToListAsync(Ct))
            .Select(e => (e.Id, e.Title)).ToList();
    }
}
