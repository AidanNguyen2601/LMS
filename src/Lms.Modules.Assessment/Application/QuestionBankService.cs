using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

public sealed record BankListItem(Guid Id, string Name, string? Description, int QuestionCount);

public sealed class QuestionInput
{
    public QuestionType Type { get; set; } = QuestionType.SingleChoice;
    public string Text { get; set; } = "";
    public string? Explanation { get; set; }
    public Difficulty Difficulty { get; set; } = Difficulty.Medium;
    public decimal Points { get; set; } = 1;
    public string? Tags { get; set; }
    public bool IsActive { get; set; } = true;
    public List<OptionInput> Options { get; set; } = [];
}

public sealed class OptionInput
{
    public string Text { get; set; } = "";
    public bool IsCorrect { get; set; }
}

public sealed class QuestionBankService(DbContext db)
{
    public Task<List<BankListItem>> ListAsync(CancellationToken ct = default) =>
        db.Set<QuestionBank>().AsNoTracking().OrderBy(b => b.Name)
            .Select(b => new BankListItem(b.Id, b.Name, b.Description, db.Set<Question>().Count(q => q.BankId == b.Id && q.IsActive)))
            .ToListAsync(ct);

    public async Task<QuestionBank> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<QuestionBank>().FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("ngân hàng câu hỏi");

    public async Task<QuestionBank> SaveAsync(Guid? id, string name, string? description, CancellationToken ct = default)
    {
        new Guard().NotEmpty(name, "Name", "Tên ngân hàng").MaxLength(name, 200, "Name", "Tên ngân hàng").ThrowIfInvalid();
        var bank = id is { } e ? await GetAsync(e, ct) : new QuestionBank();
        bank.Name = name.Trim(); bank.Description = description;
        if (id is null) db.Add(bank);
        await db.SaveChangesAsync(ct);
        return bank;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Question>().AnyAsync(q => q.BankId == id, ct)) throw new ValidationException("Ngân hàng còn câu hỏi.");
        if (await db.Set<ExamRandomRule>().AnyAsync(r => r.BankId == id, ct)) throw new ValidationException("Ngân hàng đang được dùng trong đề thi.");
        db.Remove(await GetAsync(id, ct));
        await db.SaveChangesAsync(ct);
    }

    public Task<List<Question>> QuestionsAsync(Guid bankId, string? q, Difficulty? difficulty, CancellationToken ct = default)
    {
        var query = db.Set<Question>().AsNoTracking().Include(x => x.Options).Where(x => x.BankId == bankId);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => EF.Functions.ILike(x.Text, $"%{q.Trim()}%"));
        if (difficulty is { } d) query = query.Where(x => x.Difficulty == d);
        return query.OrderBy(x => x.CreatedAt).ToListAsync(ct);
    }

    public async Task<Question> GetQuestionAsync(Guid id, CancellationToken ct = default)
    {
        var q = await db.Set<Question>().Include(x => x.Options).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("câu hỏi");
        q.Options = q.Options.OrderBy(o => o.SortOrder).ToList();
        return q;
    }

    public static void Validate(QuestionInput input)
    {
        var opts = input.Options.Where(o => !string.IsNullOrWhiteSpace(o.Text)).ToList();
        var correct = opts.Count(o => o.IsCorrect);
        new Guard()
            .NotEmpty(input.Text, nameof(input.Text), "Nội dung câu hỏi")
            .Require(input.Points > 0, nameof(input.Points), "Điểm phải lớn hơn 0.")
            .Require(input.Type is not (QuestionType.SingleChoice or QuestionType.TrueFalse) || (opts.Count >= 2 && correct == 1), "Options", "Câu một đáp án / đúng-sai cần ít nhất 2 phương án và đúng 1 đáp án đúng.")
            .Require(input.Type != QuestionType.MultipleChoice || (opts.Count >= 2 && correct >= 1), "Options", "Câu nhiều đáp án cần ít nhất 2 phương án và ít nhất 1 đáp án đúng.")
            .Require(input.Type != QuestionType.FillBlank || opts.Count >= 1, "Options", "Câu điền khuyết cần ít nhất một đáp án được chấp nhận.")
            .ThrowIfInvalid();
    }

    public async Task<Question> SaveQuestionAsync(Guid bankId, Guid? id, QuestionInput input, CancellationToken ct = default)
    {
        if (input.Type == QuestionType.TrueFalse && input.Options.Count == 0)
            input.Options = [new() { Text = "Đúng", IsCorrect = true }, new() { Text = "Sai" }];
        if (input.Type == QuestionType.FillBlank) input.Options.ForEach(o => o.IsCorrect = true);
        if (input.Type == QuestionType.Essay) input.Options.Clear();
        Validate(input);
        await GetAsync(bankId, ct);
        var q = id is { } e ? await GetQuestionAsync(e, ct) : new Question { BankId = bankId };
        if (id is not null && await db.Set<AttemptQuestion>().AnyAsync(a => a.QuestionId == q.Id, ct) && q.Type != input.Type)
            throw new ValidationException("Câu hỏi đã được dùng trong bài thi, không đổi được loại câu hỏi. Hãy tạo câu mới.");
        q.Type = input.Type; q.Text = input.Text.Trim(); q.Explanation = input.Explanation; q.Difficulty = input.Difficulty;
        q.Points = input.Points; q.Tags = input.Tags; q.IsActive = input.IsActive;
        var opts = input.Options.Where(o => !string.IsNullOrWhiteSpace(o.Text)).ToList();
        // Giữ Id phương án cũ theo vị trí để bài thi đã làm vẫn đối chiếu được
        for (var i = 0; i < opts.Count; i++)
        {
            if (i < q.Options.Count) { q.Options[i].Text = opts[i].Text.Trim(); q.Options[i].IsCorrect = opts[i].IsCorrect; q.Options[i].SortOrder = i; }
            else q.Options.Add(new QuestionOption { QuestionId = q.Id, Text = opts[i].Text.Trim(), IsCorrect = opts[i].IsCorrect, SortOrder = i });
        }
        if (q.Options.Count > opts.Count) q.Options.RemoveRange(opts.Count, q.Options.Count - opts.Count);
        if (id is null) db.Add(q);
        await db.SaveChangesAsync(ct);
        return q;
    }

    public async Task DeleteQuestionAsync(Guid id, CancellationToken ct = default)
    {
        var q = await GetQuestionAsync(id, ct);
        if (await db.Set<AttemptQuestion>().AnyAsync(a => a.QuestionId == id, ct) || await db.Set<ExamQuestion>().AnyAsync(a => a.QuestionId == id, ct))
        {
            q.IsActive = false; // đã dùng → chỉ ngưng sử dụng
        }
        else db.Remove(q);
        await db.SaveChangesAsync(ct);
    }

    public async Task<(int Imported, List<string> Errors)> ImportCsvAsync(Guid bankId, string csv, CancellationToken ct = default)
    {
        await GetAsync(bankId, ct);
        var (questions, errors) = QuestionCsvParser.Parse(csv);
        foreach (var p in questions)
        {
            var q = new Question { BankId = bankId, Type = p.Type, Text = p.Text, Points = p.Points, Difficulty = p.Difficulty, Explanation = p.Explanation };
            q.Options = p.Options.Select((o, i) => new QuestionOption { QuestionId = q.Id, Text = o.Text, IsCorrect = o.IsCorrect, SortOrder = i }).ToList();
            db.Add(q);
        }
        await db.SaveChangesAsync(ct);
        return (questions.Count, errors);
    }
}
