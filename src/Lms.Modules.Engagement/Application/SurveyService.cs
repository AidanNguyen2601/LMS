using System.Text;
using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Engagement.Application;

public sealed class SurveyInput
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public bool Anonymous { get; set; } = true;
    public bool IsEngagement { get; set; }
    public DateTime? CloseAtUtc { get; set; }
    public List<Guid> DepartmentIds { get; set; } = [];
}

public sealed record SurveyListRow(Survey Survey, int Questions, int Responses, int Audience);
public sealed record SurveyForm(Survey Survey, List<SurveyQuestion> Questions);
public sealed record ChoiceCount(string Choice, int Count);
public sealed record GroupStat(string Department, int Responses, double? Average);
public sealed record QuestionResult(SurveyQuestion Question, int Answered, double? Average, int[] Distribution, List<ChoiceCount> Choices, List<string> Texts, List<GroupStat> Groups);
public sealed record SurveyResults(Survey Survey, int Audience, int Responses, double? ResponseRate, double? EngagementIndex, List<QuestionResult> Questions);

/// <summary>Khảo sát độc lập (gồm khảo sát gắn kết): tạo, mở/đóng, trả lời (ẩn danh hoặc nêu tên), kết quả có che nhóm nhỏ.</summary>
public sealed class SurveyService(DbContext db, IClock clock, UserDirectory directory, INotificationService notifications)
{
    // ---------- Quản trị ----------
    public async Task<List<SurveyListRow>> ListAsync(CancellationToken ct = default)
    {
        var surveys = await db.Set<Survey>().AsNoTracking().Include(s => s.Questions).Include(s => s.Audience).OrderByDescending(s => s.CreatedAt).Take(200).ToListAsync(ct);
        var counts = await db.Set<SurveyParticipation>().AsNoTracking().GroupBy(p => p.SurveyId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var users = await directory.GetAllAsync(true, ct);
        var parents = await directory.GetDepartmentParentsAsync(ct);
        return surveys.Select(s => new SurveyListRow(s, s.Questions.Count, counts.GetValueOrDefault(s.Id), AudienceUsers(s, users, parents).Count)).ToList();
    }

    public async Task<Survey> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<Survey>().Include(s => s.Questions).Include(s => s.Audience).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("khảo sát");

    public async Task<Survey> SaveAsync(Guid? id, SurveyInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, "Title", "Tên khảo sát").MaxLength(input.Title, 300, "Title", "Tên khảo sát").MaxLength(input.Description, 2000, "Description", "Mô tả").ThrowIfInvalid();
        var s = id is { } e ? await GetAsync(e, ct) : new Survey();
        if (s.Status != SurveyStatus.Draft && id is not null) throw new ValidationException("Chỉ sửa được khảo sát ở trạng thái nháp.");
        s.Title = input.Title.Trim(); s.Description = input.Description?.Trim(); s.Anonymous = input.Anonymous; s.IsEngagement = input.IsEngagement; s.CloseAt = input.CloseAtUtc;
        var wanted = input.DepartmentIds.Distinct().ToList();
        s.Audience.RemoveAll(a => !wanted.Contains(a.DepartmentId));
        foreach (var d in wanted.Where(d => s.Audience.All(a => a.DepartmentId != d))) s.Audience.Add(new SurveyAudience { DepartmentId = d });
        if (id is null) db.Add(s);
        await db.SaveChangesAsync(ct);
        return s;
    }

    public async Task AddQuestionAsync(Guid surveyId, string text, SurveyQuestionType type, string? options, bool required, CancellationToken ct = default)
    {
        new Guard().NotEmpty(text, "Text", "Nội dung câu hỏi").MaxLength(text, 500, "Text", "Nội dung câu hỏi").MaxLength(options, 1000, "Options", "Lựa chọn").ThrowIfInvalid();
        var s = await GetAsync(surveyId, ct);
        if (s.Status != SurveyStatus.Draft) throw new ValidationException("Không thêm câu hỏi vào khảo sát đã mở.");
        if (type == SurveyQuestionType.Choice && SurveyRules.ParseOptions(options).Count < 2) throw new ValidationException("Câu hỏi dạng chọn cần ít nhất 2 lựa chọn (mỗi dòng một lựa chọn).");
        if (s.Questions.Count >= 50) throw new ValidationException("Tối đa 50 câu hỏi.");
        s.Questions.Add(new SurveyQuestion
        {
            Text = text.Trim(), Type = type, IsRequired = required, SortOrder = s.Questions.Select(q => q.SortOrder).DefaultIfEmpty(0).Max() + 1,
            Options = type == SurveyQuestionType.Choice ? string.Join("\n", SurveyRules.ParseOptions(options)) : null,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteQuestionAsync(Guid surveyId, Guid questionId, CancellationToken ct = default)
    {
        var s = await GetAsync(surveyId, ct);
        if (s.Status != SurveyStatus.Draft) throw new ValidationException("Không xoá câu hỏi của khảo sát đã mở.");
        db.Remove(s.Questions.FirstOrDefault(q => q.Id == questionId) ?? throw new NotFoundException("câu hỏi"));
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        if (s.Status != SurveyStatus.Draft) throw new ValidationException("Chỉ xoá được khảo sát nháp. Khảo sát đã mở thì đóng lại và giữ kết quả.");
        db.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Mở khảo sát và báo cho những người được khảo sát.</summary>
    public async Task<int> OpenAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        if (s.Status != SurveyStatus.Draft) throw new ValidationException("Khảo sát đã được mở.");
        if (s.Questions.Count == 0) throw new ValidationException("Thêm ít nhất một câu hỏi trước khi mở.");
        if (s.CloseAt is { } c && c <= clock.UtcNow) throw new ValidationException("Hạn đóng phải ở tương lai.");
        s.Status = SurveyStatus.Open; s.OpenedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        var users = AudienceUsers(s, await directory.GetAllAsync(true, ct), await directory.GetDepartmentParentsAsync(ct));
        foreach (var u in users)
            await notifications.NotifyAsync(u.Id, "Có khảo sát mới", $"Mời bạn tham gia khảo sát \"{s.Title}\"{(s.Anonymous ? " (ẩn danh)" : "")}.", "/Learn/Surveys", false, ct);
        return users.Count;
    }

    public async Task CloseAsync(Guid id, CancellationToken ct = default)
    {
        var s = await GetAsync(id, ct);
        if (s.Status != SurveyStatus.Open) throw new ValidationException("Khảo sát không ở trạng thái đang mở.");
        s.Status = SurveyStatus.Closed; s.ClosedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Đóng các khảo sát đã quá hạn (job nền).</summary>
    public async Task<int> CloseExpiredAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var list = await db.Set<Survey>().Where(s => s.Status == SurveyStatus.Open && s.CloseAt != null && s.CloseAt <= now).ToListAsync(ct);
        foreach (var s in list) { s.Status = SurveyStatus.Closed; s.ClosedAt = now; }
        if (list.Count > 0) await db.SaveChangesAsync(ct);
        return list.Count;
    }

    private static List<UserOrgInfo> AudienceUsers(Survey s, List<UserOrgInfo> users, Dictionary<Guid, Guid?> parents)
    {
        var expanded = SurveyRules.ExpandAudience(s.Audience.Select(a => a.DepartmentId).ToList(), parents);
        return users.Where(u => u.IsActive && SurveyRules.InAudience(expanded, u.DepartmentId)).ToList();
    }

    // ---------- Trả lời ----------
    /// <summary>Khảo sát đang mở mà người này thuộc đối tượng và chưa tham gia.</summary>
    public async Task<List<Survey>> PendingForAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await directory.GetAsync(userId, ct);
        if (user is null) return [];
        var done = (await db.Set<SurveyParticipation>().AsNoTracking().Where(p => p.UserId == userId).Select(p => p.SurveyId).ToListAsync(ct)).ToHashSet();
        var open = await db.Set<Survey>().AsNoTracking().Include(s => s.Audience).Where(s => s.Status == SurveyStatus.Open).OrderBy(s => s.OpenedAt).ToListAsync(ct);
        var parents = await directory.GetDepartmentParentsAsync(ct);
        return open.Where(s => !done.Contains(s.Id) && SurveyRules.InAudience(SurveyRules.ExpandAudience(s.Audience.Select(a => a.DepartmentId).ToList(), parents), user.DepartmentId)).ToList();
    }

    public async Task<SurveyForm> FormAsync(Guid surveyId, Guid userId, CancellationToken ct = default)
    {
        var s = await GetAsync(surveyId, ct);
        await EnsureCanRespondAsync(s, userId, ct);
        return new SurveyForm(s, s.Questions.OrderBy(q => q.SortOrder).ToList());
    }

    private async Task EnsureCanRespondAsync(Survey s, Guid userId, CancellationToken ct)
    {
        if (s.Status != SurveyStatus.Open) throw new ValidationException("Khảo sát chưa mở hoặc đã đóng.");
        var user = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        if (!SurveyRules.InAudience(SurveyRules.ExpandAudience(s.Audience.Select(a => a.DepartmentId).ToList(), await directory.GetDepartmentParentsAsync(ct)), user.DepartmentId))
            throw new ForbiddenException("Khảo sát này không dành cho bạn.");
        if (await db.Set<SurveyParticipation>().AnyAsync(p => p.SurveyId == s.Id && p.UserId == userId, ct)) throw new ValidationException("Bạn đã tham gia khảo sát này.");
    }

    public async Task SubmitAsync(Guid userId, Guid surveyId, IReadOnlyDictionary<Guid, (int? Rating, string? Text, string? Choice)> answers, CancellationToken ct = default)
    {
        var s = await GetAsync(surveyId, ct);
        await EnsureCanRespondAsync(s, userId, ct);
        var user = await directory.GetAsync(userId, ct);
        var resp = new SurveyResponse { SurveyId = s.Id, UserId = s.Anonymous ? null : userId, DepartmentId = user?.DepartmentId };
        foreach (var q in s.Questions)
        {
            var a = answers.GetValueOrDefault(q.Id);
            if (SurveyRules.ValidateAnswer(q, a.Rating, a.Text, a.Choice) is { } err) throw new ValidationException(err);
            if (q.Type == SurveyQuestionType.Rating && a.Rating is { } r) resp.Answers.Add(new SurveyAnswer { QuestionId = q.Id, Rating = r });
            else if (q.Type == SurveyQuestionType.Text && !string.IsNullOrWhiteSpace(a.Text)) resp.Answers.Add(new SurveyAnswer { QuestionId = q.Id, Text = a.Text.Trim() });
            else if (q.Type == SurveyQuestionType.Choice && !string.IsNullOrWhiteSpace(a.Choice)) resp.Answers.Add(new SurveyAnswer { QuestionId = q.Id, Choice = a.Choice.Trim() });
        }
        var now = clock.UtcNow;
        var part = new SurveyParticipation { SurveyId = s.Id, UserId = userId, SubmittedAt = now.Date };
        if (s.Anonymous)
        {
            // Ẩn danh thật sự: không để dấu vết thời điểm/người tạo để đối chiếu giữa "đã tham gia" và câu trả lời (chỉ giữ ngày)
            resp.CreatedAt = now.Date; resp.CreatedBy = Guid.Empty; part.CreatedAt = now.Date;
            foreach (var a in resp.Answers) { a.CreatedAt = now.Date; a.CreatedBy = Guid.Empty; }
        }
        db.Add(resp);
        db.Add(part);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Kết quả ----------
    public async Task<SurveyResults> ResultsAsync(Guid surveyId, CancellationToken ct = default)
    {
        var s = await GetAsync(surveyId, ct);
        var responses = await db.Set<SurveyResponse>().AsNoTracking().Include(r => r.Answers).Where(r => r.SurveyId == surveyId).ToListAsync(ct);
        var users = await directory.GetAllAsync(true, ct);
        var audience = AudienceUsers(s, users, await directory.GetDepartmentParentsAsync(ct)).Count;
        var deptNames = (await directory.DepartmentsAsync(ct)).ToDictionary(d => d.Id, d => d.Name);
        var results = new List<QuestionResult>();
        var allRatings = new List<int>();
        foreach (var q in s.Questions.OrderBy(q => q.SortOrder))
        {
            var answers = responses.SelectMany(r => r.Answers.Where(a => a.QuestionId == q.Id).Select(a => (r, a))).ToList();
            var dist = new int[5]; List<GroupStat> groups = [];
            double? avg = null;
            if (q.Type == SurveyQuestionType.Rating)
            {
                var ratings = answers.Where(x => x.a.Rating != null).Select(x => (x.r, v: x.a.Rating!.Value)).ToList();
                foreach (var x in ratings) dist[x.v - 1]++;
                avg = ratings.Count == 0 ? null : Math.Round(ratings.Average(x => x.v), 2);
                if (s.IsEngagement) allRatings.AddRange(ratings.Select(x => x.v));
                groups = ratings.GroupBy(x => x.r.DepartmentId).Where(g => SurveyRules.ShowGroup(g.Count()))
                    .Select(g => new GroupStat(g.Key is { } d ? deptNames.GetValueOrDefault(d, "—") : "Chưa phân phòng ban", g.Count(), Math.Round(g.Average(x => x.v), 2))).OrderBy(g => g.Department).ToList();
            }
            var choices = q.Type == SurveyQuestionType.Choice ? answers.GroupBy(x => x.a.Choice!).Select(g => new ChoiceCount(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList() : [];
            // Nhận xét tự do: đảo thứ tự để không suy ra người trả lời từ thứ tự nộp
            var texts = q.Type == SurveyQuestionType.Text ? answers.Select(x => x.a.Text!).OrderBy(t => t, StringComparer.Ordinal).ToList() : [];
            results.Add(new QuestionResult(q, answers.Count, avg, dist, choices, texts, groups));
        }
        return new SurveyResults(s, audience, responses.Count, audience == 0 ? null : Math.Round(responses.Count * 100.0 / audience, 1), s.IsEngagement ? SurveyRules.EngagementIndex(allRatings) : null, results);
    }

    /// <summary>Xuất câu trả lời ra CSV. Khảo sát ẩn danh: không có cột người trả lời và phòng ban, thứ tự xáo theo nội dung.</summary>
    public async Task<string> ExportCsvAsync(Guid surveyId, CancellationToken ct = default)
    {
        var s = await GetAsync(surveyId, ct);
        var qs = s.Questions.OrderBy(q => q.SortOrder).ToList();
        var responses = await db.Set<SurveyResponse>().AsNoTracking().Include(r => r.Answers).Where(r => r.SurveyId == surveyId).ToListAsync(ct);
        var names = s.Anonymous ? [] : (await directory.GetManyAsync(responses.Where(r => r.UserId != null).Select(r => r.UserId!.Value), ct)).ToDictionary(u => u.Id, u => u.FullName);
        var rows = responses.Select(r => (key: string.Join("|", qs.Select(q => Cell(r, q))), r)).ToList();
        if (s.Anonymous) rows = rows.OrderBy(x => x.key, StringComparer.Ordinal).ToList();
        string Esc(string v) => "\"" + v.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", (s.Anonymous ? Array.Empty<string>() : ["Người trả lời"]).Concat(qs.Select(q => Esc(q.Text)))));
        foreach (var (_, r) in rows)
            sb.AppendLine(string.Join(",", (s.Anonymous ? Array.Empty<string>() : [Esc(r.UserId is { } u ? names.GetValueOrDefault(u, "") : "")]).Concat(qs.Select(q => Esc(Cell(r, q))))));
        return sb.ToString();
    }

    private static string Cell(SurveyResponse r, SurveyQuestion q)
    {
        var a = r.Answers.FirstOrDefault(x => x.QuestionId == q.Id);
        return a is null ? "" : a.Rating?.ToString() ?? a.Choice ?? a.Text ?? "";
    }
}
