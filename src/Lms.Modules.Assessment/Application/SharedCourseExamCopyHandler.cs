using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

/// <summary>
/// Khoá được tạo từ khoá mẫu dùng chung: sao chép đề thi của doanh nghiệp nền tảng sang doanh nghiệp đích (đang là tenant hiện tại)
/// cùng các ngân hàng câu hỏi liên quan (toàn bộ câu đang dùng — quy tắc lấy ngẫu nhiên cần cả ngân hàng), rồi gắn đề vào bài thi mới.
/// Đọc dữ liệu nguồn bằng IgnoreQueryFilters và luôn lọc theo TenantId nguồn. Chạy lại an toàn: bài đã có đề thì bỏ qua.
/// </summary>
public sealed class SharedCourseExamCopyHandler(DbContext db) : IEventHandler<SharedCourseCopied>
{
    public async Task HandleAsync(SharedCourseCopied e, CancellationToken ct)
    {
        var lessonIds = e.ExamLessons.Select(x => x.NewLessonId).ToList();
        var lessons = await db.Set<Lesson>().Where(l => lessonIds.Contains(l.Id) && l.ExamId == null).ToListAsync(ct);
        if (lessons.Count == 0) return;
        var wanted = e.ExamLessons.Where(x => lessons.Any(l => l.Id == x.NewLessonId)).ToList();
        var examIds = wanted.Select(x => x.SourceExamId).Distinct().ToList();
        var src = db.Set<Exam>().IgnoreQueryFilters().AsNoTracking().Where(x => x.TenantId == e.SourceTenantId);
        var exams = await src.Where(x => examIds.Contains(x.Id)).Include(x => x.Questions).Include(x => x.RandomRules).ToListAsync(ct);
        if (exams.Count == 0) return;

        // Ngân hàng liên quan: của câu cố định + của quy tắc ngẫu nhiên
        var fixedQ = exams.SelectMany(x => x.Questions).Select(q => q.QuestionId).Distinct().ToList();
        var bankIds = (await db.Set<Question>().IgnoreQueryFilters().AsNoTracking().Where(q => q.TenantId == e.SourceTenantId && fixedQ.Contains(q.Id)).Select(q => q.BankId).ToListAsync(ct))
            .Concat(exams.SelectMany(x => x.RandomRules).Select(r => r.BankId)).Distinct().ToList();
        var banks = await db.Set<QuestionBank>().IgnoreQueryFilters().AsNoTracking().Where(b => b.TenantId == e.SourceTenantId && bankIds.Contains(b.Id)).ToListAsync(ct);
        var questions = await db.Set<Question>().IgnoreQueryFilters().AsNoTracking().Where(q => q.TenantId == e.SourceTenantId && bankIds.Contains(q.BankId))
            .Include(q => q.Options).ToListAsync(ct);

        var existingNames = (await db.Set<QuestionBank>().Select(b => b.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bankMap = new Dictionary<Guid, Guid>();
        foreach (var b in banks)
        {
            var name = existingNames.Contains(b.Name) ? $"{b.Name} (khoá mẫu dùng chung)" : b.Name;
            var nb = new QuestionBank { Name = name.Length > 200 ? name[..200] : name, Description = b.Description };
            db.Add(nb);
            bankMap[b.Id] = nb.Id;
        }
        var questionMap = new Dictionary<Guid, Guid>();
        foreach (var q in questions)
        {
            var nq = new Question
            {
                BankId = bankMap[q.BankId], Type = q.Type, Text = q.Text, Explanation = q.Explanation, Difficulty = q.Difficulty, Points = q.Points, Tags = q.Tags, IsActive = q.IsActive,
                Options = q.Options.OrderBy(o => o.SortOrder).Select(o => new QuestionOption { Text = o.Text, IsCorrect = o.IsCorrect, SortOrder = o.SortOrder }).ToList(),
            };
            foreach (var o in nq.Options) o.QuestionId = nq.Id;
            db.Add(nq);
            questionMap[q.Id] = nq.Id;
        }
        var examMap = new Dictionary<Guid, Guid>();
        foreach (var x in exams)
        {
            var ne = new Exam
            {
                Title = x.Title, Description = x.Description, TimeLimitMinutes = x.TimeLimitMinutes, PassScorePercent = x.PassScorePercent, MaxAttempts = x.MaxAttempts,
                ShuffleQuestions = x.ShuffleQuestions, ShuffleOptions = x.ShuffleOptions, PartialCredit = x.PartialCredit, ResultVisibility = x.ResultVisibility,
                ShowCorrectAnswers = x.ShowCorrectAnswers, Status = x.Status, ProctorEnabled = x.ProctorEnabled, RequireFullscreen = x.RequireFullscreen,
                MaxViolations = x.MaxViolations, CameraSnapshots = x.CameraSnapshots,   // thời gian mở/đóng đề là của doanh nghiệp nguồn: không sao chép
            };
            foreach (var q in x.Questions.Where(q => questionMap.ContainsKey(q.QuestionId)).OrderBy(q => q.SortOrder))
                ne.Questions.Add(new ExamQuestion { ExamId = ne.Id, QuestionId = questionMap[q.QuestionId], SortOrder = q.SortOrder, PointsOverride = q.PointsOverride });
            foreach (var r in x.RandomRules.Where(r => bankMap.ContainsKey(r.BankId)))
                ne.RandomRules.Add(new ExamRandomRule { ExamId = ne.Id, BankId = bankMap[r.BankId], Difficulty = r.Difficulty, Count = r.Count });
            db.Add(ne);
            examMap[x.Id] = ne.Id;
        }
        foreach (var w in wanted)
            if (examMap.TryGetValue(w.SourceExamId, out var newExam)) lessons.First(l => l.Id == w.NewLessonId).ExamId = newExam;
        await db.SaveChangesAsync(ct);
    }
}
