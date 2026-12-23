using Lms.Infrastructure.Context;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Engagement.Application;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Infrastructure.Persistence;

/// <summary>Dữ liệu mẫu "Công ty Demo" (mã doanh nghiệp: demo) — đi qua đúng các service nghiệp vụ như người dùng thật.</summary>
internal static class DemoSeeder
{
    public static async Task SeedAsync(IServiceProvider sp, string password, CancellationToken ct)
    {
        var db = sp.GetRequiredService<LmsDbContext>();
        var ctx = sp.GetRequiredService<RequestContext>();
        var tenant = await sp.GetRequiredService<TenantService>().CreateAsync("demo", "Công ty Cổ phần Demo", "admin@demo.vn", "Nguyễn Quản Trị", password, null, ct);
        ctx.SetTenant(tenant.Id);
        tenant.SsoEmailDomains = "demo.vn";
        await db.SaveChangesAsync(ct);

        // ---- Tổ chức ----
        var org = sp.GetRequiredService<OrgService>();
        var bgd = await org.SaveDepartmentAsync(null, "BGD", "Ban Giám đốc", null, null, true, 1, ct);
        var hr = await org.SaveDepartmentAsync(null, "HR", "Phòng Nhân sự", bgd.Id, null, true, 2, ct);
        var it = await org.SaveDepartmentAsync(null, "IT", "Phòng Công nghệ", bgd.Id, null, true, 3, ct);
        var dev = await org.SaveDepartmentAsync(null, "IT-DEV", "Nhóm Phát triển", it.Id, null, true, 4, ct);
        var sales = await org.SaveDepartmentAsync(null, "SALES", "Phòng Kinh doanh", bgd.Id, null, true, 5, ct);
        foreach (var (code, name) in new[] { ("GD", "Giám đốc"), ("TP", "Trưởng phòng"), ("CV", "Chuyên viên"), ("NV", "Nhân viên") })
            await org.SaveJobTitleAsync(null, code, name, true, ct);
        var jobs = await db.Set<JobTitle>().ToDictionaryAsync(j => j.Code, j => j.Id, ct);
        var roles = await db.Set<Role>().ToDictionaryAsync(r => r.Name, r => r.Id, ct);

        var users = sp.GetRequiredService<UserService>();
        async Task<Guid> U(string name, string email, string emp, Guid dept, string job, string role, Guid? manager = null) =>
            (await users.CreateAsync(new UserInput
            {
                FullName = name, Email = email, EmployeeCode = emp, DepartmentId = dept, JobTitleId = jobs[job], ManagerId = manager,
                RoleIds = [roles[role]], Password = password, HireDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-6)),
            }, ct)).User.Id;
        var hrLead = await U("Trần Thị Đào Tạo", "hr@demo.vn", "NV001", hr.Id, "TP", DefaultRoles.TrainingManager);
        var teacher = await U("Lê Văn Giảng", "giangvien@demo.vn", "NV002", hr.Id, "CV", DefaultRoles.Instructor);
        var itLead = await U("Phạm Minh Quản", "truongphong.it@demo.vn", "NV003", it.Id, "TP", DefaultRoles.DepartmentManager);
        var learners = new List<Guid>
        {
            await U("Hoàng Văn An", "an@demo.vn", "NV010", dev.Id, "NV", DefaultRoles.Learner, itLead),
            await U("Vũ Thị Bình", "binh@demo.vn", "NV011", dev.Id, "NV", DefaultRoles.Learner, itLead),
            await U("Đặng Quốc Cường", "cuong@demo.vn", "NV012", it.Id, "CV", DefaultRoles.Learner, itLead),
            await U("Bùi Thu Dung", "dung@demo.vn", "NV013", sales.Id, "NV", DefaultRoles.Learner),
            await U("Ngô Thanh Em", "em@demo.vn", "NV014", sales.Id, "NV", DefaultRoles.Learner),
        };
        it.ManagerId = itLead;
        hr.ManagerId = hrLead;
        await db.SaveChangesAsync(ct);

        // ---- Ngân hàng câu hỏi & đề thi ----
        var banks = sp.GetRequiredService<QuestionBankService>();
        var bank = await banks.SaveAsync(null, "An toàn thông tin", "Câu hỏi cho khoá AT-01", ct);
        var qIds = new List<Guid>();
        async Task Q(QuestionType type, string text, params (string, bool)[] options) =>
            qIds.Add((await banks.SaveQuestionAsync(bank.Id, null, new QuestionInput
            {
                Type = type, Text = text, Points = 1, Options = options.Select(o => new OptionInput { Text = o.Item1, IsCorrect = o.Item2 }).ToList(),
                Explanation = "Xem lại bài 1 và bài 2 của khoá học.",
            }, ct)).Id);
        await Q(QuestionType.SingleChoice, "Khi nhận email lạ yêu cầu đăng nhập để \"xác minh tài khoản\", bạn nên làm gì?",
            ("Bấm vào link và đăng nhập ngay", false), ("Báo cho bộ phận CNTT và không bấm link", true), ("Chuyển tiếp cho đồng nghiệp", false));
        await Q(QuestionType.MultipleChoice, "Mật khẩu mạnh cần có những yếu tố nào?",
            ("Tối thiểu 12 ký tự", true), ("Có chữ hoa, chữ thường, số và ký tự đặc biệt", true), ("Dùng ngày sinh cho dễ nhớ", false), ("Không dùng lại ở nhiều hệ thống", true));
        await Q(QuestionType.TrueFalse, "Được phép dùng chung tài khoản công ty với đồng nghiệp khi bận.", ("Đúng", false), ("Sai", true));
        await Q(QuestionType.SingleChoice, "Rời khỏi chỗ ngồi 5 phút, bạn nên:",
            ("Để máy tính mở", false), ("Khoá màn hình (Windows + L)", true), ("Tắt màn hình", false));
        await Q(QuestionType.FillBlank, "Viết tắt của xác thực hai yếu tố trong tiếng Anh là gì?", ("2FA", true), ("MFA", true));
        await Q(QuestionType.TrueFalse, "USB lạ nhặt được có thể chứa mã độc.", ("Đúng", true), ("Sai", false));

        var exams = sp.GetRequiredService<ExamAdminService>();
        var exam = await exams.SaveAsync(null, new ExamInput
        {
            Title = "Kiểm tra An toàn thông tin", Description = "6 câu, đạt từ 70%.", TimeLimitMinutes = 15, PassScorePercent = 70, MaxAttempts = 3,
        }, ct);
        await exams.AddQuestionsAsync(exam.Id, qIds, ct);
        await exams.SetStatusAsync(exam.Id, ExamStatus.Published, ct);

        // ---- Khoá học ----
        var courses = sp.GetRequiredService<CourseAdminService>();
        await courses.SaveCategoryAsync(null, "Tuân thủ & An toàn", "Đào tạo bắt buộc", null, 1, ct);
        await courses.SaveCategoryAsync(null, "Hội nhập", null, null, 2, ct);
        await courses.SaveCategoryAsync(null, "Kỹ năng mềm", null, null, 3, ct);
        var cats = await db.Set<Category>().ToDictionaryAsync(c => c.Name, c => c.Id, ct);

        var security = await courses.SaveAsync(null, new CourseInput
        {
            Code = "AT-01", Title = "An toàn thông tin cho nhân viên", CategoryId = cats["Tuân thủ & An toàn"], EstimatedMinutes = 45,
            Summary = "Nhận diện lừa đảo qua email, mật khẩu an toàn, bảo vệ dữ liệu công ty.", Visibility = CourseVisibility.AssignedOnly,
            SelfEnrollAllowed = false, SequentialLessons = true, CertificateValidityMonths = 12, Tags = "bắt buộc, bảo mật",
            Description = "Khoá học bắt buộc hằng năm cho toàn bộ nhân viên.\nHoàn thành bài kiểm tra cuối khoá với điểm tối thiểu 70% để nhận chứng chỉ (hiệu lực 12 tháng).",
        }, ct);
        var s1 = (await courses.GetAsync(security.Id, ct)).Sections[0];
        await courses.SaveSectionAsync(security.Id, s1.Id, "Nhận thức cơ bản", ct);
        await courses.SaveLessonAsync(security.Id, null, new LessonInput
        {
            SectionId = s1.Id, Title = "Vì sao an toàn thông tin quan trọng?", Type = LessonType.Text, DurationMinutes = 10,
            Body = "Mỗi năm, phần lớn sự cố rò rỉ dữ liệu bắt đầu từ một email lừa đảo.\n\n1. Không bấm link lạ, kiểm tra kỹ địa chỉ người gửi.\n2. Dùng mật khẩu mạnh, bật xác thực hai yếu tố (2FA).\n3. Khoá màn hình khi rời chỗ.\n4. Không cắm USB không rõ nguồn gốc.\n5. Báo ngay cho CNTT khi nghi ngờ sự cố.",
        }, ct);
        await courses.SaveLessonAsync(security.Id, null, new LessonInput
        {
            SectionId = s1.Id, Title = "Video: Nhận diện email lừa đảo", Type = LessonType.Video, DurationMinutes = 5, MinWatchPercent = 80,
            MediaUrl = "https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4",
        }, ct);
        await courses.SaveSectionAsync(security.Id, null, "Kiểm tra cuối khoá", ct);
        var s2 = (await courses.GetAsync(security.Id, ct)).Sections[1];
        await courses.SaveLessonAsync(security.Id, null, new LessonInput { SectionId = s2.Id, Title = "Bài kiểm tra An toàn thông tin", Type = LessonType.Exam, DurationMinutes = 15, ExamId = exam.Id }, ct);
        await courses.PublishAsync(security.Id, ct);

        var onboarding = await courses.SaveAsync(null, new CourseInput
        {
            Code = "HN-01", Title = "Hội nhập nhân viên mới", CategoryId = cats["Hội nhập"], EstimatedMinutes = 30,
            Summary = "Văn hoá, nội quy, phúc lợi và các hệ thống nội bộ.", CertificateEnabled = true,
        }, ct);
        var h1 = (await courses.GetAsync(onboarding.Id, ct)).Sections[0];
        await courses.SaveSectionAsync(onboarding.Id, h1.Id, "Chào mừng bạn", ct);
        foreach (var (title, body) in new[]
                 {
                     ("Giới thiệu công ty", "Tầm nhìn, sứ mệnh và giá trị cốt lõi của công ty.\nSơ đồ tổ chức và các phòng ban."),
                     ("Nội quy lao động", "Giờ làm việc 8:30–17:30, nghỉ trưa 12:00–13:00.\nChấm công bằng ứng dụng, đăng ký nghỉ phép trước 3 ngày."),
                     ("Chế độ phúc lợi", "Bảo hiểm sức khoẻ, khám sức khoẻ định kỳ, 12 ngày phép năm, thưởng tháng 13."),
                 })
            await courses.SaveLessonAsync(onboarding.Id, null, new LessonInput { SectionId = h1.Id, Title = title, Type = LessonType.Text, Body = body, DurationMinutes = 8 }, ct);
        await courses.SaveLessonAsync(onboarding.Id, null, new LessonInput
        {
            SectionId = h1.Id, Title = "Sổ tay nhân viên (liên kết)", Type = LessonType.ExternalLink, ExternalUrl = "https://example.com/so-tay-nhan-vien", DurationMinutes = 5, IsRequired = false,
        }, ct);
        await courses.PublishAsync(onboarding.Id, ct);

        var soft = await courses.SaveAsync(null, new CourseInput
        {
            Code = "KN-01", Title = "Kỹ năng giao tiếp hiệu quả nơi công sở", CategoryId = cats["Kỹ năng mềm"], EstimatedMinutes = 40,
            Summary = "Lắng nghe chủ động, phản hồi tích cực, viết email chuyên nghiệp.", Level = CourseLevel.Intermediate,
        }, ct);
        var k1 = (await courses.GetAsync(soft.Id, ct)).Sections[0];
        foreach (var t in new[] { "Lắng nghe chủ động", "Phản hồi tích cực", "Viết email chuyên nghiệp" })
            await courses.SaveLessonAsync(soft.Id, null, new LessonInput { SectionId = k1.Id, Title = t, Type = LessonType.Text, Body = $"Nội dung bài \"{t}\".", DurationMinutes = 12 }, ct);
        await courses.PublishAsync(soft.Id, ct);

        // ---- Lộ trình ----
        var paths = sp.GetRequiredService<LearningPathService>();
        var path = await paths.SaveAsync(null, "Lộ trình hội nhập 30 ngày", "Dành cho nhân viên mới trong tháng đầu tiên.", true, true, CourseVisibility.Catalog, PathStatus.Draft, ct);
        await paths.AddCourseAsync(path.Id, onboarding.Id, true, ct);
        await paths.AddCourseAsync(path.Id, security.Id, true, ct);
        await paths.SaveAsync(path.Id, path.Title, path.Description, true, true, CourseVisibility.Catalog, PathStatus.Published, ct);

        // ---- Tương tác & cấu hình ----
        foreach (var b in GamificationService.DefaultBadges()) db.Add(b);
        await db.SaveChangesAsync(ct);
        await sp.GetRequiredService<ITenantSettings>().SetAsync(SettingKeys.CertificateSignerName, "Trần Thị Đào Tạo", ct);

        // ---- Giao đào tạo bắt buộc ----
        var assignments = sp.GetRequiredService<AssignmentService>();
        var a = await assignments.SaveAsync(null, new AssignmentInput
        {
            Title = "An toàn thông tin bắt buộc 2026", TargetType = AssignmentTargetType.Course, CourseId = security.Id, DueMode = DueMode.DaysAfterAssigned,
            DueDays = 30, RecurrenceMonths = 12, Audiences = [new AudienceRule(AudienceKind.AllUsers, null, true)],
        }, ct);
        await assignments.SyncAsync(a.Id, ct);
        var b2 = await assignments.SaveAsync(null, new AssignmentInput
        {
            Title = "Hội nhập Phòng Công nghệ", TargetType = AssignmentTargetType.LearningPath, LearningPathId = path.Id, DueMode = DueMode.DaysAfterAssigned,
            DueDays = 30, Audiences = [new AudienceRule(AudienceKind.Department, it.Id, true)],
        }, ct);
        await assignments.SyncAsync(b2.Id, ct);

        // ---- Một số tiến độ mẫu ----
        var enroll = sp.GetRequiredService<EnrollmentService>();
        var progress = sp.GetRequiredService<ProgressService>();
        var softLessons = (await courses.GetAsync(soft.Id, ct)).Lessons;
        await enroll.EnrollSelfAsync(learners[3], soft.Id, ct);
        foreach (var l in softLessons) await progress.MarkCompleteAsync(learners[3], l.Id, ct);
        await enroll.EnrollSelfAsync(learners[4], soft.Id, ct);
        await progress.MarkCompleteAsync(learners[4], softLessons[0].Id, ct);

        // ---- Lượt thi mẫu: An đạt, Bình trượt (để báo cáo kết quả thi có dữ liệu) ----
        var attempts = sp.GetRequiredService<AttemptService>();
        await TakeExamAsync(db, attempts, progress, learners[0], exam.Id, correct: true, ct);
        await TakeExamAsync(db, attempts, progress, learners[1], exam.Id, correct: false, ct);

        await sp.GetRequiredService<SessionService>().SaveAsync(null, new SessionInput
        {
            Title = "Hỏi đáp An toàn thông tin (trực tuyến)", CourseId = security.Id, Provider = SessionProvider.Manual,
            StartAtUtc = DateTime.UtcNow.Date.AddDays(7).AddHours(2), DurationMinutes = 60, JoinUrl = "https://example.com/meeting/demo", InstructorId = teacher,
        }, ct);
    }

    /// <summary>
    /// Bổ sung mẫu mới cho doanh nghiệp demo đã tạo từ phiên bản cũ (SeedAsync chỉ chạy khi database trống). Mỗi phần chỉ thêm khi còn thiếu,
    /// nên chạy lại mỗi lần khởi động là an toàn. Trả về danh sách phần đã thêm.
    /// </summary>
    public static async Task<List<string>> TopUpAsync(IServiceProvider sp, CancellationToken ct)
    {
        var added = new List<string>();
        var db = sp.GetRequiredService<LmsDbContext>();
        var tenant = await db.Set<Tenant>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Code == "demo", ct);
        if (tenant is null) return added;
        sp.GetRequiredService<RequestContext>().SetTenant(tenant.Id);
        var users = await db.Set<User>().AsNoTracking().Where(u => u.Email == "an@demo.vn" || u.Email == "binh@demo.vn").ToDictionaryAsync(u => u.Email, u => u.Id, ct);
        var exam = await db.Set<Exam>().AsNoTracking().FirstOrDefaultAsync(e => e.Title == "Kiểm tra An toàn thông tin" && e.Status == ExamStatus.Published, ct);

        // Lượt thi mẫu (báo cáo kết quả thi): chỉ khi doanh nghiệp demo chưa có lượt thi nào
        if (exam is not null && users.Count == 2 && !await db.Set<ExamAttempt>().AnyAsync(ct))
        {
            var attempts = sp.GetRequiredService<AttemptService>();
            var progress = sp.GetRequiredService<ProgressService>();
            await TakeExamAsync(db, attempts, progress, users["an@demo.vn"], exam.Id, correct: true, ct);
            await TakeExamAsync(db, attempts, progress, users["binh@demo.vn"], exam.Id, correct: false, ct);
            added.Add("lượt thi mẫu");
        }
        return added;
    }

    /// <summary>Làm bài thi qua đúng service như học viên: chọn toàn đáp án đúng hoặc toàn đáp án sai rồi nộp.</summary>
    private static async Task TakeExamAsync(LmsDbContext db, AttemptService attempts, ProgressService progress, Guid userId, Guid examId, bool correct, CancellationToken ct)
    {
        // Khoá học theo thứ tự: học xong các bài trước bài thi (như học viên thật) rồi mới thi được
        var examLesson = await db.Set<Lesson>().AsNoTracking().FirstAsync(l => l.ExamId == examId, ct);
        foreach (var l in await db.Set<Lesson>().AsNoTracking().Where(l => l.CourseId == examLesson.CourseId && l.Type != LessonType.Exam).ToListAsync(ct))
            await progress.CompleteByIdAsync(userId, l.Id, ct);
        var attempt = await attempts.StartAsync(userId, examId, false, ct);
        var view = await attempts.GetTakeViewAsync(userId, attempt.Id, ct);
        var questionIds = attempt.Questions.ToDictionary(q => q.Id, q => q.QuestionId);
        foreach (var q in view.Questions)
        {
            var options = await db.Set<QuestionOption>().AsNoTracking().Where(o => o.QuestionId == questionIds[q.AttemptQuestionId]).ToListAsync(ct);
            if (q.Type == QuestionType.FillBlank)
            {
                var text = correct ? options.First(o => o.IsCorrect).Text : "Không biết";
                await attempts.SaveAnswerAsync(userId, attempt.Id, q.AttemptQuestionId, [], text, ct);
                continue;
            }
            var pick = options.Where(o => o.IsCorrect == correct).Select(o => o.Id).ToList();
            if (q.Type != QuestionType.MultipleChoice) pick = pick.Take(1).ToList();
            await attempts.SaveAnswerAsync(userId, attempt.Id, q.AttemptQuestionId, pick, null, ct);
        }
        await attempts.SubmitAsync(userId, attempt.Id, ct);
    }
}
