using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed record PendingEvaluation(Guid RequestId, EvaluationLevel Level, Guid CourseId, string CourseTitle, string FormTitle, string? SubjectName, DateTime AvailableAt);
public sealed record EvaluationToFill(EvaluationRequest Request, EvaluationForm Form, string CourseTitle, string? SubjectName);
public sealed record FormStat(Guid FormId, string FormTitle, LevelStat Stat);
public sealed record MetricRow(ResultMetric Metric, decimal? Achievement, decimal? Benefit = null);
public sealed record CourseEvaluationReport(Guid CourseId, string CourseTitle, CourseEvaluationSetting? Setting, IReadOnlyList<FormStat> Reaction, IReadOnlyList<FormStat> Behavior,
    int BehaviorWaiting, IReadOnlyList<MetricRow> Metrics, RoiCalculator.Result? Roi = null);
public sealed record EvaluationOverviewRow(Guid CourseId, string Code, string Title, bool Configured, int ReactionSubmitted, decimal? ReactionAverage,
    int BehaviorSubmitted, decimal? BehaviorAverage, int Metrics);

public sealed class MetricInput
{
    public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public decimal Baseline { get; set; }
    public decimal Target { get; set; }
    public decimal? Actual { get; set; }
    public DateOnly? MeasuredOn { get; set; }
    public string? Note { get; set; }
    public decimal? ValuePerUnit { get; set; }
}

/// <summary>
/// Đánh giá sau đào tạo theo Kirkpatrick:
/// cấp 1 (phản ứng) — học viên trả lời phiếu khi hoàn thành khoá; cấp 3 (hành vi) — quản lý trực tiếp trả lời sau N ngày;
/// cấp 4 (kết quả) — chỉ số kinh doanh nhập tay. Cấp 2 (kiến thức) lấy từ điểm thi (module Thi, ghép ở tầng Web).
/// Góp ý tự luận hiển thị ẩn danh trong báo cáo.
/// </summary>
public sealed class EvaluationService(DbContext db, IClock clock, UserDirectory directory, INotificationService notifications)
{
    // ---------- Mẫu phiếu ----------
    public Task<List<EvaluationForm>> FormsAsync(CancellationToken ct = default) =>
        db.Set<EvaluationForm>().AsNoTracking().Include(f => f.Questions).OrderBy(f => f.Level).ThenBy(f => f.Title).ToListAsync(ct);

    public async Task<EvaluationForm> FormAsync(Guid id, CancellationToken ct = default)
    {
        var f = await db.Set<EvaluationForm>().Include(x => x.Questions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("mẫu phiếu đánh giá");
        f.Questions = f.Questions.OrderBy(q => q.SortOrder).ToList();
        return f;
    }

    public async Task<EvaluationForm> SaveFormAsync(Guid? id, string title, EvaluationLevel level, string? intro, bool active, CancellationToken ct = default)
    {
        new Guard().NotEmpty(title, "Title", "Tên mẫu phiếu").MaxLength(title, 300, "Title", "Tên mẫu phiếu").ThrowIfInvalid();
        var f = id is { } e ? await FormAsync(e, ct) : new EvaluationForm();
        if (id is not null && f.Level != level && await db.Set<EvaluationRequest>().AnyAsync(r => r.FormId == f.Id, ct))
            throw new ValidationException("Mẫu phiếu đã được dùng, không đổi được cấp đánh giá.");
        f.Title = title.Trim(); f.Level = level; f.Intro = intro?.Trim(); f.IsActive = active;
        if (id is null) db.Add(f);
        await db.SaveChangesAsync(ct);
        return f;
    }

    public async Task AddQuestionAsync(Guid formId, string text, EvaluationQuestionType type, bool required, CancellationToken ct = default)
    {
        new Guard().NotEmpty(text, "Text", "Nội dung câu hỏi").MaxLength(text, 1000, "Text", "Nội dung câu hỏi").ThrowIfInvalid();
        var f = await FormAsync(formId, ct);
        f.Questions.Add(new EvaluationQuestion
        {
            FormId = formId, Text = text.Trim(), Type = type, IsRequired = required, SortOrder = f.Questions.Select(q => q.SortOrder).DefaultIfEmpty(0).Max() + 1,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteQuestionAsync(Guid formId, Guid questionId, CancellationToken ct = default)
    {
        var f = await FormAsync(formId, ct);
        var q = f.Questions.FirstOrDefault(x => x.Id == questionId) ?? throw new NotFoundException("câu hỏi");
        if (await db.Set<EvaluationAnswer>().AnyAsync(a => a.QuestionId == questionId, ct))
            throw new ValidationException("Câu hỏi đã có người trả lời, không xoá được (giữ lịch sử). Hãy tạo mẫu phiếu mới nếu cần đổi bộ câu hỏi.");
        db.Remove(q);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Tạo 2 mẫu phiếu chuẩn (cấp 1, cấp 3) nếu doanh nghiệp chưa có mẫu nào.</summary>
    public async Task<int> EnsureDefaultFormsAsync(CancellationToken ct = default)
    {
        var created = 0;
        if (!await db.Set<EvaluationForm>().AnyAsync(f => f.Level == EvaluationLevel.Reaction, ct))
        {
            db.Add(Build("Phiếu đánh giá khoá học (cấp 1 — phản ứng)", EvaluationLevel.Reaction, "Ý kiến của bạn giúp chúng tôi cải thiện chương trình đào tạo.",
            [
                ("Nội dung khoá học hữu ích cho công việc của tôi", EvaluationQuestionType.Rating, true),
                ("Nội dung rõ ràng, dễ hiểu", EvaluationQuestionType.Rating, true),
                ("Giảng viên/tài liệu truyền đạt tốt", EvaluationQuestionType.Rating, true),
                ("Thời lượng và hình thức học phù hợp", EvaluationQuestionType.Rating, true),
                ("Tôi sẽ giới thiệu khoá học cho đồng nghiệp", EvaluationQuestionType.Rating, true),
                ("Điều bạn thích nhất / cần cải thiện", EvaluationQuestionType.Text, false),
            ]));
            created++;
        }
        if (!await db.Set<EvaluationForm>().AnyAsync(f => f.Level == EvaluationLevel.Behavior, ct))
        {
            db.Add(Build("Phiếu quản lý đánh giá áp dụng sau đào tạo (cấp 3 — hành vi)", EvaluationLevel.Behavior,
                "Đánh giá mức độ nhân viên áp dụng kiến thức đã học vào công việc sau khoá học.",
            [
                ("Nhân viên áp dụng kiến thức/kỹ năng đã học vào công việc", EvaluationQuestionType.Rating, true),
                ("Chất lượng/hiệu quả công việc liên quan được cải thiện", EvaluationQuestionType.Rating, true),
                ("Nhân viên chia sẻ, hướng dẫn lại cho đồng nghiệp", EvaluationQuestionType.Rating, false),
                ("Ví dụ cụ thể về thay đổi hoặc trở ngại khi áp dụng", EvaluationQuestionType.Text, false),
            ]));
            created++;
        }
        await db.SaveChangesAsync(ct);
        return created;
    }

    private static EvaluationForm Build(string title, EvaluationLevel level, string intro, (string Text, EvaluationQuestionType Type, bool Required)[] questions)
    {
        var f = new EvaluationForm { Title = title, Level = level, Intro = intro };
        f.Questions = questions.Select((q, i) => new EvaluationQuestion { FormId = f.Id, Text = q.Text, Type = q.Type, IsRequired = q.Required, SortOrder = i + 1 }).ToList();
        return f;
    }

    // ---------- Thiết lập theo khoá học ----------
    public Task<CourseEvaluationSetting?> SettingAsync(Guid courseId, CancellationToken ct = default) =>
        db.Set<CourseEvaluationSetting>().AsNoTracking().FirstOrDefaultAsync(s => s.CourseId == courseId, ct);

    public async Task SaveSettingAsync(Guid courseId, Guid? reactionFormId, Guid? behaviorFormId, int behaviorDelayDays, Guid? preTestExamId, CancellationToken ct = default)
    {
        if (!await db.Set<Course>().AnyAsync(c => c.Id == courseId, ct)) throw new NotFoundException("khoá học");
        if (behaviorDelayDays is < 7 or > 365) throw new ValidationException("Số ngày chờ đánh giá hành vi từ 7 đến 365.");
        if (reactionFormId is { } r && !await db.Set<EvaluationForm>().AnyAsync(f => f.Id == r && f.Level == EvaluationLevel.Reaction, ct))
            throw new ValidationException("Phiếu cấp 1 không hợp lệ.");
        if (behaviorFormId is { } b && !await db.Set<EvaluationForm>().AnyAsync(f => f.Id == b && f.Level == EvaluationLevel.Behavior, ct))
            throw new ValidationException("Phiếu cấp 3 không hợp lệ.");
        var s = await db.Set<CourseEvaluationSetting>().FirstOrDefaultAsync(x => x.CourseId == courseId, ct);
        if (s is null) db.Add(s = new CourseEvaluationSetting { CourseId = courseId });
        s.ReactionFormId = reactionFormId; s.BehaviorFormId = behaviorFormId; s.BehaviorDelayDays = behaviorDelayDays; s.PreTestExamId = preTestExamId;
        await db.SaveChangesAsync(ct);
    }

    // ---------- Tạo phiếu khi hoàn thành khoá học ----------
    public async Task CreateForCompletionAsync(CourseCompleted e, CancellationToken ct = default)
    {
        var s = await SettingAsync(e.CourseId, ct);
        if (s is null || (s.ReactionFormId is null && s.BehaviorFormId is null)) return;
        if (await db.Set<EvaluationRequest>().AnyAsync(r => r.CompletionId == e.CompletionId, ct)) return; // xử lý lặp sự kiện
        var course = await db.Set<Course>().Where(c => c.Id == e.CourseId).Select(c => c.Title).FirstOrDefaultAsync(ct) ?? "";
        var now = clock.UtcNow;
        EvaluationRequest? reaction = null;
        if (s.ReactionFormId is { } rf && await FormActiveAsync(rf, ct))
            db.Add(reaction = new EvaluationRequest
            {
                FormId = rf, Level = EvaluationLevel.Reaction, CourseId = e.CourseId, CompletionId = e.CompletionId, SubjectUserId = e.UserId, RespondentId = e.UserId,
                AvailableAt = now, Notified = true,
            });
        if (s.BehaviorFormId is { } bf && await FormActiveAsync(bf, ct) && (await directory.GetAsync(e.UserId, ct))?.ManagerId is { } manager)
            db.Add(new EvaluationRequest
            {
                FormId = bf, Level = EvaluationLevel.Behavior, CourseId = e.CourseId, CompletionId = e.CompletionId, SubjectUserId = e.UserId, RespondentId = manager,
                AvailableAt = e.CompletedAt.AddDays(s.BehaviorDelayDays),
            });
        await db.SaveChangesAsync(ct);
        if (reaction is not null)
            await notifications.NotifyAsync(e.UserId, "Mời bạn đánh giá khoá học", $"Bạn vừa hoàn thành \"{course}\". Dành 2 phút cho ý kiến của bạn nhé.",
                $"/Learn/Evaluate?id={reaction.Id}", false, ct);
    }

    private Task<bool> FormActiveAsync(Guid id, CancellationToken ct) => db.Set<EvaluationForm>().AnyAsync(f => f.Id == id && f.IsActive, ct);

    /// <summary>Job nền: báo quản lý khi đến hạn đánh giá hành vi (cấp 3).</summary>
    public async Task<int> NotifyDueAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var due = await db.Set<EvaluationRequest>().Where(r => r.Status == EvaluationRequestStatus.Pending && !r.Notified && r.AvailableAt <= now).OrderBy(r => r.AvailableAt).Take(500).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var courseIds = due.Select(r => r.CourseId).Distinct().ToList();
        var courses = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var subjects = (await directory.GetManyAsync(due.Select(r => r.SubjectUserId).Distinct(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        foreach (var r in due)
        {
            r.Notified = true;
            await db.SaveChangesAsync(ct);
            await notifications.NotifyAsync(r.RespondentId, "Đánh giá áp dụng sau đào tạo",
                $"Mời bạn đánh giá mức độ {subjects.GetValueOrDefault(r.SubjectUserId, "nhân viên")} áp dụng kiến thức khoá \"{courses.GetValueOrDefault(r.CourseId)}\" vào công việc.",
                $"/Learn/Evaluate?id={r.Id}", true, ct);
        }
        return due.Count;
    }


    /// <summary>Job nền: nhắc lại người trả lời các phiếu đã mở nhưng chưa trả lời (xem EvaluationReminderRules). Chỉ nhắc phiếu của biểu mẫu còn hiệu lực.</summary>
    public async Task<int> RemindPendingAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var candidates = await db.Set<EvaluationRequest>()
            .Where(r => r.Status == EvaluationRequestStatus.Pending && r.AvailableAt <= now.AddDays(-EvaluationReminderRules.FirstAfterDays) && r.ReminderCount < EvaluationReminderRules.MaxReminders)
            .OrderBy(r => r.AvailableAt).Take(500).ToListAsync(ct);
        var due = candidates.Where(r => EvaluationReminderRules.ShouldRemind(r.AvailableAt, r.LastReminderAt, r.ReminderCount, now)).ToList();
        if (due.Count == 0) return 0;
        var formIds = due.Select(r => r.FormId).Distinct().ToList();
        var activeForms = (await db.Set<EvaluationForm>().Where(f => formIds.Contains(f.Id) && f.IsActive).Select(f => f.Id).ToListAsync(ct)).ToHashSet();
        var courseIds = due.Select(r => r.CourseId).Distinct().ToList();
        var courses = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var subjects = (await directory.GetManyAsync(due.Select(r => r.SubjectUserId).Distinct(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        var sent = 0;
        foreach (var r in due.Where(r => activeForms.Contains(r.FormId)))
        {
            r.ReminderCount++;
            r.LastReminderAt = now;
            await db.SaveChangesAsync(ct);
            var course = courses.GetValueOrDefault(r.CourseId);
            var text = r.Level == EvaluationLevel.Behavior
                ? $"Bạn chưa trả lời phiếu đánh giá mức độ {subjects.GetValueOrDefault(r.SubjectUserId, "nhân viên")} áp dụng kiến thức khoá \"{course}\" vào công việc."
                : $"Bạn chưa trả lời phiếu đánh giá khoá \"{course}\". Góp ý của bạn giúp cải thiện chất lượng đào tạo.";
            await notifications.NotifyAsync(r.RespondentId, "Nhắc: phiếu đánh giá chưa trả lời", text, $"/Learn/Evaluate?id={r.Id}", true, ct);
            sent++;
        }
        return sent;
    }
    // ---------- Trả lời phiếu ----------
    public async Task<List<PendingEvaluation>> PendingForAsync(Guid userId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var list = await (from r in db.Set<EvaluationRequest>()
                          join f in db.Set<EvaluationForm>() on r.FormId equals f.Id
                          join c in db.Set<Course>() on r.CourseId equals c.Id
                          where r.RespondentId == userId && r.Status == EvaluationRequestStatus.Pending && r.AvailableAt <= now
                          orderby r.AvailableAt
                          select new { r.Id, r.Level, r.CourseId, c.Title, FormTitle = f.Title, r.SubjectUserId, r.AvailableAt }).ToListAsync(ct);
        var names = (await directory.GetManyAsync(list.Select(x => x.SubjectUserId).Distinct(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return list.Select(x => new PendingEvaluation(x.Id, x.Level, x.CourseId, x.Title, x.FormTitle,
            x.Level == EvaluationLevel.Behavior ? names.GetValueOrDefault(x.SubjectUserId) : null, x.AvailableAt)).ToList();
    }

    /// <summary>Phiếu cấp 1 đang chờ của học viên cho một khoá học (hiện lời mời trên trang khoá học).</summary>
    public Task<Guid?> PendingReactionForCourseAsync(Guid userId, Guid courseId, CancellationToken ct = default) =>
        db.Set<EvaluationRequest>().Where(r => r.RespondentId == userId && r.CourseId == courseId && r.Level == EvaluationLevel.Reaction && r.Status == EvaluationRequestStatus.Pending)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);

    public async Task<EvaluationToFill> ToFillAsync(Guid requestId, Guid userId, CancellationToken ct = default)
    {
        var r = await db.Set<EvaluationRequest>().AsNoTracking().Include(x => x.Answers).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException("phiếu đánh giá");
        if (r.RespondentId != userId) throw new ForbiddenException("Phiếu đánh giá này không dành cho bạn.");
        if (r.AvailableAt > clock.UtcNow) throw new ValidationException("Chưa đến thời gian đánh giá.");
        var form = await FormAsync(r.FormId, ct);
        var course = await db.Set<Course>().Where(c => c.Id == r.CourseId).Select(c => c.Title).FirstOrDefaultAsync(ct) ?? "";
        var subject = r.Level == EvaluationLevel.Behavior ? (await directory.GetAsync(r.SubjectUserId, ct))?.FullName : null;
        return new EvaluationToFill(r, form, course, subject);
    }

    public async Task SubmitAsync(Guid requestId, Guid userId, IReadOnlyDictionary<Guid, (int? Rating, string? Text)> answers, CancellationToken ct = default)
    {
        var r = await db.Set<EvaluationRequest>().Include(x => x.Answers).FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException("phiếu đánh giá");
        if (r.RespondentId != userId) throw new ForbiddenException("Phiếu đánh giá này không dành cho bạn.");
        if (r.Status != EvaluationRequestStatus.Pending) throw new ValidationException("Phiếu đã được gửi trước đó. Cảm ơn bạn!");
        if (r.AvailableAt > clock.UtcNow) throw new ValidationException("Chưa đến thời gian đánh giá.");
        var form = await FormAsync(r.FormId, ct);
        var errors = EvaluationStats.Validate(form.Questions, answers);
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));
        foreach (var q in form.Questions)
        {
            if (!answers.TryGetValue(q.Id, out var a)) continue;
            var text = a.Text?.Trim();
            if (a.Rating is null && string.IsNullOrEmpty(text)) continue;
            r.Answers.Add(new EvaluationAnswer
            {
                RequestId = r.Id, QuestionId = q.Id,
                Rating = q.Type == EvaluationQuestionType.Rating ? a.Rating : null,
                Text = q.Type == EvaluationQuestionType.Text ? (text?.Length > 4000 ? text[..4000] : text) : null,
            });
        }
        r.Status = EvaluationRequestStatus.Submitted;
        r.SubmittedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    // ---------- Cấp 4: chỉ số kết quả ----------
    public async Task SaveMetricAsync(Guid courseId, Guid? id, MetricInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Name, "Name", "Tên chỉ số").MaxLength(input.Name, 300, "Name", "Tên chỉ số").ThrowIfInvalid();
        if (!await db.Set<Course>().AnyAsync(c => c.Id == courseId, ct)) throw new NotFoundException("khoá học");
        var m = id is { } e ? await db.Set<ResultMetric>().FirstOrDefaultAsync(x => x.Id == e && x.CourseId == courseId, ct) ?? throw new NotFoundException("chỉ số") : new ResultMetric { CourseId = courseId };
        m.Name = input.Name.Trim(); m.Unit = input.Unit?.Trim(); m.Baseline = input.Baseline; m.Target = input.Target; m.Actual = input.Actual;
        new Guard().Require(input.ValuePerUnit is null or >= 0, "ValuePerUnit", "Giá trị quy đổi không được âm.").ThrowIfInvalid();
        m.MeasuredOn = input.MeasuredOn; m.Note = input.Note?.Trim(); m.ValuePerUnit = input.ValuePerUnit;
        if (id is null) db.Add(m);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteMetricAsync(Guid courseId, Guid id, CancellationToken ct = default)
    {
        var m = await db.Set<ResultMetric>().FirstOrDefaultAsync(x => x.Id == id && x.CourseId == courseId, ct) ?? throw new NotFoundException("chỉ số");
        db.Remove(m);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Báo cáo ----------
    public async Task<CourseEvaluationReport> CourseReportAsync(Guid courseId, CancellationToken ct = default)
    {
        var title = await db.Set<Course>().Where(c => c.Id == courseId).Select(c => c.Title).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("khoá học");
        var setting = await SettingAsync(courseId, ct);
        var now = clock.UtcNow;
        var requests = await db.Set<EvaluationRequest>().AsNoTracking().Include(r => r.Answers)
            .Where(r => r.CourseId == courseId && r.Status != EvaluationRequestStatus.Cancelled).ToListAsync(ct);
        var formIds = requests.Select(r => r.FormId).Distinct().ToList();
        var forms = await db.Set<EvaluationForm>().AsNoTracking().Include(f => f.Questions).Where(f => formIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);

        List<FormStat> Level(EvaluationLevel level) => requests.Where(r => r.Level == level && r.AvailableAt <= now).GroupBy(r => r.FormId)
            .Select(g => new FormStat(g.Key, forms[g.Key].Title, EvaluationStats.Summarize(forms[g.Key].Questions.ToList(), g.Count(),
                g.Where(r => r.Status == EvaluationRequestStatus.Submitted).Select(r => (IReadOnlyList<EvaluationAnswer>)r.Answers).ToList())))
            .OrderByDescending(f => f.Stat.Requested).ToList();

        var metrics = await db.Set<ResultMetric>().AsNoTracking().Where(m => m.CourseId == courseId).OrderBy(m => m.Name).ToListAsync(ct);
        return new CourseEvaluationReport(courseId, title, setting, Level(EvaluationLevel.Reaction), Level(EvaluationLevel.Behavior),
            requests.Count(r => r.Level == EvaluationLevel.Behavior && r.AvailableAt > now),
            metrics.Select(m => new MetricRow(m, EvaluationStats.MetricAchievement(m.Baseline, m.Target, m.Actual), RoiCalculator.MetricBenefit(new(m.Baseline, m.Target, m.Actual, m.ValuePerUnit)))).ToList(),
            RoiCalculator.Compute(metrics.Select(m => new RoiCalculator.MetricInput(m.Baseline, m.Target, m.Actual, m.ValuePerUnit)), await TrainingCostAsync(courseId, ct)));
    }

    /// <summary>Chi phí đào tạo thực tế của khoá: tổng chi phí trong các kế hoạch đào tạo gắn vào hạng mục của khoá này.</summary>
    private async Task<decimal> TrainingCostAsync(Guid courseId, CancellationToken ct)
    {
        var itemIds = await db.Set<TrainingPlanItem>().Where(i => i.CourseId == courseId).Select(i => i.Id).ToListAsync(ct);
        if (itemIds.Count == 0) return 0;
        return await db.Set<TrainingExpense>().Where(e => e.ItemId != null && itemIds.Contains(e.ItemId.Value)).SumAsync(e => (decimal?)e.Amount, ct) ?? 0;
    }

    /// <summary>Tổng quan các khoá học: đã thiết lập đánh giá chưa, điểm trung bình cấp 1/cấp 3, số chỉ số cấp 4.</summary>
    public async Task<List<EvaluationOverviewRow>> OverviewAsync(CancellationToken ct = default)
    {
        var courses = await db.Set<Course>().AsNoTracking().Where(c => c.Status != CourseStatus.Archived).OrderBy(c => c.Title).Select(c => new { c.Id, c.Code, c.Title }).ToListAsync(ct);
        var settings = (await db.Set<CourseEvaluationSetting>().Where(s => s.ReactionFormId != null || s.BehaviorFormId != null).Select(s => s.CourseId).ToListAsync(ct)).ToHashSet();
        var ratings = await (from a in db.Set<EvaluationAnswer>()
                             join r in db.Set<EvaluationRequest>() on a.RequestId equals r.Id
                             where a.Rating != null
                             group a by new { r.CourseId, r.Level } into g
                             select new { g.Key.CourseId, g.Key.Level, Avg = g.Average(x => (double)x.Rating!.Value) }).ToListAsync(ct);
        var submitted = await db.Set<EvaluationRequest>().Where(r => r.Status == EvaluationRequestStatus.Submitted).GroupBy(r => new { r.CourseId, r.Level })
            .Select(g => new { g.Key.CourseId, g.Key.Level, N = g.Count() }).ToListAsync(ct);
        var metrics = await db.Set<ResultMetric>().GroupBy(m => m.CourseId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        decimal? Avg(Guid c, EvaluationLevel l) => ratings.FirstOrDefault(x => x.CourseId == c && x.Level == l) is { } x ? Math.Round((decimal)x.Avg, 2) : null;
        int N(Guid c, EvaluationLevel l) => submitted.FirstOrDefault(x => x.CourseId == c && x.Level == l)?.N ?? 0;
        return courses.Select(c => new EvaluationOverviewRow(c.Id, c.Code, c.Title, settings.Contains(c.Id), N(c.Id, EvaluationLevel.Reaction), Avg(c.Id, EvaluationLevel.Reaction),
            N(c.Id, EvaluationLevel.Behavior), Avg(c.Id, EvaluationLevel.Behavior), metrics.GetValueOrDefault(c.Id))).ToList();
    }
}

/// <summary>Hoàn thành khoá học → tạo phiếu đánh giá cấp 1 (học viên) và cấp 3 (quản lý, sau N ngày) theo thiết lập của khoá.</summary>
internal sealed class CourseCompletedEvaluationHandler(EvaluationService evaluations) : IEventHandler<CourseCompleted>
{
    public Task HandleAsync(CourseCompleted e, CancellationToken ct) => evaluations.CreateForCompletionAsync(e, ct);
}
