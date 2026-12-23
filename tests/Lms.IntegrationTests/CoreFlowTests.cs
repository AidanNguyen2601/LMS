using SurveyQuestionType = Lms.Modules.Engagement.Domain.SurveyQuestionType;
using SurveyResponse = Lms.Modules.Engagement.Domain.SurveyResponse;
using SurveyParticipation = Lms.Modules.Engagement.Domain.SurveyParticipation;
using Survey = Lms.Modules.Engagement.Domain.Survey;
using Lms.SharedKernel.Security;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.IntegrationTests;

[Collection(DbCollection.Name)]
public class TenantIsolationTests(LmsFixture f)
{
    [Fact]
    public async Task NewTenant_SeesOnlyItsOwnData()
    {
        Guid otherId;
        await using (var s = f.Scope())
        {
            var tenant = await s.ServiceProvider.GetRequiredService<TenantService>()
                .CreateAsync("it-iso", "Công ty Kiểm thử", "admin@iso.vn", "Quản trị ISO", "Iso@2026x", null);
            otherId = tenant.Id;
        }

        await using (var s = f.Scope(otherId))
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            Assert.Equal(["admin@iso.vn"], await db.Set<User>().Select(u => u.Email).ToListAsync());
            Assert.Equal(0, await db.Set<Course>().CountAsync());
            Assert.True(await db.Set<User>().IgnoreQueryFilters().CountAsync() > 1); // dữ liệu demo vẫn còn, chỉ bị lọc
        }

        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            Assert.DoesNotContain("admin@iso.vn", await db.Set<User>().Select(u => u.Email).ToListAsync());
            Assert.Equal(3, await db.Set<Course>().CountAsync());
        }
    }

    [Fact]
    public async Task Insert_GetsCurrentTenantAutomatically()
    {
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var jt = new JobTitle { Code = "IT-AUTO", Name = "Kiểm thử gán tenant" };
        db.Add(jt);
        await db.SaveChangesAsync();
        Assert.Equal(f.DemoTenantId, jt.TenantId);
    }
}

[Collection(DbCollection.Name)]
public class AuthTests(LmsFixture f)
{
    [Fact]
    public async Task FiveWrongPasswords_LockAccount_EvenForCorrectPassword()
    {
        await using var s = f.Scope();
        var auth = s.ServiceProvider.GetRequiredService<AuthService>();
        var tenant = (await auth.FindTenantByCodeAsync("demo"))!;
        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
            Assert.False((await auth.PasswordSignInAsync(tenant, "em@demo.vn", "SaiMatKhau1")).Success);
        var result = await auth.PasswordSignInAsync(tenant, "em@demo.vn", LmsFixture.DemoPassword);
        Assert.False(result.Success);
        Assert.Contains("tạm khoá", result.Error);
    }

    [Fact]
    public async Task PasswordReset_WorksOnce_AndUnlocks()
    {
        Guid tenantId, userId; string stamp;
        await using (var s = f.Scope())
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            var tenant = (await auth.FindTenantByCodeAsync("demo"))!;
            Assert.Null(await auth.FindUserForPasswordResetAsync(tenant, "khongtontai@demo.vn"));
            var user = (await auth.FindUserForPasswordResetAsync(tenant, "BINH@demo.vn"))!;
            (tenantId, userId, stamp) = (user.TenantId, user.Id, user.SecurityStamp);
            await auth.ResetPasswordAsync(tenantId, userId, stamp, "MoiMoi@2026");
            Assert.True((await auth.PasswordSignInAsync(tenant, "binh@demo.vn", "MoiMoi@2026")).Success);
        }
        await using (var s = f.Scope())
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            // Link cũ (stamp cũ) không dùng lại được
            await Assert.ThrowsAsync<ValidationException>(() => auth.ResetPasswordAsync(tenantId, userId, stamp, "KhacNua@2026"));
            // Mật khẩu yếu bị từ chối
            var fresh = await f.DemoUserAsync("binh@demo.vn");
            await Assert.ThrowsAsync<ValidationException>(() => auth.ResetPasswordAsync(tenantId, userId, fresh.SecurityStamp, "yeu"));
            // Trả lại mật khẩu demo
            await auth.ResetPasswordAsync(tenantId, userId, fresh.SecurityStamp, LmsFixture.DemoPassword);
        }
    }
}

[Collection(DbCollection.Name)]
public class CertificateTests(LmsFixture f)
{
    [Fact]
    public async Task Revoke_ShowsOnPublicVerify_AndRestore()
    {
        var user = await f.DemoUserAsync("an@demo.vn");
        string code; Guid id;
        await using (var s = f.Scope())
        {
            var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
            var cert = await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "Chứng chỉ kiểm thử", 90, null);
            (code, id) = (cert.Code, cert.Id);
            await Assert.ThrowsAsync<ValidationException>(() => certs.RevokeAsync(id, "  "));
            await certs.RevokeAsync(id, "Cấp nhầm");
        }
        await using (var s = f.Scope(Guid.Empty)) // trang tra cứu công khai: chưa đăng nhập, không có tenant
        {
            var result = await s.ServiceProvider.GetRequiredService<CertificateService>().VerifyAsync(code.ToLowerInvariant());
            Assert.NotNull(result);
            Assert.True(result!.Value.Cert.Revoked);
            Assert.Equal("Cấp nhầm", result.Value.Cert.RevokedReason);
        }
        await using (var s = f.Scope())
        {
            var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
            await certs.RestoreAsync(id);
            var page = await certs.SearchAsync(code, revoked: false, 1);
            Assert.Single(page.Items);
            var notes = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lms.Modules.Engagement.Domain.Notification>()
                .Where(n => n.UserId == user.Id).Select(n => n.Title).ToListAsync();
            Assert.Contains("Chứng chỉ đã bị thu hồi", notes);
        }
    }
}

[Collection(DbCollection.Name)]
public class AssignmentTests(LmsFixture f)
{
    [Fact]
    public async Task Sync_IsIdempotent_AndComplianceCountsTargets()
    {
        await using var s = f.Scope();
        var assignments = s.ServiceProvider.GetRequiredService<AssignmentService>();
        var a = (await assignments.ListAsync()).First(x => x.Title == "An toàn thông tin bắt buộc 2026");
        Assert.True(a.Assigned > 0);
        var again = await assignments.SyncAsync(a.Id);
        Assert.Equal(0, again.Added);

        var report = await s.ServiceProvider.GetRequiredService<ComplianceReportService>().BuildAsync(new ComplianceFilter(a.Id, null));
        Assert.Equal(a.Assigned, report.Totals.Total - report.Totals.Exempt);
        Assert.All(report.Rows, r => Assert.Equal("An toàn thông tin bắt buộc 2026", r.AssignmentTitle));
    }
}

[Collection(DbCollection.Name)]
public class HistoryReportTests(LmsFixture f)
{
    [Fact]
    public async Task CurrentPeriod_MatchesLiveComplianceReport()
    {
        await using var s = f.Scope();
        var reports = s.ServiceProvider.GetRequiredService<ComplianceReportService>();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var history = await reports.HistoryAsync(new ComplianceFilter(null, null), PeriodKind.Month, 12, tz);
        Assert.Equal(12, history.Count);
        var live = await reports.BuildAsync(new ComplianceFilter(null, null));
        var current = history[^1];
        Assert.Equal(live.Totals.Total, current.Total);
        Assert.Equal(live.Totals.Overdue, current.Overdue);
        Assert.Equal(live.Totals.Rate, current.Rate);
        Assert.Equal(0, history[0].Total); // 11 tháng trước chưa có lượt giao nào (dữ liệu demo vừa tạo)
    }
}

[Collection(DbCollection.Name)]
public class SequentialPathTests(LmsFixture f)
{
    [Fact]
    public async Task PathOnlyCourse_LockedUntilPreviousDone_DirectEnrollmentUnlocks()
    {
        var user = await f.DemoUserAsync("em@demo.vn");
        Guid first, second, pathId;
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            first = await db.Set<Course>().Where(c => c.Code == "KN-01").Select(c => c.Id).SingleAsync();
            second = await db.Set<Course>().Where(c => c.Code == "HN-01").Select(c => c.Id).SingleAsync();
            var paths = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.LearningPathService>();
            var p = await paths.SaveAsync(null, "Lộ trình kiểm thử tuần tự", null, true, false, CourseVisibility.Catalog, PathStatus.Draft);
            await paths.AddCourseAsync(p.Id, first, true);
            await paths.AddCourseAsync(p.Id, second, true);
            await paths.SaveAsync(p.Id, p.Title, null, true, false, CourseVisibility.Catalog, PathStatus.Published);
            pathId = p.Id;
            // Xoá ghi danh có sẵn (nếu dữ liệu demo đã giao) để kiểm thử trường hợp "chỉ qua lộ trình"
            db.RemoveRange(db.Set<Enrollment>().Where(e => e.UserId == user.Id && (e.CourseId == first || e.CourseId == second) && e.Status == EnrollmentStatus.NotStarted));
            await db.SaveChangesAsync();
            await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.EnrollmentService>().EnrollPathAsync(user.Id, pathId, EnrollmentSource.Self, null);
        }

        await using (var s = f.Scope())
        {
            var learner = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.LearnerService>();
            Assert.Null(await learner.PathLockAsync(user.Id, first));
            Assert.Contains("Kỹ năng giao tiếp", await learner.PathLockAsync(user.Id, second));
            Assert.Equal([second], await learner.PathLocksAsync(user.Id, pathId));
            var lessonId = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().Where(l => l.CourseId == second && !l.IsPreview).Select(l => l.Id).FirstAsync();
            var ex = await Assert.ThrowsAsync<ForbiddenException>(() =>
                s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.ProgressService>().OpenLessonAsync(user.Id, second, lessonId, false));
            Assert.Contains("lộ trình tuần tự", ex.Message);
        }

        // Hoàn thành khoá trước → mở khoá
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var e = await db.Set<Enrollment>().SingleAsync(x => x.UserId == user.Id && x.CourseId == first);
            e.Status = EnrollmentStatus.Completed;
            await db.SaveChangesAsync();
            Assert.Null(await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.LearnerService>().PathLockAsync(user.Id, second));
            e.Status = EnrollmentStatus.NotStarted; // trả lại để kiểm tra ghi danh trực tiếp
            await db.SaveChangesAsync();
        }

        // Ghi danh trực tiếp (giao/quản trị) → không còn khoá theo lộ trình
        await using (var s = f.Scope())
        {
            await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.EnrollmentService>().EnrollManyAsync(second, [user.Id], EnrollmentSource.Admin, null);
            Assert.Null(await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.LearnerService>().PathLockAsync(user.Id, second));
        }
    }
}

[Collection(DbCollection.Name)]
public class PathRecurrenceTests(LmsFixture f)
{
    [Fact]
    public async Task CompletedPathTarget_RenewsWholePath()
    {
        Guid targetId, pathEnrollmentId;
        DateTime completedAt;
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var a = await db.Set<Lms.Modules.Training.Domain.TrainingAssignment>().SingleAsync(x => x.Title == "Hội nhập Phòng Công nghệ");
            a.RecurrenceMonths = 12;
            var t = await db.Set<Lms.Modules.Training.Domain.AssignmentTarget>().Where(x => x.AssignmentId == a.Id).OrderBy(x => x.Id).FirstAsync();
            completedAt = DateTime.UtcNow.AddMonths(-12).AddDays(10); // trong cửa sổ 30 ngày trước hạn đào tạo lại
            t.Status = Lms.Modules.Training.Domain.TargetStatus.Completed;
            t.CompletedAt = completedAt;
            var pe = await db.Set<PathEnrollment>().SingleAsync(x => x.Id == t.PathEnrollmentId);
            pe.Status = EnrollmentStatus.Completed; pe.CompletedAt = completedAt; pe.ProgressPercent = 100;
            var courseIds = await db.Set<LearningPathItem>().Where(i => i.PathId == pe.PathId).Select(i => i.CourseId).ToListAsync();
            foreach (var e in await db.Set<Enrollment>().Where(e => e.UserId == t.UserId && courseIds.Contains(e.CourseId)).ToListAsync())
            { e.Status = EnrollmentStatus.Completed; e.CompletedAt = completedAt; e.ProgressPercent = 100; }
            await db.SaveChangesAsync();
            (targetId, pathEnrollmentId) = (t.Id, pe.Id);
        }

        await using (var s = f.Scope())
        {
            var summary = await s.ServiceProvider.GetRequiredService<Lms.Modules.Training.Application.TrainingJobs>().RunAsync(CancellationToken.None);
            Assert.True(summary.Renewed >= 1);
        }

        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var t = await db.Set<Lms.Modules.Training.Domain.AssignmentTarget>().SingleAsync(x => x.Id == targetId);
            Assert.Equal(2, t.Cycle);
            Assert.Equal(Lms.Modules.Training.Domain.TargetStatus.Assigned, t.Status);
            Assert.Equal(RecurrencePolicy.NextDue(completedAt, 12, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")), t.DueAt!.Value, TimeSpan.FromSeconds(1));   // 23:59 giờ VN
            var pe = await db.Set<PathEnrollment>().SingleAsync(x => x.Id == pathEnrollmentId);
            Assert.Equal(EnrollmentStatus.NotStarted, pe.Status);
            var courseIds = await db.Set<LearningPathItem>().Where(i => i.PathId == pe.PathId).Select(i => i.CourseId).ToListAsync();
            var enrollments = await db.Set<Enrollment>().Where(e => e.UserId == t.UserId && courseIds.Contains(e.CourseId)).ToListAsync();
            Assert.All(enrollments, e => { Assert.Equal(EnrollmentStatus.NotStarted, e.Status); Assert.Equal(2, e.Cycle); });
        }
    }
}

[Collection(DbCollection.Name)]
public class RichTextLessonTests(LmsFixture f)
{
    [Fact]
    public async Task SavingLesson_SanitizesHtml()
    {
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var lesson = await db.Set<Lesson>().AsNoTracking().FirstAsync(l => l.Type == LessonType.Text);
        await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.CourseAdminService>().SaveLessonAsync(lesson.CourseId, lesson.Id,
            new Lms.Modules.Learning.Application.LessonInput
            {
                SectionId = lesson.SectionId, Title = lesson.Title, Type = LessonType.Text, DurationMinutes = lesson.DurationMinutes,
                Body = "<h2>Tiêu đề</h2><p onmouseover=\"steal()\">Nội dung <strong>đậm</strong><script>alert(1)</script></p>",
            });
        var saved = await db.Set<Lesson>().AsNoTracking().SingleAsync(l => l.Id == lesson.Id);
        Assert.Equal("<h2>Tiêu đề</h2><p>Nội dung <strong>đậm</strong></p>", saved.Body);
    }
}

[Collection(DbCollection.Name)]
public class TwoFactorTests(LmsFixture f)
{
    [Fact]
    public async Task FullFlow_Enable_Login_RecoveryCode_AdminReset()
    {
        var user = await f.DemoUserAsync("cuong@demo.vn");
        byte[] secret;
        List<string> recovery;
        await using (var s = f.Scope())
        {
            var tf = s.ServiceProvider.GetRequiredService<TwoFactorService>();
            var setup = await tf.BeginSetupAsync(user.Id, "Demo");
            secret = Totp.FromBase32(setup.SecretBase32);
            await Assert.ThrowsAsync<ValidationException>(() => tf.EnableAsync(user.Id, "000000"));
            recovery = await tf.EnableAsync(user.Id, Totp.Code(secret, Totp.StepAt(DateTime.UtcNow)));
            Assert.Equal(10, recovery.Count);
            var stored = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<User>().AsNoTracking().SingleAsync(u => u.Id == user.Id);
            Assert.DoesNotContain(setup.SecretBase32, stored.TwoFactorSecret);       // khoá lưu đã mã hoá
            Assert.DoesNotContain(recovery[0], stored.TwoFactorRecoveryCodes);       // chỉ lưu bản băm
        }

        await using (var s = f.Scope(Guid.Empty)) // đăng nhập: chưa có tenant
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            var tf = s.ServiceProvider.GetRequiredService<TwoFactorService>();
            var tenant = (await auth.FindTenantByCodeAsync("demo"))!;
            var step1 = await auth.PasswordSignInAsync(tenant, "cuong@demo.vn", LmsFixture.DemoPassword);
            Assert.False(step1.Success);
            Assert.True(step1.RequiresTwoFactor);
            Assert.False((await tf.VerifyLoginAsync(user.Id, "999999")).Success);
            // Mã của bước vừa dùng khi bật không được dùng lại → dùng bước kế tiếp (cho phép lệch +1)
            Assert.True((await tf.VerifyLoginAsync(user.Id, Totp.Code(secret, Totp.StepAt(DateTime.UtcNow) + 1))).Success);
            Assert.True((await tf.VerifyLoginAsync(user.Id, recovery[0].ToUpperInvariant())).Success);
            Assert.False((await tf.VerifyLoginAsync(user.Id, recovery[0])).Success); // mã dự phòng chỉ dùng một lần
            Assert.Equal(9, await tf.RecoveryCodesLeftAsync(user.Id));
        }

        await using (var s = f.Scope())
        {
            await s.ServiceProvider.GetRequiredService<TwoFactorService>().AdminResetAsync(user.Id);
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            var result = await auth.PasswordSignInAsync((await auth.FindTenantByCodeAsync("demo"))!, "cuong@demo.vn", LmsFixture.DemoPassword);
            Assert.True(result.Success);
            Assert.False(result.RequiresTwoFactor);
        }
    }

    [Fact]
    public async Task WrongCodes_LockAccount()
    {
        var user = await f.DemoUserAsync("giangvien@demo.vn");
        await using var s = f.Scope();
        var tf = s.ServiceProvider.GetRequiredService<TwoFactorService>();
        var setup = await tf.BeginSetupAsync(user.Id, "Demo");
        await tf.EnableAsync(user.Id, Totp.Code(Totp.FromBase32(setup.SecretBase32), Totp.StepAt(DateTime.UtcNow)));
        for (var i = 0; i < AuthService.MaxFailedAttempts; i++) await tf.VerifyLoginAsync(user.Id, "000000");
        var r = await tf.VerifyLoginAsync(user.Id, "000001");
        Assert.Contains("tạm khoá", r.Error);
    }
}

[Collection(DbCollection.Name)]
public class TrainingPlanTests(LmsFixture f)
{
    [Fact]
    public async Task Workflow_Draft_Submit_Approve_Expense_Reopen_Close()
    {
        await using var s = f.Scope();
        var plans = s.ServiceProvider.GetRequiredService<TrainingPlanService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var assignment = await db.Set<Lms.Modules.Training.Domain.TrainingAssignment>().FirstAsync(a => a.Title == "An toàn thông tin bắt buộc 2026");

        var plan = await plans.SavePlanAsync(null, new PlanInput { Year = 2027, Title = "Kế hoạch đào tạo 2027", BudgetAmount = 100_000_000 });
        await Assert.ThrowsAsync<ValidationException>(() => plans.SubmitAsync(plan.Id)); // chưa có hạng mục
        var item = await plans.SaveItemAsync(plan.Id, null, new PlanItemInput
        {
            Title = "An toàn thông tin", PlannedMonth = 3, TargetLearners = 10, EstimatedCost = 20_000_000, AssignmentId = assignment.Id,
        });
        await Assert.ThrowsAsync<ValidationException>(() => plans.AddExpenseAsync(plan.Id, new ExpenseInput { Description = "x", Amount = 1 })); // chưa duyệt

        await plans.SubmitAsync(plan.Id);
        await Assert.ThrowsAsync<ValidationException>(() => plans.RejectAsync(plan.Id, " ")); // từ chối phải có lý do
        await plans.ApproveAsync(plan.Id, "Đồng ý");

        // Đã duyệt: khoá dự toán, không thêm hạng mục
        await Assert.ThrowsAsync<ValidationException>(() => plans.SaveItemAsync(plan.Id, item.Id, new PlanItemInput
            { Title = item.Title, PlannedMonth = 3, TargetLearners = 10, EstimatedCost = 99 }));
        await Assert.ThrowsAsync<ValidationException>(() => plans.SaveItemAsync(plan.Id, null, new PlanItemInput { Title = "Mới", PlannedMonth = 1 }));
        await plans.SaveItemAsync(plan.Id, item.Id, new PlanItemInput
            { Title = item.Title, PlannedMonth = 3, TargetLearners = 10, EstimatedCost = 20_000_000, AssignmentId = assignment.Id, Status = PlanItemStatus.InProgress });

        await plans.AddExpenseAsync(plan.Id, new ExpenseInput { ItemId = item.Id, SpentOn = new DateOnly(2027, 3, 15), Category = ExpenseCategory.Instructor, Description = "Thù lao giảng viên", Amount = 15_000_000 });
        await plans.AddExpenseAsync(plan.Id, new ExpenseInput { SpentOn = new DateOnly(2027, 7, 1), Category = ExpenseCategory.Platform, Description = "Bản quyền nền tảng", Amount = 7_000_000 });

        var d = await plans.DetailAsync(plan.Id);
        Assert.Equal(22_000_000, d.Summary.Actual);
        Assert.Equal(78_000_000, d.Summary.Remaining);
        Assert.Equal(15_000_000, d.Items.Single().Actual);
        Assert.True(d.Items.Single().Assigned > 0);
        Assert.Equal(7_000_000, d.Summary.UnassignedActual);
        Assert.Contains(plan.Id, (await plans.ListAsync(2027)).Select(p => p.Id));

        await Assert.ThrowsAsync<ValidationException>(() => plans.DeletePlanAsync(plan.Id));
        await plans.ReopenAsync(plan.Id, "Tăng ngân sách");
        await plans.SavePlanAsync(plan.Id, new PlanInput { Year = 2027, Title = plan.Title, BudgetAmount = 120_000_000 });
        await plans.SubmitAsync(plan.Id);
        await plans.ApproveAsync(plan.Id, null);
        await plans.CloseAsync(plan.Id);
        var expenseId = (await plans.DetailAsync(plan.Id)).Expenses.First().Id;
        await Assert.ThrowsAsync<ValidationException>(() => plans.DeleteExpenseAsync(plan.Id, expenseId)); // đã đóng
    }
}

[Collection(DbCollection.Name)]
public class EvaluationTests(LmsFixture f)
{
    [Fact]
    public async Task CourseCompletion_CreatesReaction_ThenBehaviorForManager_AndReport()
    {
        var learner = await f.DemoUserAsync("binh@demo.vn");
        Assert.NotNull(learner.ManagerId);
        Guid courseId, completionId = Guid.NewGuid();
        await using (var s = f.Scope())
        {
            var ev = s.ServiceProvider.GetRequiredService<EvaluationService>();
            await ev.EnsureDefaultFormsAsync();
            var forms = await ev.FormsAsync();
            courseId = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Course>().Where(c => c.Code == "KN-01").Select(c => c.Id).SingleAsync();
            await ev.SaveSettingAsync(courseId, forms.Single(x => x.Level == EvaluationLevel.Reaction).Id, forms.Single(x => x.Level == EvaluationLevel.Behavior).Id, 30, null);
            // Phát sự kiện như khi học viên hoàn thành khoá học
            await s.ServiceProvider.GetRequiredService<Lms.SharedKernel.Events.IEventBus>().PublishAsync(
                new Lms.SharedKernel.Events.CourseCompleted(f.DemoTenantId, learner.Id, courseId, Guid.NewGuid(), completionId, DateTime.UtcNow, 90));
        }

        Guid reactionId;
        await using (var s = f.Scope())
        {
            var ev = s.ServiceProvider.GetRequiredService<EvaluationService>();
            var pending = await ev.PendingForAsync(learner.Id);
            reactionId = pending.Single(p => p.CourseId == courseId && p.Level == EvaluationLevel.Reaction).RequestId;
            Assert.Empty(await ev.PendingForAsync(learner.ManagerId!.Value)); // cấp 3 chưa đến hạn
            var fill = await ev.ToFillAsync(reactionId, learner.Id);
            await Assert.ThrowsAsync<ForbiddenException>(() => ev.ToFillAsync(reactionId, learner.ManagerId!.Value));
            var answers = fill.Form.Questions.ToDictionary(q => q.Id, q => q.Type == EvaluationQuestionType.Rating ? ((int?)4, (string?)null) : (null, "Nội dung thực tế"));
            await Assert.ThrowsAsync<ValidationException>(() => ev.SubmitAsync(reactionId, learner.Id, new Dictionary<Guid, (int?, string?)>()));
            await ev.SubmitAsync(reactionId, learner.Id, answers);
            await Assert.ThrowsAsync<ValidationException>(() => ev.SubmitAsync(reactionId, learner.Id, answers)); // gửi lại
        }

        // Đến hạn cấp 3: job báo quản lý
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var req = await db.Set<EvaluationRequest>().SingleAsync(r => r.CompletionId == completionId && r.Level == EvaluationLevel.Behavior);
            Assert.Equal(learner.ManagerId, req.RespondentId);
            req.AvailableAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
            Assert.True(await s.ServiceProvider.GetRequiredService<EvaluationService>().NotifyDueAsync() >= 1);
            Assert.Contains(await s.ServiceProvider.GetRequiredService<EvaluationService>().PendingForAsync(learner.ManagerId!.Value), p => p.RequestId == req.Id && p.SubjectName != null);
            // Nhắc lại phiếu chưa trả lời: sau 3 ngày nhắc lần 1, 3 ngày sau nhắc lần 2, rồi dừng
            var evs = s.ServiceProvider.GetRequiredService<EvaluationService>();
            await evs.RemindPendingAsync(); await db.Entry(req).ReloadAsync();
            Assert.Equal(0, req.ReminderCount);   // mới mở, chưa tới 3 ngày
            req.AvailableAt = DateTime.UtcNow.AddDays(-4); await db.SaveChangesAsync();
            await evs.RemindPendingAsync(); await db.Entry(req).ReloadAsync();
            Assert.Equal(1, req.ReminderCount);
            await evs.RemindPendingAsync(); await db.Entry(req).ReloadAsync();
            Assert.Equal(1, req.ReminderCount);   // vừa nhắc, chưa tới lượt kế
            req.LastReminderAt = DateTime.UtcNow.AddDays(-4); await db.SaveChangesAsync();
            await evs.RemindPendingAsync(); await db.Entry(req).ReloadAsync();
            Assert.Equal(2, req.ReminderCount);
            req.LastReminderAt = DateTime.UtcNow.AddDays(-4); await db.SaveChangesAsync();
            await evs.RemindPendingAsync(); await db.Entry(req).ReloadAsync();
            Assert.Equal(2, req.ReminderCount);   // tối đa 2 lần
        }

        await using (var s = f.Scope())
        {
            var ev = s.ServiceProvider.GetRequiredService<EvaluationService>();
            await ev.SaveMetricAsync(courseId, null, new MetricInput { Name = "Khiếu nại về giao tiếp/tháng", Baseline = 10, Target = 4, Actual = 7 });
            var report = await ev.CourseReportAsync(courseId);
            var l1 = Assert.Single(report.Reaction).Stat;
            Assert.Equal(1, l1.Submitted);
            Assert.Equal(4m, l1.OverallAverage);
            Assert.Equal(1, Assert.Single(report.Behavior).Stat.Requested);
            Assert.Equal(50m, Assert.Single(report.Metrics).Achievement);
            var row = (await ev.OverviewAsync()).Single(r => r.CourseId == courseId);
            Assert.True(row.Configured);
            Assert.Equal(4m, row.ReactionAverage);
        }
    }
}

[Collection(DbCollection.Name)]
public class ProctoringTests(LmsFixture f)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0];

    [Fact]
    public async Task Proctoring_Consent_Events_AutoSubmit_Snapshots_Purge()
    {
        var user = await f.DemoUserAsync("dung@demo.vn");
        Guid examId, attemptId;
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var exam = await db.Set<Exam>().FirstAsync(e => e.Title == "Kiểm tra An toàn thông tin");
            exam.ProctorEnabled = true; exam.RequireFullscreen = true; exam.MaxViolations = 2; exam.CameraSnapshots = true; exam.MaxAttempts = 0;
            await db.SaveChangesAsync();
            examId = exam.Id;
            var attempts = s.ServiceProvider.GetRequiredService<AttemptService>();
            // Khoá AT-01 học theo thứ tự: chưa học các bài trước thì chưa được thi (chặn gọi thẳng bằng id đề)
            var examLesson = await db.Set<Lesson>().AsNoTracking().FirstAsync(l => l.ExamId == examId);
            var info = await attempts.GetInfoAsync(user.Id, examId);
            Assert.Equal("Bài này chưa mở. Hãy hoàn thành các bài bắt buộc phía trước.", info.Reason);
            await Assert.ThrowsAsync<ValidationException>(() => attempts.StartAsync(user.Id, examId, proctorConsent: true));
            var progress = s.ServiceProvider.GetRequiredService<ProgressService>();
            foreach (var l in await db.Set<Lesson>().AsNoTracking().Where(l => l.CourseId == examLesson.CourseId && l.Type != LessonType.Exam).ToListAsync())
                await progress.CompleteByIdAsync(user.Id, l.Id);
            await Assert.ThrowsAsync<ValidationException>(() => attempts.StartAsync(user.Id, examId, proctorConsent: false)); // chưa đồng ý
            attemptId = (await attempts.StartAsync(user.Id, examId, proctorConsent: true)).Id;
            Assert.NotNull((await db.Set<ExamAttempt>().AsNoTracking().SingleAsync(a => a.Id == attemptId)).ProctorConsentAt);
        }

        await using (var s = f.Scope())
        {
            var p = s.ServiceProvider.GetRequiredService<ProctoringService>();
            Assert.Equal(1, (await p.RecordEventAsync(user.Id, attemptId, ProctorEventType.TabHidden)).Violations);
            Assert.Equal(1, (await p.RecordEventAsync(user.Id, attemptId, ProctorEventType.WindowBlur)).Violations);   // gộp với lần chuyển tab ngay trước
            Assert.Equal(1, (await p.RecordEventAsync(user.Id, attemptId, ProctorEventType.CopyPaste)).Violations);     // chỉ ghi nhận
            await Assert.ThrowsAsync<ForbiddenException>(() => p.RecordEventAsync(Guid.NewGuid(), attemptId, ProctorEventType.TabHidden));

            await Assert.ThrowsAsync<ValidationException>(() => p.AddSnapshotAsync(user.Id, attemptId, new MemoryStream("<svg/>"u8.ToArray()), 6)); // không phải JPEG
            Assert.True(await p.AddSnapshotAsync(user.Id, attemptId, new MemoryStream(Jpeg), Jpeg.Length));
            Assert.False(await p.AddSnapshotAsync(user.Id, attemptId, new MemoryStream(Jpeg), Jpeg.Length));            // gửi quá dày

            var last = await p.RecordEventAsync(user.Id, attemptId, ProctorEventType.FullscreenExit);                   // vi phạm thứ 2 → tự nộp
            Assert.Equal(2, last.Violations);
            Assert.True(last.AutoSubmitted);
        }

        await using (var s = f.Scope())
        {
            var p = s.ServiceProvider.GetRequiredService<ProctoringService>();
            var report = await p.ReportAsync(attemptId);
            Assert.NotEqual(AttemptStatus.InProgress, report.Attempt.Status);
            Assert.Equal(2, report.Attempt.ViolationCount);
            Assert.Equal(4, report.Events.Count);
            Assert.Equal(2, report.Events.Count(e => e.Counted));
            var snap = Assert.Single(report.Snapshots);
            Assert.NotNull(await p.SnapshotPathAsync(snap.Id));

            // Sau khi nộp: sự kiện muộn không đổi số vi phạm; ảnh bị từ chối
            Assert.Equal(2, (await p.RecordEventAsync(user.Id, attemptId, ProctorEventType.TabHidden)).Violations);
            await Assert.ThrowsAsync<ValidationException>(() => p.AddSnapshotAsync(user.Id, attemptId, new MemoryStream(Jpeg), Jpeg.Length));

            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            (await db.Set<AttemptSnapshot>().SingleAsync(x => x.Id == snap.Id)).CapturedAt = DateTime.UtcNow.AddDays(-91);
            await db.SaveChangesAsync();
            Assert.Equal(1, await p.PurgeOldSnapshotsAsync(90));
            Assert.Null(await p.SnapshotPathAsync(snap.Id));
            Assert.Equal(0, await p.PurgeOldSnapshotsAsync(90));
        }

        await using (var s = f.Scope())
        {
            // Trả đề thi về như cũ cho các test khác
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var exam = await db.Set<Exam>().FirstAsync(e => e.Id == examId);
            exam.ProctorEnabled = false; exam.RequireFullscreen = false; exam.MaxViolations = 0; exam.CameraSnapshots = false; exam.MaxAttempts = 3;
            await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class UploadAndHlsTests(LmsFixture f)
{
    private async Task<AsyncServiceScope> AdminScopeAsync(string email = "admin@demo.vn")
    {
        var u = await f.DemoUserAsync(email);
        var scope = f.Scope();
        scope.ServiceProvider.GetRequiredService<Lms.Infrastructure.Context.RequestContext>().SetUser(
            new UserSecurityContext(u.Id, u.TenantId, u.Email, u.FullName, true, false, u.SecurityStamp, new HashSet<string>(), true));
        return scope;
    }

    private async Task<(Guid CourseId, Guid LessonId)> VideoLessonAsync()
    {
        await using var s = f.Scope();
        var l = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().FirstAsync(x => x.Type == LessonType.Video);
        return (l.CourseId, l.Id);
    }

    private async Task UploadAsync(Guid courseId, Guid lessonId, string fileName, byte[] data)
    {
        await using var s = await AdminScopeAsync();
        var up = s.ServiceProvider.GetRequiredService<ChunkedUploadService>();
        var start = await up.StartAsync(fileName, data.Length);
        var half = data.Length / 2;
        await up.AppendAsync(start.UploadId, 0, new MemoryStream(data[..half]), half);
        await up.AppendAsync(start.UploadId, half, new MemoryStream(data[half..]), data.Length - half);
        await up.CompleteAsync(start.UploadId, courseId, lessonId);
    }

    private static byte[] ScormZip(bool valid)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            if (valid)
                using (var w = new StreamWriter(zip.CreateEntry("imsmanifest.xml").Open()))
                    w.Write("""<manifest><metadata><schemaversion>1.2</schemaversion></metadata><organizations><organization identifier="o"><title>Gói PW</title><item identifier="i" identifierref="r"/></organization></organizations><resources><resource identifier="r" href="index.html"/></resources></manifest>""");
            using (var w = new StreamWriter(zip.CreateEntry("index.html").Open())) w.Write("<html><body>SCORM</body></html>");
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task ChunkedUpload_Package_ImportsZip_AndCleansUpOnError()
    {
        await using var s = await AdminScopeAsync();
        var up = s.ServiceProvider.GetRequiredService<ChunkedUploadService>();
        var packages = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>();
        await Assert.ThrowsAsync<ValidationException>(() => up.StartAsync("bai.mp4", 10, purpose: ChunkedUploadService.PurposePackage));            // gói phải là .zip
        await Assert.ThrowsAsync<ValidationException>(() => up.StartAsync("goi.zip", ChunkedUploadService.MaxPackageBytes + 1, purpose: ChunkedUploadService.PurposePackage));
        await Assert.ThrowsAsync<ValidationException>(() => up.StartAsync("goi.zip", 10, purpose: "khac"));

        async Task<Guid> Send(byte[] data, string? purpose = ChunkedUploadService.PurposePackage)
        {
            var id = (await up.StartAsync("goi-scorm.zip", data.Length, purpose: purpose)).UploadId;
            var half = data.Length / 2;
            await up.AppendAsync(id, 0, new MemoryStream(data[..half]), half);
            await up.AppendAsync(id, half, new MemoryStream(data[half..]), data.Length - half);
            return id;
        }
        Guid? packageId = null;
        try
        {
            var lessonUpload = await Send(ScormZip(true), null);                                  // lượt tải cho bài giảng không dùng để nhập gói được
            await Assert.ThrowsAsync<ValidationException>(() => up.CompletePackageAsync(lessonUpload, null));
            await up.AbortAsync(lessonUpload);

            packageId = await up.CompletePackageAsync(await Send(ScormZip(true)), "Gói tải từng phần");
            var p = await packages.GetAsync(packageId.Value);
            Assert.Equal("Gói tải từng phần", p!.Title);
            Assert.Equal("index.html", p.LaunchPath);

            var bad = await Send(ScormZip(false));                                                 // thiếu imsmanifest.xml
            await Assert.ThrowsAnyAsync<Exception>(() => up.CompletePackageAsync(bad, null));
            await Assert.ThrowsAsync<NotFoundException>(() => up.StatusAsync(bad));                 // file tạm vẫn được dọn
        }
        finally { if (packageId is { } id) await packages.DeleteAsync(id); }
    }

    [Fact]
    public async Task ChunkedUpload_Resume_Validation_Ownership_Cleanup()
    {
        var (courseId, lessonId) = await VideoLessonAsync();
        Guid uploadId;
        await using (var s = await AdminScopeAsync())
        {
            var up = s.ServiceProvider.GetRequiredService<ChunkedUploadService>();
            await Assert.ThrowsAsync<ValidationException>(() => up.StartAsync("virus.exe", 10));
            await Assert.ThrowsAsync<ValidationException>(() => up.StartAsync("a.mp4", CourseAdminService.MaxUploadBytes + 1));
            uploadId = (await up.StartAsync("bai.mp4", 20)).UploadId;
            Assert.Equal(12, (await up.AppendAsync(uploadId, 0, new MemoryStream(new byte[12]), 12)).Received);
            var ex = await Assert.ThrowsAsync<ValidationException>(() => up.AppendAsync(uploadId, 0, new MemoryStream(new byte[12]), 12)); // gửi lại phần cũ
            Assert.Contains("12", ex.Message);
            Assert.Equal(12, (await up.StatusAsync(uploadId)).Received);                   // client hỏi lại để nối tiếp
            await Assert.ThrowsAsync<ValidationException>(() => up.AppendAsync(uploadId, 12, new MemoryStream(new byte[9]), 9)); // vượt dung lượng khai báo
            await Assert.ThrowsAsync<ValidationException>(() => up.CompleteAsync(uploadId, courseId, lessonId));                  // chưa đủ
        }
        await using (var s = await AdminScopeAsync("hr@demo.vn"))
            await Assert.ThrowsAsync<ForbiddenException>(() => s.ServiceProvider.GetRequiredService<ChunkedUploadService>().StatusAsync(uploadId)); // người khác không đụng được
        await using (var s = await AdminScopeAsync())
        {
            var up = s.ServiceProvider.GetRequiredService<ChunkedUploadService>();
            await up.AppendAsync(uploadId, 12, new MemoryStream(new byte[8]), 8);
            await up.CompleteAsync(uploadId, courseId, lessonId);
            await Assert.ThrowsAsync<NotFoundException>(() => up.StatusAsync(uploadId));   // file tạm đã dọn

            var stale = (await up.StartAsync("cu.mp4", 5)).UploadId;
            Assert.Equal(0, up.CleanupStale(DateTime.UtcNow));                              // còn mới
            Assert.Equal(1, up.CleanupStale(DateTime.UtcNow.AddHours(25)));                 // bỏ dở quá 24 giờ
            await Assert.ThrowsAsync<NotFoundException>(() => up.StatusAsync(stale));
        }
        await using (var s = f.Scope())
        {
            var l = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId);
            Assert.Equal(20, new FileInfo(s.ServiceProvider.GetRequiredService<IFileStorage>().GetPhysicalPath(l.FileKey!)).Length);
            Assert.Equal(HlsStatus.Pending, l.HlsStatus); // video → xếp hàng chuyển HLS
        }
    }

    [Fact]
    public async Task HlsQueue_Ready_Failed_Retry_AndFileReplacedDuringTranscode()
    {
        var (courseId, lessonId) = await VideoLessonAsync();
        var worker = new Lms.Infrastructure.Video.VideoTranscodeWorker(f.Services.GetRequiredService<IServiceScopeFactory>(), f.Services.GetRequiredService<IDistributedLock>(), FakeTranscoder.Instance,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Lms.Infrastructure.Video.VideoTranscodeWorker>.Instance);
        while (await worker.ProcessNextAsync(CancellationToken.None)) { } // xử lý hết việc tồn từ test khác
        var fake = FakeTranscoder.Instance;

        // 1) Thành công
        await UploadAsync(courseId, lessonId, "a.mp4", new byte[10]);
        Assert.True(await worker.ProcessNextAsync(CancellationToken.None));
        Lesson l;
        await using (var s = f.Scope())
        {
            l = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId);
            Assert.Equal(HlsStatus.Ready, l.HlsStatus);
            Assert.True(File.Exists(s.ServiceProvider.GetRequiredService<IFileStorage>().GetPhysicalPath(l.HlsKey + "/index.m3u8")));
        }
        Assert.False(await worker.ProcessNextAsync(CancellationToken.None)); // hết việc

        // 2) Lỗi rồi thử lại
        fake.Fail = true;
        await UploadAsync(courseId, lessonId, "b.mp4", new byte[10]);
        await worker.ProcessNextAsync(CancellationToken.None);
        await using (var s = await AdminScopeAsync())
        {
            var failed = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId);
            Assert.Equal(HlsStatus.Failed, failed.HlsStatus);
            Assert.Contains("giả lập lỗi", failed.HlsError);
            Assert.Null(failed.HlsKey);
            fake.Fail = false;
            await s.ServiceProvider.GetRequiredService<CourseAdminService>().RetryHlsAsync(courseId, lessonId);
        }
        await worker.ProcessNextAsync(CancellationToken.None);
        await using (var s = f.Scope())
            Assert.Equal(HlsStatus.Ready, (await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId)).HlsStatus);

        // 3) File bị thay trong lúc chuyển mã → bỏ kết quả cũ, xếp hàng lại bản mới
        fake.DuringTranscode = async () => { fake.DuringTranscode = null; await UploadAsync(courseId, lessonId, "c.mp4", new byte[10]); };
        await UploadAsync(courseId, lessonId, "d.mp4", new byte[10]);
        await worker.ProcessNextAsync(CancellationToken.None);
        await using (var s = f.Scope())
        {
            var replaced = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId);
            Assert.Equal(HlsStatus.Pending, replaced.HlsStatus);
            Assert.Null(replaced.HlsKey);
            Assert.Contains("c.mp4", replaced.FileName);
        }
        Assert.True(await worker.ProcessNextAsync(CancellationToken.None)); // bản mới được chuyển mã
        await using (var s = f.Scope())
            Assert.Equal(HlsStatus.Ready, (await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == lessonId)).HlsStatus);
    }
}

[Collection(DbCollection.Name)]
public class OfficePreviewTests(LmsFixture f)
{
    private async Task<Lesson> NewDocumentLessonAsync()
    {
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var course = await db.Set<Course>().Include(c => c.Sections).FirstAsync(c => c.Code == "KN-01");
        return await s.ServiceProvider.GetRequiredService<CourseAdminService>().SaveLessonAsync(course.Id, null,
            new LessonInput { SectionId = course.Sections[0].Id, Title = "Tài liệu Office " + Guid.NewGuid().ToString("N")[..6], Type = LessonType.Document });
    }

    private async Task AttachAsync(Lesson l, string fileName, byte[] data)
    {
        await using var s = f.Scope();
        await s.ServiceProvider.GetRequiredService<CourseAdminService>().AttachLessonFileAsync(l.CourseId, l.Id, new MemoryStream(data), fileName, data.Length);
    }

    private async Task<Lesson> ReloadAsync(Guid id)
    {
        await using var s = f.Scope();
        return await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lesson>().AsNoTracking().SingleAsync(x => x.Id == id);
    }

    [Fact]
    public async Task Office_Queue_Ready_Failed_Retry_ReplaceAndDelete()
    {
        var worker = new Lms.Infrastructure.Documents.DocumentPreviewWorker(f.Services.GetRequiredService<IServiceScopeFactory>(), f.Services.GetRequiredService<IDistributedLock>(), FakeDocumentConverter.Instance,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Lms.Infrastructure.Documents.DocumentPreviewWorker>.Instance);
        while (await worker.ProcessNextAsync(CancellationToken.None)) { }
        var lesson = await NewDocumentLessonAsync();
        string Path_(Lesson l) => f.Services.GetRequiredService<IFileStorage>().GetPhysicalPath(l.PreviewKey!);

        // PDF và file không phải Office: không xếp hàng
        await AttachAsync(lesson, "tai-lieu.pdf", new byte[10]);
        Assert.Equal(PreviewStatus.None, (await ReloadAsync(lesson.Id)).PreviewStatus);
        await AttachAsync(lesson, "anh.png", new byte[10]);
        Assert.Equal(PreviewStatus.None, (await ReloadAsync(lesson.Id)).PreviewStatus);

        // Word → Pending → Ready
        await AttachAsync(lesson, "Bao cao.docx", new byte[10]);
        Assert.Equal(PreviewStatus.Pending, (await ReloadAsync(lesson.Id)).PreviewStatus);
        Assert.True(await worker.ProcessNextAsync(CancellationToken.None));
        var ready = await ReloadAsync(lesson.Id);
        Assert.Equal(PreviewStatus.Ready, ready.PreviewStatus);
        Assert.True(File.Exists(Path_(ready)));
        Assert.False(await worker.ProcessNextAsync(CancellationToken.None));

        // Lỗi → Failed → thử lại
        FakeDocumentConverter.Instance.Fail = true;
        await AttachAsync(lesson, "Hong.xlsx", new byte[10]);
        Assert.False(File.Exists(Path_(ready)));                                   // thay file → bản PDF cũ bị xoá
        await worker.ProcessNextAsync(CancellationToken.None);
        var failed = await ReloadAsync(lesson.Id);
        Assert.Equal(PreviewStatus.Failed, failed.PreviewStatus);
        Assert.Contains("giả lập lỗi", failed.PreviewError);
        FakeDocumentConverter.Instance.Fail = false;
        await using (var s = f.Scope())
            await s.ServiceProvider.GetRequiredService<CourseAdminService>().RetryPreviewAsync(lesson.CourseId, lesson.Id);
        await worker.ProcessNextAsync(CancellationToken.None);
        var again = await ReloadAsync(lesson.Id);
        Assert.Equal(PreviewStatus.Ready, again.PreviewStatus);

        // Xoá bài → xoá luôn bản PDF
        var pdfPath = Path_(again);
        await using (var s = f.Scope())
            await s.ServiceProvider.GetRequiredService<CourseAdminService>().DeleteLessonAsync(lesson.CourseId, lesson.Id);
        Assert.False(File.Exists(pdfPath));
    }
}

[Collection(DbCollection.Name)]
public class SessionAttendanceImportTests(LmsFixture f)
{
    [Fact]
    public async Task Import_MarksAttendance_Idempotent_KeepsManual_AndAutoJob()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        Guid sessionId;
        await using (var s = f.Scope())
        {
            var sessions = s.ServiceProvider.GetRequiredService<SessionService>();
            var session = await sessions.SaveAsync(null, new SessionInput
            {
                Title = "Lớp Zoom kiểm thử điểm danh", Provider = SessionProvider.Zoom, StartAtUtc = DateTime.UtcNow.AddHours(-3), DurationMinutes = 60,
            });
            sessionId = session.Id;
            Assert.Equal("123456789", session.ExternalId);
            await sessions.AddAttendeesAsync(sessionId, [an.Id, binh.Id, cuong.Id]);
            await sessions.MarkAttendanceAsync(sessionId, [cuong.Id]);                          // điểm danh tay trước
            await Assert.ThrowsAsync<ValidationException>(() => sessions.ImportAttendanceAsync(sessionId, 50)); // chưa có báo cáo
            await Assert.ThrowsAsync<ValidationException>(() => sessions.ImportAttendanceAsync(sessionId, 0));
        }

        FakeMeetingProvider.Instance.Report =
        [
            new(an.Email.ToUpperInvariant(), "An", 2000), new(an.Email, "An", 1500),            // 3500s = 97%
            new(binh.Email, "Bình", 900),                                                       // 25% → chưa đủ ngưỡng 50%
            new("nguoi.la@ngoai.com", "Lạ", 3000),
        ];
        await using (var s = f.Scope())
        {
            var sessions = s.ServiceProvider.GetRequiredService<SessionService>();
            var r = await sessions.ImportAttendanceAsync(sessionId, 50);
            Assert.Equal(1, r.Present);
            Assert.Equal(1, r.NewlyMarked);
            Assert.Equal(1, r.BelowThreshold);
            Assert.Equal(1, r.NoShow);                                                          // Cường không có trong báo cáo
            Assert.Single(r.Unmatched);

            var rows = (await sessions.AttendeesAsync(sessionId)).ToDictionary(x => x.UserId);
            Assert.True(rows[an.Id].Attended);
            Assert.Equal(3500, rows[an.Id].AttendedSeconds);
            Assert.False(rows[binh.Id].Attended);
            Assert.True(rows[cuong.Id].Attended);                                               // điểm danh tay không bị bỏ
            Assert.Null(rows[cuong.Id].AttendedSeconds);

            var again = await sessions.ImportAttendanceAsync(sessionId, 50);                    // nhập lại: không ghi nhận trùng
            Assert.Equal(0, again.NewlyMarked);
            // Hạ ngưỡng → Bình đủ
            Assert.Equal(1, (await sessions.ImportAttendanceAsync(sessionId, 20)).NewlyMarked);
            Assert.Equal(SessionStatus.Completed, (await sessions.GetAsync(sessionId)).Status);
        }
        FakeMeetingProvider.Instance.Report = null;
    }

    [Fact]
    public async Task AutoJob_ImportsEndedSession_ThrottlesWhenReportNotReady()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        Guid sessionId;
        await using (var s = f.Scope())
        {
            var sessions = s.ServiceProvider.GetRequiredService<SessionService>();
            sessionId = (await sessions.SaveAsync(null, new SessionInput
                { Title = "Lớp Zoom tự điểm danh", Provider = SessionProvider.Zoom, StartAtUtc = DateTime.UtcNow.AddHours(-2), DurationMinutes = 60 })).Id;
            await sessions.AddAttendeesAsync(sessionId, [an.Id]);
        }
        FakeMeetingProvider.Instance.Report = null;
        var calls0 = FakeMeetingProvider.Instance.Calls;
        await using (var s = f.Scope()) await s.ServiceProvider.GetRequiredService<TrainingJobs>().RunAsync(CancellationToken.None);
        Assert.Equal(calls0 + 1, FakeMeetingProvider.Instance.Calls);          // thử một lần, báo cáo chưa sẵn sàng
        await using (var s = f.Scope()) await s.ServiceProvider.GetRequiredService<TrainingJobs>().RunAsync(CancellationToken.None);
        Assert.Equal(calls0 + 1, FakeMeetingProvider.Instance.Calls);          // chưa đủ 20 phút → không gọi lại

        FakeMeetingProvider.Instance.Report = [new(an.Email, "An", 3000)];
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            (await db.Set<VirtualSession>().SingleAsync(x => x.Id == sessionId)).AttendanceImportAttemptAt = DateTime.UtcNow.AddMinutes(-30);
            await db.SaveChangesAsync();
            var summary = await s.ServiceProvider.GetRequiredService<TrainingJobs>().RunAsync(CancellationToken.None);
            Assert.True(summary.AttendanceImports >= 1);
            var row = (await s.ServiceProvider.GetRequiredService<SessionService>().AttendeesAsync(sessionId)).Single();
            Assert.True(row.Attended);
            Assert.NotNull((await db.Set<VirtualSession>().AsNoTracking().SingleAsync(x => x.Id == sessionId)).AttendanceImportedAt);
        }
        await using (var s = f.Scope()) await s.ServiceProvider.GetRequiredService<TrainingJobs>().RunAsync(CancellationToken.None);
        FakeMeetingProvider.Instance.Report = null;
    }
}

[Collection(DbCollection.Name)]
public class ScimTests(LmsFixture f)
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
    private static string Id(Dictionary<string, object?> r) => (string)r["id"]!;

    [Fact]
    public async Task Scim_Token_Create_Patch_Filter_Deactivate()
    {
        string token;
        await using (var s = f.Scope())
        {
            var scim = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>();
            Assert.False(await scim.IsEnabledAsync());
            token = await scim.GenerateTokenAsync();
            Assert.True(await scim.IsEnabledAsync());
            var stored = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<TenantSetting>().AsNoTracking().SingleAsync(x => x.Key == "scim.token_hash");
            Assert.DoesNotContain(token, stored.Value);   // chỉ lưu bản băm
        }
        await using (var s = f.Scope(Guid.Empty))         // request SCIM chưa có tenant: token xác định doanh nghiệp
        {
            var scim = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>();
            Assert.Equal(f.DemoTenantId, await scim.AuthenticateAsync(token));
            Assert.Null(await scim.AuthenticateAsync(token + "x"));
            Assert.Null(await scim.AuthenticateAsync(null));
        }

        string id;
        await using (var s = f.Scope())
        {
            var scim = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>();
            var email = $"scim.{Guid.NewGuid():N}@demo.vn"[..22] + "@demo.vn";
            var created = await scim.CreateAsync(J("""
                {"userName":"EMAIL","externalId":"idp-ext-001","displayName":"Nhân viên SCIM","active":true,"title":"Chuyên viên",
                 "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"SC001","department":"Phòng Nhân sự"}}
                """.Replace("EMAIL", email)));
            id = Id(created);
            Assert.Equal(email, created["userName"]);
            Assert.True((bool)created["active"]!);
            var ent = (Dictionary<string, object?>)created[Lms.Modules.Organization.Application.Scim.ScimParser.EnterpriseSchema]!;
            Assert.Equal("SC001", ent["employeeNumber"]);
            Assert.Equal("Phòng Nhân sự", ent["department"]);
            Assert.Equal("Chuyên viên", created["title"]);
            Assert.Equal("idp-ext-001", created["externalId"]);

            var dup = await Assert.ThrowsAsync<Lms.Modules.Organization.Application.Scim.ScimException>(() => scim.CreateAsync(J("{\"userName\":\"" + email.ToUpperInvariant() + "\"}")));
            Assert.Equal(409, dup.Status);
            await Assert.ThrowsAsync<Lms.Modules.Organization.Application.Scim.ScimException>(() => scim.CreateAsync(J("""{"userName":"khong-co-email"}""")));

            var found = await scim.ListAsync($"userName eq \"{email}\"", 1, 10);
            Assert.Equal(1, found.Total);
            Assert.Empty((await scim.ListAsync("userName eq \"khong.ton.tai@x.vn\"", 1, 10)).Resources);
            Assert.Equal(1, (await scim.ListAsync("externalId eq \"idp-ext-001\"", 1, 10)).Total);        // IdP tìm lại theo externalId
            Assert.Equal(0, (await scim.ListAsync("externalId eq \"khong-co\"", 1, 10)).Total);
            Assert.True((await scim.ListAsync(null, 1, 5)).Resources.Count <= 5);

            // Entra tắt tài khoản bằng PATCH active="False" (chuỗi)
            var patched = await scim.PatchAsync(Guid.Parse(id), J("""{"Operations":[{"op":"Replace","path":"active","value":"False"}]}"""));
            Assert.False((bool)patched["active"]!);
            Assert.Equal("Nhân viên SCIM", patched["displayName"]);          // thuộc tính khác giữ nguyên
            Assert.Equal("Phòng Nhân sự", ((Dictionary<string, object?>)patched[Lms.Modules.Organization.Application.Scim.ScimParser.EnterpriseSchema]!)["department"]);
            await scim.PatchAsync(Guid.Parse(id), J("""{"Operations":[{"op":"Replace","path":"active","value":true},{"op":"Replace","path":"displayName","value":"Tên đã đổi"}]}"""));
            var replaced = await scim.ReplaceAsync(Guid.Parse(id), J($$$"""{"userName":"{{{email}}}","displayName":"Tên PUT","active":true}"""));
            Assert.Equal("Tên PUT", replaced["displayName"]);
            Assert.Equal("Chuyên viên", replaced["title"]);          // PUT lenient: không xoá thuộc tính vắng mặt
            Assert.Equal("idp-ext-001", replaced["externalId"]);     // vắng mặt = giữ nguyên
            Assert.Equal("idp-ext-002", (await scim.PatchAsync(Guid.Parse(id), J("""{"Operations":[{"op":"Replace","path":"externalId","value":"idp-ext-002"}]}"""))) ["externalId"]);

            await scim.DeactivateAsync(Guid.Parse(id));                      // DELETE = ngưng hoạt động
            Assert.False((bool)(await scim.GetAsync(Guid.Parse(id)))["active"]!);
            await Assert.ThrowsAsync<Lms.Modules.Organization.Application.Scim.ScimException>(() => scim.GetAsync(Guid.NewGuid()));
        }
        await using (var s = f.Scope())
        {
            var user = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<User>().AsNoTracking().SingleAsync(u => u.Id == Guid.Parse(id));
            Assert.Equal(UserStatus.Inactive, user.Status);                  // vẫn còn trong database (giữ lịch sử)
            Assert.Equal("SC001", user.EmployeeCode);
            await s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>().RevokeTokenAsync();
        }
        await using (var s = f.Scope(Guid.Empty))
            Assert.Null(await s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>().AuthenticateAsync(token)); // thu hồi → hết hiệu lực
    }
}

[Collection(DbCollection.Name)]
public class XapiDocumentTests(LmsFixture f)
{
    private static byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public async Task State_Profile_Isolation_Merge_Delete()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        const string activity = "https://demo.vn/xapi/bai-1";
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.XapiDocumentService>();
        var anKey = new Lms.Modules.Learning.Packages.XapiDocKey(XapiDocumentKind.State, an.Id, activity, Guid.Empty);
        var binhKey = anKey with { UserId = binh.Id };

        var saved = await svc.WriteAsync(anKey, "progress", B("""{"slide":3,"score":10}"""), "application/json", false, null, null);
        Assert.Equal(Lms.Modules.Learning.Packages.XapiDocumentRules.ComputeETag(B("""{"slide":3,"score":10}""")), saved.ETag);
        await svc.WriteAsync(anKey, "progress", B("""{"slide":4}"""), "application/json", merge: true, null, null);   // POST gộp
        var doc = (await svc.GetAsync(anKey, "progress"))!;
        using (var j = System.Text.Json.JsonDocument.Parse(doc.Content))
        {
            Assert.Equal(4, j.RootElement.GetProperty("slide").GetInt32());
            Assert.Equal(10, j.RootElement.GetProperty("score").GetInt32());                                         // giữ thuộc tính cũ
        }
        Assert.Null(await svc.GetAsync(binhKey, "progress"));                                                         // người khác không thấy
        Assert.Empty(await svc.ListIdsAsync(binhKey, null));
        Assert.Equal(["progress"], await svc.ListIdsAsync(anKey, null));
        await svc.WriteAsync(anKey, "khac", B("x"), "text/plain", false, null, null);
        await Assert.ThrowsAsync<Lms.Modules.Learning.Packages.XapiException>(() => svc.WriteAsync(anKey, "khac", B("""{"a":1}"""), "application/json", true, null, null)); // trộn text với JSON
        // Đăng ký (registration) tách biệt
        var regKey = anKey with { Registration = Guid.NewGuid() };
        Assert.Empty(await svc.ListIdsAsync(regKey, null));

        // Activity Profile: dùng chung, bắt buộc điều kiện khi ghi đè
        var prof = new Lms.Modules.Learning.Packages.XapiDocKey(XapiDocumentKind.ActivityProfile, Guid.Empty, activity, Guid.Empty);
        var p1 = await svc.WriteAsync(prof, "meta", B("v1"), "text/plain", false, null, null);
        var ex = await Assert.ThrowsAsync<Lms.Modules.Learning.Packages.XapiException>(() => svc.WriteAsync(prof, "meta", B("v2"), "text/plain", false, null, null));
        Assert.Equal(409, ex.Status);
        ex = await Assert.ThrowsAsync<Lms.Modules.Learning.Packages.XapiException>(() => svc.WriteAsync(prof, "meta", B("v2"), "text/plain", false, "\"sai\"", null));
        Assert.Equal(412, ex.Status);
        await svc.WriteAsync(prof, "meta", B("v2"), "text/plain", false, $"\"{p1.ETag}\"", null);
        Assert.Equal("v2", System.Text.Encoding.UTF8.GetString((await svc.GetAsync(prof, "meta"))!.Content));

        // Quá 5 MB
        Assert.Equal(413, (await Assert.ThrowsAsync<Lms.Modules.Learning.Packages.XapiException>(() =>
            svc.WriteAsync(anKey, "lon", new byte[Lms.Modules.Learning.Packages.XapiDocumentRules.MaxBytes + 1], "application/octet-stream", false, null, null))).Status);

        // Xoá một / xoá tất cả State của hoạt động
        Assert.True(await svc.DeleteAsync(anKey, "khac", null));
        Assert.False(await svc.DeleteAsync(anKey, "khac", null));
        Assert.True(await svc.DeleteAsync(anKey, null, null));
        Assert.Empty(await svc.ListIdsAsync(anKey, null));
        Assert.NotNull(await svc.GetAsync(prof, "meta"));                                                             // Activity Profile không bị xoá theo
    }
}

[Collection(DbCollection.Name)]
public class PushNotificationTests(LmsFixture f)
{
    private const string Tok1 = "fcm-token-android-0000000000000001", Tok2 = "fcm-token-ios-000000000000000002", Tok3 = "fcm-token-web-0000000000000000003";

    [Fact]
    public async Task Devices_Register_Move_Limit_Notify_PruneInvalid()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        var push = FakePush.Instance;
        var worker = new Lms.Infrastructure.Push.PushWorker(f.Services.GetRequiredService<Lms.Infrastructure.Push.PushQueue>(), push, f.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Lms.Infrastructure.Push.PushWorker>.Instance);
        await using (var s = f.Scope())
        {
            var dev = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.DeviceService>();
            await Assert.ThrowsAsync<ValidationException>(() => dev.RegisterAsync(an.Id, "ngan", Lms.Modules.Engagement.Domain.DevicePlatform.Android, null));
            await dev.RegisterAsync(an.Id, Tok1, Lms.Modules.Engagement.Domain.DevicePlatform.Android, "Pixel của An");
            await dev.RegisterAsync(an.Id, Tok2, Lms.Modules.Engagement.Domain.DevicePlatform.Ios, null);
            await dev.RegisterAsync(an.Id, Tok1, Lms.Modules.Engagement.Domain.DevicePlatform.Android, null);   // đăng ký lại: không nhân đôi
            Assert.Equal(2, (await dev.DevicesAsync(an.Id)).Count);
            await dev.RegisterAsync(binh.Id, Tok2, Lms.Modules.Engagement.Domain.DevicePlatform.Ios, null);    // máy đổi chủ → chuyển sang Bình
            Assert.Equal([Tok1], (await dev.DevicesAsync(an.Id)).Select(d => d.Token));
            Assert.False(await dev.UnregisterAsync(an.Id, Tok2));                                                   // không gỡ được token của người khác
            Assert.True(await dev.UnregisterAsync(binh.Id, Tok2));
            await dev.RegisterAsync(an.Id, Tok2, Lms.Modules.Engagement.Domain.DevicePlatform.Ios, null);
            await dev.RegisterAsync(an.Id, Tok3, Lms.Modules.Engagement.Domain.DevicePlatform.Web, null);
        }

        // Thông báo → vào hàng đợi push (không chặn nghiệp vụ) → worker gửi tới mọi thiết bị
        var title = "Thử push " + Guid.NewGuid().ToString("N")[..6];
        await using (var s = f.Scope())
            await s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.NotificationService>().NotifyAsync(an.Id, title, "Nội dung", "/Learn/MyLearning");
        var queued = push.Queued.Single(m => m.Title == title);
        Assert.Equal((f.DemoTenantId, an.Id, "/Learn/MyLearning"), (queued.TenantId, queued.UserId, queued.Link));

        Assert.Equal(3, await worker.ProcessAsync(queued, CancellationToken.None));
        var sent = push.Sent.Last();
        Assert.Equal(3, sent.Devices.Count);
        Assert.Equal("/Learn/MyLearning", sent.Link);

        // Token hết hiệu lực bị xoá sau lần gửi
        push.InvalidTokens.Add(Tok3);
        Assert.Equal(2, await worker.ProcessAsync(queued, CancellationToken.None));
        await using (var s = f.Scope())
            Assert.DoesNotContain(Tok3, (await s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.DeviceService>().DevicesAsync(an.Id)).Select(d => d.Token));
        push.InvalidTokens.Clear();

        // Người không có thiết bị: không gửi
        Assert.Equal(0, await worker.ProcessAsync(queued with { UserId = (await f.DemoUserAsync("cuong@demo.vn")).Id }, CancellationToken.None));

        // Giới hạn 10 thiết bị/người: thiết bị cũ nhất bị thay
        await using (var s = f.Scope())
        {
            var dev = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.DeviceService>();
            for (var i = 0; i < 12; i++) await dev.RegisterAsync(binh.Id, $"fcm-token-bulk-{i:D20}", Lms.Modules.Engagement.Domain.DevicePlatform.Android, null);
            Assert.Equal(Lms.Modules.Engagement.Application.DeviceService.MaxDevicesPerUser, (await dev.DevicesAsync(binh.Id)).Count);
        }
    }
}

[Collection(DbCollection.Name)]
public class SsoSignInTests(LmsFixture f)
{
    [Fact]
    public async Task ExternalSignIn_Domains_AutoProvision_Link_Inactive()
    {
        string unique = Guid.NewGuid().ToString("N")[..8];
        await using (var s = f.Scope(Guid.Empty))
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            // Tên miền email không thuộc doanh nghiệp nào
            var r = await auth.ExternalSignInAsync(null, "microsoft", "sub-x", "ai.do@khong-co.com", "Ai Đó");
            Assert.False(r.Success);
            Assert.Contains("chưa được đăng ký SSO", r.Error);
            // Đúng tên miền nhưng chưa có tài khoản và doanh nghiệp chưa bật tự tạo
            r = await auth.ExternalSignInAsync(f.DemoTenantId, "microsoft", "sub-y", $"moi.{unique}@demo.vn", "Người Mới");
            Assert.False(r.Success);
            Assert.Contains("chưa có trong hệ thống", r.Error);
            // Chọn doanh nghiệp rồi dùng email tên miền khác → bị từ chối
            r = await auth.ExternalSignInAsync(f.DemoTenantId, "microsoft", "sub-z", "ai.do@khac.com", "Ai Đó");
            Assert.False(r.Success);
            Assert.Contains("không cho phép SSO", r.Error);
            // Email không hợp lệ
            Assert.False((await auth.ExternalSignInAsync(f.DemoTenantId, "microsoft", "sub", "khong-phai-email", null)).Success);
        }

        // Bật tự tạo tài khoản → tạo mới với vai trò Học viên và kích hoạt sự kiện giao đào tạo
        await using (var s = f.Scope())
        {
            var tenants = s.ServiceProvider.GetRequiredService<TenantService>();
            var t = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Tenant>().AsNoTracking().SingleAsync(x => x.Id == f.DemoTenantId);
            await tenants.UpdateProfileAsync(t.Id, t.Name, t.PrimaryColor, t.TimeZoneId, t.AllowPasswordLogin, ssoAutoProvision: true, t.SsoEmailDomains);
        }
        Guid createdId;
        await using (var s = f.Scope(Guid.Empty))
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            var r = await auth.ExternalSignInAsync(null, "microsoft", "oid-" + unique, $"moi.{unique}@DEMO.vn", "Nguyễn Người Mới");   // tên miền không phân biệt hoa thường
            Assert.True(r.Success);
            createdId = r.User!.Id;
            Assert.Equal("Nguyễn Người Mới", r.User.FullName);
            // Lần sau đăng nhập lại theo subject, kể cả khi email đổi chữ hoa/thường
            var again = await auth.ExternalSignInAsync(null, "microsoft", "oid-" + unique, $"moi.{unique}@demo.vn", null);
            Assert.True(again.Success);
            Assert.Equal(createdId, again.User!.Id);
        }
        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var user = await db.Set<User>().Include(u => u.Roles).AsNoTracking().SingleAsync(u => u.Id == createdId);
            Assert.Equal("microsoft", user.ExternalProvider);
            Assert.Contains(user.Roles, r => db.Set<Role>().Any(x => x.Id == r.RoleId && x.Name == Lms.SharedKernel.Security.DefaultRoles.Learner));
            Assert.True(await db.Set<Lms.Modules.Training.Domain.AssignmentTarget>().AnyAsync(t => t.UserId == createdId));   // UserCreated → tự giao đào tạo
            // Tài khoản bị vô hiệu hoá không đăng nhập được bằng SSO
            await s.ServiceProvider.GetRequiredService<UserService>().UpdateAsync(createdId, new UserInput
                { FullName = user.FullName, Email = user.Email, Status = UserStatus.Inactive, RoleIds = user.Roles.Select(r => r.RoleId).ToList() });
        }
        await using (var s = f.Scope(Guid.Empty))
        {
            var r = await s.ServiceProvider.GetRequiredService<AuthService>().ExternalSignInAsync(null, "microsoft", "oid-" + unique, $"moi.{unique}@demo.vn", null);
            Assert.False(r.Success);
            Assert.Contains("vô hiệu hoá", r.Error);
        }
        await using (var s = f.Scope())   // trả cấu hình về như cũ cho các test khác
        {
            var t = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Tenant>().AsNoTracking().SingleAsync(x => x.Id == f.DemoTenantId);
            await s.ServiceProvider.GetRequiredService<TenantService>().UpdateProfileAsync(t.Id, t.Name, t.PrimaryColor, t.TimeZoneId, t.AllowPasswordLogin, ssoAutoProvision: false, t.SsoEmailDomains);
        }
    }
}

[Collection(DbCollection.Name)]
public class SamlSettingsTests(LmsFixture f)
{
    private static string NewCertPem()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var req = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=test-idp", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return "-----BEGIN CERTIFICATE-----\n" + Convert.ToBase64String(cert.RawData, Base64FormattingOptions.InsertLineBreaks) + "\n-----END CERTIFICATE-----";
    }

    [Fact]
    public async Task Save_Validates_Find_ResolvesTenant_Clear_Disables()
    {
        var entity = "https://idp.test/" + Guid.NewGuid().ToString("N")[..8];
        await using var s = f.Scope(f.DemoTenantId);
        var saml = s.ServiceProvider.GetRequiredService<SamlSettingsService>();
        await Assert.ThrowsAsync<ValidationException>(() => saml.SaveAsync(entity, "http://idp.test/sso", NewCertPem(), allowHttp: false));   // không https
        await Assert.ThrowsAsync<ValidationException>(() => saml.SaveAsync(entity, "https://idp.test/sso", "không-phải-chứng-chỉ", allowHttp: false));
        await Assert.ThrowsAsync<ValidationException>(() => saml.SaveAsync("", "https://idp.test/sso", NewCertPem(), allowHttp: false));

        await saml.SaveAsync(entity, "https://idp.test/sso", NewCertPem(), allowHttp: false);
        var own = await saml.GetAsync();
        Assert.Equal(entity, own!.EntityId);
        // Tra theo Entity ID (như khi nhận phản hồi từ IdP) ra đúng doanh nghiệp
        await using (var anon = f.Scope(Guid.Empty))
        {
            var found = await anon.ServiceProvider.GetRequiredService<SamlSettingsService>().FindByEntityIdAsync(entity);
            Assert.Equal(f.DemoTenantId, found!.TenantId);
            Assert.Null(await anon.ServiceProvider.GetRequiredService<SamlSettingsService>().FindByEntityIdAsync("https://idp.test/khong-co"));
        }

        // Đăng xuất đơn (SLO) + ký AuthnRequest: tuỳ chọn, phải https; tra theo Entity ID cũng trả về
        Assert.Null(own.SloUrl);
        Assert.False(own.SignRequests);
        await Assert.ThrowsAsync<ValidationException>(() => saml.SaveAsync(entity, "https://idp.test/sso", NewCertPem(), false, default, "http://idp.test/slo"));
        await saml.SaveAsync(entity, "https://idp.test/sso", NewCertPem(), false, default, "https://idp.test/slo", signRequests: true);
        var withSlo = await saml.GetForTenantAsync(f.DemoTenantId);
        Assert.Equal("https://idp.test/slo", withSlo!.SloUrl);
        Assert.True(withSlo.SignRequests);
        Assert.Equal("https://idp.test/slo", (await saml.FindByEntityIdAsync(entity))!.SloUrl);
        await saml.SaveAsync(entity, "https://idp.test/sso", NewCertPem(), allowHttp: false);   // bỏ trống = tắt SLO
        Assert.Null((await saml.GetAsync())!.SloUrl);

        await saml.SaveAsync(entity, "https://idp.test/sso", NewCertPem(), false, default, "https://idp.test/slo", true);
        await saml.ClearAsync();
        Assert.Null(await saml.GetAsync());
        Assert.Null(await saml.FindByEntityIdAsync(entity));
        Assert.Empty(await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<TenantSetting>().AsNoTracking().Where(x => x.Key.StartsWith("saml.") && x.Value != null).ToListAsync());
    }
}

[Collection(DbCollection.Name)]
public class TwoFactorPolicyTests(LmsFixture f)
{
    [Fact]
    public async Task Policy_All_Roles_Off_DecidesRequirement()
    {
        await using var s = f.Scope(f.DemoTenantId);
        var db = s.ServiceProvider.GetRequiredService<DbContext>();
        var auth = s.ServiceProvider.GetRequiredService<AuthService>();
        var settings = s.ServiceProvider.GetRequiredService<ITenantSettings>();
        var an = await db.Set<User>().FirstAsync(u => u.Email == "an@demo.vn");
        var learnerRole = await db.Set<Role>().FirstAsync(r => r.Name == DefaultRoles.Learner);
        var adminRole = await db.Set<Role>().FirstAsync(r => r.Name != DefaultRoles.Learner);
        try
        {
            Assert.False((await auth.GetSecurityContextAsync(an.Id))!.TwoFactorRequired);
            await settings.SetAsync(SettingKeys.Require2fa, "all");
            Assert.True((await auth.GetSecurityContextAsync(an.Id))!.TwoFactorRequired);
            await settings.SetAsync(SettingKeys.Require2fa, "roles");
            await settings.SetAsync(SettingKeys.Require2faRoles, adminRole.Id.ToString());
            Assert.False((await auth.GetSecurityContextAsync(an.Id))!.TwoFactorRequired);   // an chỉ là học viên
            await settings.SetAsync(SettingKeys.Require2faRoles, learnerRole.Id.ToString());
            Assert.True((await auth.GetSecurityContextAsync(an.Id))!.TwoFactorRequired);
            // Đã bật 2FA thì không bị bắt buộc nữa
            an.TwoFactorEnabled = true; await db.SaveChangesAsync();
            Assert.False((await auth.GetSecurityContextAsync(an.Id))!.TwoFactorRequired);
        }
        finally
        {
            an.TwoFactorEnabled = false; await db.SaveChangesAsync();
            await settings.SetAsync(SettingKeys.Require2fa, "off");
            await settings.SetAsync(SettingKeys.Require2faRoles, "");
        }
    }
}

[Collection(DbCollection.Name)]
public class PlanAllocationAndImportTests(LmsFixture f)
{
    [Fact]
    public async Task Allocation_Limits_Lock_AndImportIsAllOrNothing()
    {
        await using var s = f.Scope();
        var plans = s.ServiceProvider.GetRequiredService<TrainingPlanService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var depts = await db.Set<Lms.Modules.Organization.Domain.Department>().Where(d => d.IsActive).OrderBy(d => d.Code).Take(2).ToListAsync();
        Assert.Equal(2, depts.Count);

        var plan = await plans.SavePlanAsync(null, new PlanInput { Year = 2028, Title = "Kế hoạch phân bổ 2028", BudgetAmount = 100_000_000 });
        var item = await plans.SaveItemAsync(plan.Id, null, new PlanItemInput { Title = "Kỹ năng thuyết trình", PlannedMonth = 2, TargetLearners = 5, EstimatedCost = 10_000_000 });

        // Phân bổ: không vượt ngân sách, không âm, đúng phạm vi
        await Assert.ThrowsAsync<ValidationException>(() => plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [depts[0].Id] = 70_000_000, [depts[1].Id] = 40_000_000 }));
        await Assert.ThrowsAsync<ValidationException>(() => plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [Guid.NewGuid()] = 1 }));
        await plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [depts[0].Id] = 60_000_000, [depts[1].Id] = 30_000_000 });
        var opts = await plans.AllocationOptionsAsync(plan.Id);
        Assert.Equal(60_000_000, opts.Single(o => o.Id == depts[0].Id).Allocated);
        await plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [depts[0].Id] = 60_000_000, [depts[1].Id] = 0 });   // 0 = bỏ phân bổ
        Assert.Single((await plans.DetailAsync(plan.Id)).Allocations!);

        await plans.SubmitAsync(plan.Id);
        await Assert.ThrowsAsync<ValidationException>(() => plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [depts[0].Id] = 1 }));   // khoá sau khi gửi duyệt
        await plans.ApproveAsync(plan.Id, null);

        // Chi phí gắn phòng ban: chỉ phòng ban đã phân bổ
        await Assert.ThrowsAsync<ValidationException>(() => plans.AddExpenseAsync(plan.Id, new ExpenseInput { Description = "x", Amount = 1, DepartmentId = depts[1].Id }));
        await plans.AddExpenseAsync(plan.Id, new ExpenseInput { Description = "Thuê phòng", Amount = 5_000_000, DepartmentId = depts[0].Id, SpentOn = new DateOnly(2028, 2, 1) });

        // Nhập file: có một dòng sai → không nhập dòng nào
        var csvBad = "NgayChi,HangMuc,Loai,NoiDung,SoTien,PhongBan\n2028-02-10,Kỹ năng thuyết trình,Giảng viên,Thù lao,\"3.000.000\"," + depts[0].Code + "\n2028-02-11,Hạng mục không có,Khác,Dòng sai,1000,\n";
        var bad = ExpenseImporter.Parse(Lms.SharedKernel.Text.Csv.ParseWithHeader(csvBad));
        Assert.Empty(bad.Errors);
        var ex = await Assert.ThrowsAsync<ValidationException>(() => plans.ImportExpensesAsync(plan.Id, bad.Rows));
        Assert.Contains("Dòng 3", ex.Message);
        Assert.Single((await plans.DetailAsync(plan.Id)).Expenses);

        var csvOk = "NgayChi,HangMuc,Loai,NoiDung,SoTien,PhongBan\n2028-02-10,kỹ năng thuyết trình,Giảng viên,Thù lao,\"3.000.000\"," + depts[0].Code + "\n2028-02-11,,Địa điểm,Thuê hội trường,2000000,\n";
        var ok = ExpenseImporter.Parse(Lms.SharedKernel.Text.Csv.ParseWithHeader(csvOk));
        var res = await plans.ImportExpensesAsync(plan.Id, ok.Rows);
        Assert.Equal(2, res.Imported); Assert.Equal(5_000_000, res.Total);
        var d = await plans.DetailAsync(plan.Id);
        Assert.Equal(10_000_000, d.Summary.Actual);
        var row = d.Allocations!.Single();
        Assert.Equal(60_000_000, row.Allocated); Assert.Equal(8_000_000, row.Spent); Assert.Equal(52_000_000, row.Remaining);
        Assert.Equal(2_000_000, d.UnattributedSpent);
        Assert.Equal(3_000_000, d.Items.Single().Actual);
    }
}

[Collection(DbCollection.Name)]
public class RoiTests(LmsFixture f)
{
    [Fact]
    public async Task CourseReport_Roi_UsesPlanExpensesOfThatCourse()
    {
        await using var s = f.Scope();
        var plans = s.ServiceProvider.GetRequiredService<TrainingPlanService>();
        var ev = s.ServiceProvider.GetRequiredService<EvaluationService>();
        var courseId = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Course>().Where(c => c.Code != "KN-01").OrderByDescending(c => c.Code).Select(c => c.Id).FirstAsync();   // khoá khác KN-01 (đã dùng ở test đánh giá)
        var before = (await ev.CourseReportAsync(courseId)).Roi!;
        Assert.Equal(0, before.Cost);

        var plan = await plans.SavePlanAsync(null, new PlanInput { Year = 2031, Title = "KH ROI", BudgetAmount = 50_000_000 });
        var item = await plans.SaveItemAsync(plan.Id, null, new PlanItemInput { Title = "Khoá có ROI", CourseId = courseId, PlannedMonth = 1, EstimatedCost = 10_000_000 });
        await plans.SubmitAsync(plan.Id); await plans.ApproveAsync(plan.Id, null);
        await plans.AddExpenseAsync(plan.Id, new ExpenseInput { ItemId = item.Id, Description = "Chi phí khoá", Amount = 10_000_000, SpentOn = new DateOnly(2031, 1, 5) });
        await plans.AddExpenseAsync(plan.Id, new ExpenseInput { Description = "Chi phí chung (không tính vào khoá)", Amount = 99_000_000 / 3, SpentOn = new DateOnly(2031, 1, 6) });

        await Assert.ThrowsAsync<ValidationException>(() => ev.SaveMetricAsync(courseId, null, new MetricInput { Name = "Âm", Baseline = 1, Target = 2, ValuePerUnit = -1 }));
        await ev.SaveMetricAsync(courseId, null, new MetricInput { Name = "Sự cố ROI", Baseline = 10, Target = 2, Actual = 4, ValuePerUnit = 5_000_000 });
        await ev.SaveMetricAsync(courseId, null, new MetricInput { Name = "Chưa quy đổi", Baseline = 1, Target = 5, Actual = 2 });
        var roi = (await ev.CourseReportAsync(courseId)).Roi!;
        Assert.Equal(10_000_000, roi.Cost);
        Assert.Equal(30_000_000, roi.Benefit);
        Assert.Equal(200m, roi.RoiPercent);
        Assert.Equal(before.MetricsMissingValue + 1, roi.MetricsMissingValue);
    }
}

[Collection(DbCollection.Name)]
public class XapiStatementTests(LmsFixture f)
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
    private static string St(Guid id, string verb, string obj, string ts) =>
        $$$"""{"id":"{{{id}}}","actor":{"mbox":"mailto:x@demo.vn"},"verb":{"id":"{{{verb}}}"},"object":{"id":"{{{obj}}}"},"timestamp":"{{{ts}}}"}""";

    [Fact]
    public async Task Query_Filters_Paginates_Voids_AndDetectsConflict()
    {
        var learner = await f.DemoUserAsync("cuong@demo.vn");
        var other = await f.DemoUserAsync("dung@demo.vn");
        var act = "urn:test:" + Guid.NewGuid().ToString("N");
        var ids = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        await using var s = f.Scope();
        var x = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.XapiService>();
        for (var i = 0; i < 5; i++)
            await x.StoreAsync(learner.Id, J(St(ids[i], i % 2 == 0 ? "http://adlnet.gov/expapi/verbs/experienced" : "http://adlnet.gov/expapi/verbs/answered", act, $"2026-03-0{i + 1}T10:00:00Z")), null);
        await x.StoreAsync(other.Id, J(St(Guid.NewGuid(), "http://adlnet.gov/expapi/verbs/experienced", act, "2026-03-09T10:00:00Z")), null);

        // Lọc theo hoạt động: chỉ thấy của mình; mới nhất trước
        var (all, none) = await x.QueryAsync(learner.Id, new Lms.Modules.Learning.Packages.StatementFilter(Activity: act, Limit: 50));
        Assert.Equal(5, all.Count); Assert.Null(none);
        Assert.Equal(ids[4], all[0].StatementId);
        // Phân trang bằng con trỏ, tăng dần
        var seen = new List<Guid>(); string? cursor = null;
        do
        {
            var (page, next) = await x.QueryAsync(learner.Id, new Lms.Modules.Learning.Packages.StatementFilter(Activity: act, Ascending: true, Limit: 2, Cursor: cursor));
            Assert.True(page.Count <= 2); seen.AddRange(page.Select(p => p.StatementId)); cursor = next;
        } while (cursor is not null);
        Assert.Equal(ids, seen);
        // Lọc verb và khoảng thời gian
        Assert.Equal(3, (await x.QueryAsync(learner.Id, new(Activity: act, Verb: "http://adlnet.gov/expapi/verbs/experienced"))).Items.Count);
        Assert.Equal(2, (await x.QueryAsync(learner.Id, new(Activity: act, Since: new DateTime(2026, 3, 3, 10, 0, 0, DateTimeKind.Utc), Until: new DateTime(2026, 3, 5, 10, 0, 0, DateTimeKind.Utc)))).Items.Count);

        // Gửi lại đúng statement: bỏ qua; cùng id khác nội dung: 409
        await x.StoreAsync(learner.Id, J(St(ids[0], "http://adlnet.gov/expapi/verbs/experienced", act, "2026-03-01T10:00:00Z")), null);
        Assert.Equal(5, (await x.QueryAsync(learner.Id, new(Activity: act))).Items.Count);
        await Assert.ThrowsAsync<ConflictException>(() => x.StoreAsync(learner.Id, J(St(ids[0], "http://adlnet.gov/expapi/verbs/failed", act, "2026-03-01T10:00:00Z")), null));

        // Vô hiệu: ẩn khỏi truy vấn, vẫn lấy được bằng voided; không vô hiệu của người khác, không vô hiệu statement vô hiệu
        var voidId = Guid.NewGuid();
        await x.StoreAsync(learner.Id, J($$$"""{"id":"{{{voidId}}}","actor":{"mbox":"mailto:x@demo.vn"},"verb":{"id":"http://adlnet.gov/expapi/verbs/voided"},"object":{"objectType":"StatementRef","id":"{{{ids[1]}}}"}}"""), null);
        Assert.DoesNotContain(ids[1], (await x.QueryAsync(learner.Id, new(Activity: act))).Items.Select(i => i.StatementId));
        Assert.Null(await x.GetAsync(ids[1]));
        Assert.NotNull(await x.GetAsync(ids[1], voided: true));
        await Assert.ThrowsAsync<ValidationException>(() => x.StoreAsync(other.Id, J($$$"""{"actor":{"mbox":"mailto:y@demo.vn"},"verb":{"id":"http://adlnet.gov/expapi/verbs/voided"},"object":{"objectType":"StatementRef","id":"{{{ids[2]}}}"}}"""), null));
        await Assert.ThrowsAsync<ValidationException>(() => x.StoreAsync(learner.Id, J($$$"""{"actor":{"mbox":"mailto:x@demo.vn"},"verb":{"id":"http://adlnet.gov/expapi/verbs/voided"},"object":{"objectType":"StatementRef","id":"{{{voidId}}}"}}"""), null));
    }
}

[Collection(DbCollection.Name)]
public class PushPreferenceTests(LmsFixture f)
{
    [Fact]
    public async Task OptOut_SkipsPushForThatKind_ButKeepsBell()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var push = FakePush.Instance;
        await using var s = f.Scope();
        var prefs = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.PushPreferenceService>();
        var n = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.NotificationService>();
        EmailTemplateData T(string k) => new(k, new Dictionary<string, string?>());
        int Count(string title) { lock (push.Queued) return push.Queued.Count(q => q.Title == title); }

        await n.NotifyAsync(cuong.Id, "pp-1", "x", null, false, T(EmailKinds.CertificateIssued));
        Assert.Equal(1, Count("pp-1"));                                    // mặc định nhận push

        await prefs.SetEnabledAsync(cuong.Id, Lms.Modules.Engagement.Application.PushPreferenceService.Kinds.Select(k => k.Code).Where(c => c != EmailKinds.CertificateIssued));
        await n.NotifyAsync(cuong.Id, "pp-2", "x", null, false, T(EmailKinds.CertificateIssued));
        await n.NotifyAsync(cuong.Id, "pp-3", "x", null, false, T(EmailKinds.ExamGraded));
        Assert.Equal(0, Count("pp-2"));                                    // loại đã tắt → không push
        Assert.Equal(1, Count("pp-3"));                                    // loại khác vẫn push
        Assert.Contains(await n.RecentAsync(cuong.Id, 20), x => x.Title == "pp-2");   // chuông vẫn có

        await Assert.ThrowsAsync<ValidationException>(() => prefs.SetEnabledAsync(cuong.Id, ["khong.co"]));
        await prefs.SetEnabledAsync(cuong.Id, Lms.Modules.Engagement.Application.PushPreferenceService.Kinds.Select(k => k.Code));   // bật lại tất cả
        Assert.Empty(await prefs.OptedOutAsync(cuong.Id));
    }
}

[Collection(DbCollection.Name)]
public class CertificateExpiryTests(LmsFixture f)
{
    [Fact]
    public async Task NotifyExpiring_SendsEachLevelOnce_SkipsRenewedAndRevoked()
    {
        var user = await f.DemoUserAsync("dung@demo.vn");
        await using var s = f.Scope();
        var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
        var n = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.NotificationService>();
        var now = DateTime.UtcNow;
        var src = Guid.NewGuid();
        var soon = await certs.IssueAsync(user.Id, CertificateSource.Course, src, Guid.NewGuid(), "CC-sap-het-han", 90, now.AddDays(20));
        var far = await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "CC-con-lau", 90, now.AddDays(200));
        var revoked = await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "CC-thu-hoi", 90, now.AddDays(5));
        await certs.RevokeAsync(revoked.Id, "kiểm thử");
        async Task<int> Count(string title) => (await n.RecentAsync(user.Id, 200)).Count(x => x.Title == title && x.Message.Contains("\"CC-sap-het-han\""));

        await certs.NotifyExpiringAsync();
        Assert.Equal(1, await Count("Chứng chỉ sắp hết hạn"));
        await certs.NotifyExpiringAsync();                                  // chạy lại: không gửi trùng
        Assert.Equal(1, await Count("Chứng chỉ sắp hết hạn"));
        Assert.DoesNotContain(await n.RecentAsync(user.Id, 200), x => (x.Title == "Chứng chỉ sắp hết hạn" || x.Title == "Chứng chỉ đã hết hạn") && (x.Message.Contains("CC-con-lau") || x.Message.Contains("CC-thu-hoi")));

        // đã có chứng chỉ mới hơn cùng nguồn (đào tạo lại) → qua mức tiếp theo không nhắc nữa
        var db = s.ServiceProvider.GetRequiredService<DbContext>();
        var row = await db.Set<Certificate>().FirstAsync(c => c.Id == soon.Id);
        row.ExpiresAt = now.AddDays(3); await db.SaveChangesAsync();
        await certs.IssueAsync(user.Id, CertificateSource.Course, src, Guid.NewGuid(), "CC-sap-het-han", 95, now.AddDays(400));
        await certs.NotifyExpiringAsync();
        Assert.Equal(1, await Count("Chứng chỉ sắp hết hạn"));
        Assert.Equal(2, (await db.Set<Certificate>().FirstAsync(c => c.Id == soon.Id)).ExpiryNoticeLevel);   // mức đã ghi nhận, không nhắc lại
    }
}

[Collection(DbCollection.Name)]
public class TrainingRequestTests(LmsFixture f)
{
    [Fact]
    public async Task Request_Submit_Approve_Enrolls_AndRecordsExpense_WithAuthorization()
    {
        var em = await f.DemoUserAsync("em@demo.vn");
        var boss = await f.DemoUserAsync("truongphong.it@demo.vn");
        var other = await f.DemoUserAsync("giangvien@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var svc = s.ServiceProvider.GetRequiredService<TrainingRequestService>();
        var plans = s.ServiceProvider.GetRequiredService<TrainingPlanService>();
        var emRow = await db.Set<Lms.Modules.Organization.Domain.User>().SingleAsync(u => u.Id == em.Id);
        var oldManager = emRow.ManagerId; emRow.ManagerId = boss.Id; await db.SaveChangesAsync();
        var course = await db.Set<Lms.Modules.Learning.Domain.Course>().Where(c => c.Status == Lms.Modules.Learning.Domain.CourseStatus.Published).OrderBy(c => c.Title).FirstAsync();
        db.RemoveRange(db.Set<Enrollment>().Where(e => e.UserId == em.Id && e.CourseId == course.Id && e.Status == EnrollmentStatus.NotStarted)); await db.SaveChangesAsync();
        try
        {
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(em.Id, new TrainingRequestInput { Title = "", Reason = "x" }));
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(em.Id, new TrainingRequestInput { Title = "A", Reason = "x", Url = "javascript:alert(1)" }));
            var r = await svc.SubmitAsync(em.Id, new TrainingRequestInput { Title = "Khoá PMP bên ngoài", Reason = "Dự án mới", EstimatedCost = 12_000_000, CourseId = course.Id });
            Assert.Equal(boss.Id, r.ManagerId);
            Assert.Contains(await svc.PendingForAsync(boss.Id, false), x => x.Request.Id == r.Id);
            Assert.DoesNotContain(await svc.PendingForAsync(other.Id, false), x => x.Request.Id == r.Id);

            // Chỉ quản lý (hoặc quyền đào tạo) mới duyệt; không tự duyệt
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DecideAsync(other.Id, false, r.Id, true, null, null, null));
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DecideAsync(em.Id, true, r.Id, true, null, null, null));
            await Assert.ThrowsAsync<ValidationException>(() => svc.DecideAsync(boss.Id, false, r.Id, false, " ", null, null));   // từ chối phải có lý do

            var plan = await plans.SavePlanAsync(null, new PlanInput { Year = 2029, Title = "KH đề xuất 2029", BudgetAmount = 100_000_000 });
            if (emRow.DepartmentId is { } dept) await plans.SaveAllocationsAsync(plan.Id, new Dictionary<Guid, decimal> { [dept] = 50_000_000 });
            await plans.SaveItemAsync(plan.Id, null, new PlanItemInput { Title = "Đào tạo ngoài", PlannedMonth = 3, TargetLearners = 1, EstimatedCost = 10_000_000 });
            await plans.SubmitAsync(plan.Id); await plans.ApproveAsync(plan.Id, null);

            await svc.DecideAsync(boss.Id, false, r.Id, true, "Đồng ý", plan.Id, 10_000_000);
            var done = (await svc.MineAsync(em.Id)).Single(x => x.Request.Id == r.Id).Request;
            Assert.Equal(TrainingRequestStatus.Approved, done.Status);
            Assert.Equal(10_000_000, done.EstimatedCost);
            Assert.NotNull(done.ExpenseId);
            Assert.Contains(await db.Set<Enrollment>().Where(e => e.UserId == em.Id).ToListAsync(), e => e.CourseId == course.Id);
            var exp = await db.Set<TrainingExpense>().SingleAsync(x => x.Id == done.ExpenseId);
            Assert.Equal(10_000_000, exp.Amount); Assert.Equal(plan.Id, exp.PlanId);
            if (emRow.DepartmentId is { } d2) Assert.Equal(d2, exp.DepartmentId);
            await Assert.ThrowsAsync<ValidationException>(() => svc.DecideAsync(boss.Id, false, r.Id, true, null, null, null));   // đã xử lý
            await Assert.ThrowsAsync<ValidationException>(() => svc.CancelAsync(em.Id, r.Id));

            var r2 = await svc.SubmitAsync(em.Id, new TrainingRequestInput { Title = "Hội thảo", Reason = "x" });
            await svc.CancelAsync(em.Id, r2.Id);
            await Assert.ThrowsAsync<NotFoundException>(() => svc.CancelAsync(other.Id, r2.Id));
        }
        finally { emRow.ManagerId = oldManager; await db.SaveChangesAsync(); }
    }
}

[Collection(DbCollection.Name)]
public class WebhookTests(LmsFixture f)
{
    [Fact]
    public async Task Event_Queued_Signed_Delivered_RetriedAndDisabled()
    {
        var fake = FakeWebhookTransport.Instance;
        var user = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var wh = s.ServiceProvider.GetRequiredService<WebhookService>();
        var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
        await Assert.ThrowsAsync<ValidationException>(() => wh.CreateAsync(new WebhookInput("x", "http://169.254.169.254/", null)));
        var (ep, secret) = await wh.CreateAsync(new WebhookInput("ERP kiểm thử", "https://erp.example.test/hook", [WebhookRules.CertificateIssued]));
        var other = (await wh.CreateAsync(new WebhookInput("Chỉ thi", "https://other.example.test/hook", [WebhookRules.ExamPassed]))).Endpoint;
        try
        {
            lock (fake.Sent) fake.Sent.Clear();
            fake.StatusCode = 200;
            await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "CC-webhook", 88, null);
            Assert.Equal(1, await wh.DeliverDueAsync());                       // chỉ địa chỉ đăng ký certificate.issued
            var sent = fake.Sent.Single();
            Assert.Equal("https://erp.example.test/hook", sent.Url);
            Assert.Equal("certificate.issued", sent.Headers["X-Lms-Event"]);
            var ts = long.Parse(sent.Headers["X-Lms-Timestamp"]);
            Assert.Equal(WebhookRules.Sign(secret, ts, sent.Body), sent.Headers["X-Lms-Signature"]);   // chữ ký khớp nội dung
            Assert.Contains("\"title\":\"CC-webhook\"", sent.Body);
            Assert.Contains("an@demo.vn", sent.Body);
            Assert.Equal(WebhookDeliveryStatus.Delivered, (await wh.RecentAsync(ep.Id)).First().Status);

            // Máy chủ nhận lỗi → thử lại theo lịch, hết lượt → Failed
            fake.StatusCode = 500;
            await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "CC-webhook-2", 80, null);
            Assert.Equal(1, await wh.DeliverDueAsync());
            var d = (await wh.RecentAsync(ep.Id)).First(x => x.Payload.Contains("CC-webhook-2"));
            Assert.Equal(WebhookDeliveryStatus.Pending, d.Status);
            Assert.True(d.NextAttemptAt > DateTime.UtcNow);                   // chưa đến hạn thử lại
            Assert.Equal(0, await wh.DeliverDueAsync());
            await wh.RetryAsync(d.Id);
            fake.StatusCode = 200;
            Assert.Equal(1, await wh.DeliverDueAsync());
            Assert.Equal(WebhookDeliveryStatus.Delivered, (await wh.RecentAsync(ep.Id)).First(x => x.Id == d.Id).Status);

            var ping = await wh.PingAsync(ep.Id);
            Assert.Equal(WebhookDeliveryStatus.Delivered, ping.Status);
            await wh.SetActiveAsync(ep.Id, false);
            lock (fake.Sent) fake.Sent.Clear();
            await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "CC-webhook-3", 70, null);
            Assert.Equal(0, await wh.DeliverDueAsync());                       // đã tắt: không xếp hàng
        }
        finally { await wh.DeleteAsync(ep.Id); await wh.DeleteAsync(other.Id); }
    }
}

[Collection(DbCollection.Name)]
public class ClassroomSessionTests(LmsFixture f)
{
    [Fact]
    public async Task SelfRegister_Waitlist_Promote_Approval_QrCheckIn_Rating()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var boss = await f.DemoUserAsync("truongphong.it@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<SessionService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var cRow = await db.Set<Lms.Modules.Organization.Domain.User>().SingleAsync(u => u.Id == cuong.Id);
        var oldMgr = cRow.ManagerId;
        VirtualSession? session = null;
        try
        {
            session = await svc.SaveAsync(null, new SessionInput { Title = "Lớp tập trung kiểm thử", StartAtUtc = DateTime.UtcNow.AddMinutes(10), DurationMinutes = 90, Capacity = 1, SelfRegistration = true, Location = "Phòng A" });
            Assert.False(string.IsNullOrEmpty(session.CheckInSecret));

            Assert.Equal(AttendeeStatus.Confirmed, await svc.RegisterAsync(an.Id, session.Id));
            Assert.Equal(AttendeeStatus.Waitlist, await svc.RegisterAsync(binh.Id, session.Id));      // lớp đầy → danh sách chờ
            await Assert.ThrowsAsync<ValidationException>(() => svc.RegisterAsync(an.Id, session.Id));  // không đăng ký hai lần
            var open = (await svc.OpenSessionsAsync(binh.Id)).Single(o => o.Session.Id == session.Id);
            Assert.Equal(0, open.Free); Assert.Equal(1, open.WaitlistPosition);

            await svc.UnregisterAsync(an.Id, session.Id);                                              // nhả chỗ → Bình được xác nhận
            Assert.Equal(AttendeeStatus.Confirmed, (await svc.AttendeesAsync(session.Id)).Single(a => a.UserId == binh.Id).Status);

            // QR: chưa quét được khi sai mã; đúng mã và đã xác nhận chỗ thì điểm danh
            await Assert.ThrowsAsync<ValidationException>(() => svc.CheckInAsync(binh.Id, session.Id, "000000"));
            var code = await svc.CurrentCheckInCodeAsync(session.Id);
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.CheckInAsync(an.Id, session.Id, code));   // An đã huỷ, không có trong lớp
            await svc.CheckInAsync(binh.Id, session.Id, code);
            Assert.True((await svc.AttendeesAsync(session.Id)).Single(a => a.UserId == binh.Id).Attended);

            // Đánh giá: chỉ người đã điểm danh
            await Assert.ThrowsAsync<ValidationException>(() => svc.RateAsync(binh.Id, session.Id, 9, null, null));
            await svc.RateAsync(binh.Id, session.Id, 5, 4, "Rất tốt");
            var fb = await svc.FeedbackAsync(session.Id);
            Assert.Equal(1, fb.Responses); Assert.Equal(5, fb.AvgRating); Assert.Equal(4, fb.AvgInstructorRating);

            // Lớp cần duyệt: đăng ký → chờ duyệt, chỉ quản lý duyệt được
            cRow.ManagerId = boss.Id; await db.SaveChangesAsync();
            var s2 = await svc.SaveAsync(null, new SessionInput { Title = "Lớp cần duyệt", StartAtUtc = DateTime.UtcNow.AddDays(3), Capacity = 5, SelfRegistration = true, RequireApproval = true });
            Assert.Equal(AttendeeStatus.PendingApproval, await svc.RegisterAsync(cuong.Id, s2.Id));
            Assert.Contains(await svc.PendingApprovalsAsync(boss.Id, false), p => p.Row.UserId == cuong.Id);
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DecideRegistrationAsync(an.Id, false, s2.Id, cuong.Id, true));
            await svc.DecideRegistrationAsync(boss.Id, false, s2.Id, cuong.Id, true);
            Assert.Equal(AttendeeStatus.Confirmed, (await svc.AttendeesAsync(s2.Id)).Single().Status);
            await svc.CancelAsync(s2.Id);
        }
        finally { cRow.ManagerId = oldMgr; await db.SaveChangesAsync(); if (session is not null) await svc.CancelAsync(session.Id); }
    }
}

[Collection(DbCollection.Name)]
public class InstructorTests(LmsFixture f)
{
    [Fact]
    public async Task Profile_Conflict_Rating_AndCostRecordedOnce()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var gv = await f.DemoUserAsync("giangvien@demo.vn");
        await using var s = f.Scope();
        var ins = s.ServiceProvider.GetRequiredService<InstructorService>();
        var sessions = s.ServiceProvider.GetRequiredService<SessionService>();
        var plans = s.ServiceProvider.GetRequiredService<TrainingPlanService>();
        await Assert.ThrowsAsync<ValidationException>(() => ins.SaveAsync(null, new InstructorInput { FullName = "Nội bộ thiếu tài khoản", Kind = InstructorKind.Internal }));
        var ext = await ins.SaveAsync(null, new InstructorInput { Kind = InstructorKind.External, FullName = "Thầy Ngoài", Organization = "Công ty ABC", HourlyRate = 1_000_000 });
        var internalProf = await ins.SaveAsync(null, new InstructorInput { Kind = InstructorKind.Internal, UserId = gv.Id, FullName = "GV nội bộ", HourlyRate = 200_000 });
        await Assert.ThrowsAsync<ValidationException>(() => ins.SaveAsync(null, new InstructorInput { Kind = InstructorKind.Internal, UserId = gv.Id, FullName = "Trùng tài khoản" }));
        var nowTicks = DateTime.UtcNow.Ticks; var baseTime = new DateTime(nowTicks - nowTicks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);   // làm tròn phút như dữ liệu nhập thật
        var created = new List<Guid>();
        try
        {
            var past = await sessions.SaveAsync(null, new SessionInput { Title = "Buổi đã dạy", StartAtUtc = baseTime.AddMinutes(-2 * 1440), DurationMinutes = 90, InstructorProfileId = ext.Id });
            created.Add(past.Id);
            var future = await sessions.SaveAsync(null, new SessionInput { Title = "Buổi sắp tới", StartAtUtc = baseTime.AddMinutes(5 * 1440), DurationMinutes = 60, InstructorProfileId = ext.Id });
            created.Add(future.Id);
            // Trùng giờ với buổi sắp tới → từ chối; liền kề thì được
            await Assert.ThrowsAsync<ValidationException>(() => sessions.SaveAsync(null, new SessionInput { Title = "Trùng", StartAtUtc = future.StartAt.AddMinutes(30), DurationMinutes = 60, InstructorProfileId = ext.Id }));
            var adjacent = await sessions.SaveAsync(null, new SessionInput { Title = "Liền kề", StartAtUtc = future.StartAt.AddMinutes(60), DurationMinutes = 60, InstructorProfileId = ext.Id });
            created.Add(adjacent.Id);
            // Sửa chính buổi đó không tự coi là trùng
            await sessions.SaveAsync(future.Id, new SessionInput { Title = "Buổi sắp tới", StartAtUtc = future.StartAt, DurationMinutes = 60, InstructorProfileId = ext.Id });
            // Hồ sơ nội bộ gắn tài khoản → InstructorId tự điền
            var withProfile = await sessions.SaveAsync(null, new SessionInput { Title = "Của GV nội bộ", StartAtUtc = baseTime.AddMinutes(9 * 1440), InstructorProfileId = internalProf.Id });
            created.Add(withProfile.Id);
            Assert.Equal(gv.Id, withProfile.InstructorId);

            // Đánh giá giảng viên từ người tham dự
            await sessions.AddAttendeesAsync(past.Id, [an.Id]);
            await sessions.MarkAttendanceAsync(past.Id, [an.Id]);
            await sessions.RateAsync(an.Id, past.Id, 5, 4, null);
            var detail = await ins.DetailAsync(ext.Id);
            var row = Assert.Single(detail.Past);
            Assert.Equal(1.5, row.Hours); Assert.Equal(1_500_000, row.Cost); Assert.Equal(4, row.AvgRating);
            Assert.Equal(2, detail.Upcoming.Count);
            var listed = (await ins.ListAsync()).Single(r => r.Profile.Id == ext.Id);
            Assert.Equal(1, listed.Sessions); Assert.Equal(1_500_000, listed.Cost);

            // Ghi chi phí vào kế hoạch: chỉ một lần, chỉ buổi đã diễn ra
            var plan = await plans.SavePlanAsync(null, new PlanInput { Year = 2031, Title = "KH giảng viên", BudgetAmount = 10_000_000 });
            await plans.SaveItemAsync(plan.Id, null, new PlanItemInput { Title = "Hạng mục", PlannedMonth = 1, TargetLearners = 1, EstimatedCost = 1 });
            await plans.SubmitAsync(plan.Id); await plans.ApproveAsync(plan.Id, null);
            await Assert.ThrowsAsync<ValidationException>(() => ins.RecordCostAsync(future.Id, plan.Id));
            await ins.RecordCostAsync(past.Id, plan.Id);
            await Assert.ThrowsAsync<ValidationException>(() => ins.RecordCostAsync(past.Id, plan.Id));
            var d = await plans.DetailAsync(plan.Id);
            Assert.Contains(d.Expenses, e => e.Amount == 1_500_000 && e.Category == ExpenseCategory.Instructor);
        }
        finally { foreach (var id in created) await sessions.CancelAsync(id); }
    }
}

[Collection(DbCollection.Name)]
public class CompetencyTests(LmsFixture f)
{
    [Fact]
    public async Task Matrix_Gap_Suggestions_AssessmentAndAuthorization()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var boss = await f.DemoUserAsync("truongphong.it@demo.vn");
        var other = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<CompetencyService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var courses = await db.Set<Lms.Modules.Learning.Domain.Course>().Where(c => c.Status == Lms.Modules.Learning.Domain.CourseStatus.Published).OrderBy(c => c.Title).Take(2).ToListAsync();
        Assert.Equal(2, courses.Count);
        var jt = new Lms.Modules.Organization.Domain.JobTitle { Code = "TEST-JT", Name = "Chức danh kiểm thử năng lực" };
        db.Add(jt); await db.SaveChangesAsync();
        var uRow = await db.Set<Lms.Modules.Organization.Domain.User>().SingleAsync(u => u.Id == cuong.Id);
        var (oldJt, oldMgr) = (uRow.JobTitleId, uRow.ManagerId);
        uRow.JobTitleId = jt.Id; uRow.ManagerId = boss.Id; await db.SaveChangesAsync();
        Competency? comp = null;
        try
        {
            await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(null, new CompetencyInput { Code = "", Name = "x" }));
            comp = await svc.SaveAsync(null, new CompetencyInput { Code = "test-pm", Name = "Quản lý dự án (kiểm thử)" });
            Assert.Equal("TEST-PM", comp.Code);
            await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(null, new CompetencyInput { Code = "TEST-PM", Name = "Trùng mã" }));
            await Assert.ThrowsAsync<ValidationException>(() => svc.SetCourseLinksAsync(comp.Id, new Dictionary<Guid, int> { [courses[0].Id] = 9 }));
            await svc.SetCourseLinksAsync(comp.Id, new Dictionary<Guid, int> { [courses[0].Id] = 2, [courses[1].Id] = 4 });
            await svc.SaveMatrixAsync(new Dictionary<(Guid, Guid), int> { [(jt.Id, comp.Id)] = 4 });
            Assert.Equal(4, (await svc.MatrixAsync()).Required[(jt.Id, comp.Id)]);

            var p = (await svc.ProfileAsync(cuong.Id)).Items.Single(i => i.Competency.Id == comp.Id);
            Assert.Equal((4, 0, 4), (p.Required, p.Effective, p.Gap));
            Assert.Equal(courses[1].Id, p.Suggestions[0].CourseId);               // khoá đạt đủ cấp 4 đứng đầu

            // Đánh giá: chỉ quản lý của người đó
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.AssessAsync(other.Id, false, cuong.Id, comp.Id, 3, null));
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.AssessAsync(cuong.Id, false, cuong.Id, comp.Id, 5, null));
            await Assert.ThrowsAsync<ValidationException>(() => svc.AssessAsync(boss.Id, false, cuong.Id, comp.Id, 6, null));
            await svc.AssessAsync(boss.Id, false, cuong.Id, comp.Id, 3, "Đã chủ trì 2 dự án");
            p = (await svc.ProfileAsync(cuong.Id)).Items.Single(i => i.Competency.Id == comp.Id);
            Assert.Equal((3, 1), (p.Effective, p.Gap));
            Assert.Equal([courses[1].Id], p.Suggestions.Select(x => x.CourseId));  // khoá cấp 2 không còn nâng được

            // Hoàn thành khoá cấp 4 → đủ yêu cầu
            db.Add(new Lms.Modules.Learning.Domain.CourseCompletion { UserId = cuong.Id, CourseId = courses[1].Id, EnrollmentId = Guid.NewGuid(), CompletedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            p = (await svc.ProfileAsync(cuong.Id)).Items.Single(i => i.Competency.Id == comp.Id);
            Assert.Equal((4, 0), (p.Effective, p.Gap));
            Assert.Contains(await svc.TeamGapsAsync(boss.Id, false), r => r.UserId == cuong.Id && r.Required >= 1 && r.TotalGap == 0);
            Assert.DoesNotContain(await svc.TeamGapsAsync(other.Id, false), r => r.UserId == cuong.Id);
        }
        finally
        {
            db.RemoveRange(db.Set<Lms.Modules.Learning.Domain.CourseCompletion>().Where(c => c.UserId == cuong.Id && c.EnrollmentId != Guid.Empty && c.CourseId == courses[1].Id && c.CertificateId == null && c.Cycle == 0 && c.Score == null && c.CompletedAt > DateTime.UtcNow.AddMinutes(-5)));
            if (comp is not null)
            {
                db.RemoveRange(db.Set<UserCompetency>().Where(x => x.CompetencyId == comp.Id)); db.RemoveRange(db.Set<JobTitleCompetency>().Where(x => x.CompetencyId == comp.Id));
                db.RemoveRange(db.Set<CompetencyCourse>().Where(x => x.CompetencyId == comp.Id)); db.RemoveRange(db.Set<Competency>().Where(x => x.Id == comp.Id));
            }
            uRow.JobTitleId = oldJt; uRow.ManagerId = oldMgr; await db.SaveChangesAsync();
            db.Remove(await db.Set<Lms.Modules.Organization.Domain.JobTitle>().SingleAsync(j => j.Id == jt.Id)); await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class DevelopmentPlanTests(LmsFixture f)
{
    [Fact]
    public async Task Idp_Goals_FromGaps_Submit_Approve_AutoProgress()
    {
        var em = await f.DemoUserAsync("em@demo.vn");
        var boss = await f.DemoUserAsync("truongphong.it@demo.vn");
        var other = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<DevelopmentPlanService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var row = await db.Set<Lms.Modules.Organization.Domain.User>().SingleAsync(u => u.Id == em.Id);
        var oldMgr = row.ManagerId; row.ManagerId = boss.Id; await db.SaveChangesAsync();
        var course = await db.Set<Lms.Modules.Learning.Domain.Course>().Where(c => c.Status == Lms.Modules.Learning.Domain.CourseStatus.Published).OrderBy(c => c.Title).FirstAsync();
        var year = 2033;
        try
        {
            var plan = await svc.GetOrCreateAsync(em.Id, year);
            Assert.Equal(plan.Id, (await svc.GetOrCreateAsync(em.Id, year)).Id);                   // không tạo trùng
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(em.Id, plan.Id));  // chưa có mục tiêu
            await Assert.ThrowsAsync<NotFoundException>(() => svc.AddGoalAsync(other.Id, plan.Id, new GoalInput { Title = "x" }));   // không sửa kế hoạch của người khác
            var g1 = await svc.AddGoalAsync(em.Id, plan.Id, new GoalInput { Title = "Học khoá bảo mật", CourseId = course.Id });
            await svc.AddGoalAsync(em.Id, plan.Id, new GoalInput { Title = "Đọc sách" });
            await svc.SubmitAsync(em.Id, plan.Id);
            await Assert.ThrowsAsync<ValidationException>(() => svc.AddGoalAsync(em.Id, plan.Id, new GoalInput { Title = "Sau khi gửi" }));   // khoá khi chờ duyệt
            Assert.Contains(await svc.PendingForAsync(boss.Id, false), v => v.Plan.Id == plan.Id);
            Assert.DoesNotContain(await svc.PendingForAsync(other.Id, false), v => v.Plan.Id == plan.Id);

            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DecideAsync(other.Id, false, plan.Id, true, null));
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DecideAsync(em.Id, true, plan.Id, true, null));
            await Assert.ThrowsAsync<ValidationException>(() => svc.DecideAsync(boss.Id, false, plan.Id, false, ""));
            await svc.DecideAsync(boss.Id, false, plan.Id, false, "Thêm mục tiêu kỹ năng mềm");           // trả lại
            await svc.AddGoalAsync(em.Id, plan.Id, new GoalInput { Title = "Kỹ năng thuyết trình" });       // sửa được và về Nháp
            await svc.SubmitAsync(em.Id, plan.Id);
            await svc.DecideAsync(boss.Id, false, plan.Id, true, null);
            Assert.Equal(DevelopmentPlanStatus.Approved, (await svc.ViewAsync(plan.Id)).Plan.Status);

            // Tiến độ: tự cập nhật theo khoá học; cập nhật tay vẫn được sau khi duyệt
            await svc.UpdateProgressAsync(em.Id, plan.Id, g1.Id, DevelopmentGoalStatus.InProgress, "Đang học");
            Assert.Equal(DevelopmentGoalStatus.InProgress, (await svc.ViewAsync(plan.Id)).Goals.Single(g => g.Goal.Id == g1.Id).EffectiveStatus);
            db.Add(new Lms.Modules.Learning.Domain.CourseCompletion { UserId = em.Id, CourseId = course.Id, EnrollmentId = Guid.NewGuid(), CompletedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var v = await svc.ViewAsync(plan.Id);
            Assert.Equal(DevelopmentGoalStatus.Done, v.Goals.Single(g => g.Goal.Id == g1.Id).EffectiveStatus);
            Assert.Equal(1, v.Done); Assert.Equal(3, v.Active);
        }
        finally
        {
            db.RemoveRange(db.Set<Lms.Modules.Learning.Domain.CourseCompletion>().Where(c => c.UserId == em.Id && c.CourseId == course.Id && c.CompletedAt > DateTime.UtcNow.AddMinutes(-5) && c.Score == null && c.CertificateId == null));
            db.RemoveRange(db.Set<DevelopmentPlan>().Where(p => p.UserId == em.Id && p.Year == year));
            row.ManagerId = oldMgr; await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class SurveyTests(LmsFixture f)
{
    [Fact]
    public async Task Survey_Audience_Anonymity_Results_AndClose()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.SurveyService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var created = new List<Guid>();
        try
        {
            var sv = await svc.SaveAsync(null, new Lms.Modules.Engagement.Application.SurveyInput { Title = "Khảo sát gắn kết kiểm thử", Anonymous = true, IsEngagement = true });
            created.Add(sv.Id);
            await Assert.ThrowsAsync<ValidationException>(() => svc.OpenAsync(sv.Id));                                                    // chưa có câu hỏi
            await Assert.ThrowsAsync<ValidationException>(() => svc.AddQuestionAsync(sv.Id, "Chọn?", SurveyQuestionType.Choice, "chỉ một", true));   // thiếu lựa chọn
            await svc.AddQuestionAsync(sv.Id, "Tôi hài lòng với công việc", SurveyQuestionType.Rating, null, true);
            await svc.AddQuestionAsync(sv.Id, "Bạn muốn học gì?", SurveyQuestionType.Choice, "Kỹ năng mềm\nKỹ thuật", false);
            await svc.AddQuestionAsync(sv.Id, "Góp ý", SurveyQuestionType.Text, null, false);
            Assert.Empty(await svc.PendingForAsync(an.Id));                                                                              // nháp chưa hiện
            await svc.OpenAsync(sv.Id);
            await Assert.ThrowsAsync<ValidationException>(() => svc.AddQuestionAsync(sv.Id, "Muộn", SurveyQuestionType.Text, null, false));   // khoá khi đã mở
            Assert.Contains(await svc.PendingForAsync(an.Id), x => x.Id == sv.Id);

            var form = await svc.FormAsync(sv.Id, an.Id);
            var q = form.Questions.ToDictionary(x => x.Type, x => x.Id);
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(an.Id, sv.Id, new Dictionary<Guid, (int?, string?, string?)>()));   // thiếu câu bắt buộc
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(an.Id, sv.Id, new Dictionary<Guid, (int?, string?, string?)> { [q[SurveyQuestionType.Rating]] = (9, null, null) }));
            await svc.SubmitAsync(an.Id, sv.Id, new Dictionary<Guid, (int?, string?, string?)> { [q[SurveyQuestionType.Rating]] = (5, null, null), [q[SurveyQuestionType.Choice]] = (null, null, "Kỹ thuật"), [q[SurveyQuestionType.Text]] = (null, "Tốt", null) });
            await Assert.ThrowsAsync<ValidationException>(() => svc.SubmitAsync(an.Id, sv.Id, new Dictionary<Guid, (int?, string?, string?)> { [q[SurveyQuestionType.Rating]] = (4, null, null) }));   // không trả lời hai lần
            Assert.DoesNotContain(await svc.PendingForAsync(an.Id), x => x.Id == sv.Id);
            await svc.SubmitAsync(binh.Id, sv.Id, new Dictionary<Guid, (int?, string?, string?)> { [q[SurveyQuestionType.Rating]] = (3, null, null) });

            // Ẩn danh thật sự: câu trả lời không có người, không có dấu vết người tạo, thời điểm chỉ còn ngày
            var resp = await db.Set<SurveyResponse>().Include(r => r.Answers).Where(r => r.SurveyId == sv.Id).ToListAsync();
            Assert.Equal(2, resp.Count);
            Assert.All(resp, r => { Assert.Null(r.UserId); Assert.Equal(Guid.Empty, r.CreatedBy); Assert.Equal(r.CreatedAt.Date, r.CreatedAt); Assert.All(r.Answers, a => Assert.Equal(Guid.Empty, a.CreatedBy)); });

            var res = await svc.ResultsAsync(sv.Id);
            Assert.Equal(2, res.Responses);
            Assert.Equal(75, res.EngagementIndex);                                         // (5 và 3) → trung bình 4 → 75
            var rating = res.Questions.First(x => x.Question.Type == SurveyQuestionType.Rating);
            Assert.Equal(4, rating.Average); Assert.Empty(rating.Groups);                  // nhóm dưới 5 người không hiển thị theo phòng ban
            Assert.Equal("Kỹ thuật", res.Questions.First(x => x.Question.Type == SurveyQuestionType.Choice).Choices.Single().Choice);
            var csv = await svc.ExportCsvAsync(sv.Id);
            Assert.DoesNotContain("Người trả lời", csv);

            await svc.CloseAsync(sv.Id);
            await Assert.ThrowsAsync<ValidationException>(() => svc.FormAsync(sv.Id, binh.Id));
            await Assert.ThrowsAsync<ValidationException>(() => svc.DeleteAsync(sv.Id));   // đã mở thì giữ kết quả
        }
        finally
        {
            foreach (var id in created)
            {
                db.RemoveRange(db.Set<SurveyParticipation>().Where(p => p.SurveyId == id)); db.RemoveRange(db.Set<SurveyResponse>().Where(r => r.SurveyId == id));
                db.RemoveRange(db.Set<Survey>().Where(x => x.Id == id));
            }
            await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class RecommendationTests(LmsFixture f)
{
    [Fact]
    public async Task Recommends_ByCompetencyGap_AndExcludesAlreadyTaken()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        await using var s = f.Scope();
        var rec = s.ServiceProvider.GetRequiredService<RecommendationService>();
        var comp = s.ServiceProvider.GetRequiredService<CompetencyService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var course = await db.Set<Lms.Modules.Learning.Domain.Course>().Where(c => c.Status == Lms.Modules.Learning.Domain.CourseStatus.Published && c.Visibility == Lms.Modules.Learning.Domain.CourseVisibility.Catalog && c.SelfEnrollAllowed).OrderBy(c => c.Title).FirstAsync();
        var jt = new Lms.Modules.Organization.Domain.JobTitle { Code = "TEST-REC", Name = "Chức danh gợi ý kiểm thử" };
        db.Add(jt); await db.SaveChangesAsync();
        var uRow = await db.Set<Lms.Modules.Organization.Domain.User>().SingleAsync(u => u.Id == cuong.Id);
        var oldJt = uRow.JobTitleId; uRow.JobTitleId = jt.Id; await db.SaveChangesAsync();
        var enrollments = db.Set<Lms.Modules.Learning.Domain.Enrollment>().Where(e => e.UserId == cuong.Id && e.CourseId == course.Id);
        var had = await enrollments.AnyAsync();
        Competency? c = null;
        try
        {
            if (had) { Assert.DoesNotContain(await rec.ForUserAsync(cuong.Id), r => r.CourseId == course.Id); return; }   // đã ghi danh thì không gợi ý
            c = await comp.SaveAsync(null, new CompetencyInput { Code = "TEST-REC", Name = "Năng lực gợi ý" });
            await comp.SetCourseLinksAsync(c.Id, new Dictionary<Guid, int> { [course.Id] = 3 });
            await comp.SaveMatrixAsync(new Dictionary<(Guid, Guid), int> { [(jt.Id, c.Id)] = 3 });
            var r = (await rec.ForUserAsync(cuong.Id)).Single(x => x.CourseId == course.Id);
            Assert.True(r.Score >= 100);
            Assert.Contains(r.Reasons, x => x.Contains("Năng lực gợi ý"));
            // Ghi danh rồi thì không gợi ý nữa
            await s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.EnrollmentService>().EnrollManyAsync(course.Id, [cuong.Id], Lms.Modules.Learning.Domain.EnrollmentSource.Admin, null);
            Assert.DoesNotContain(await rec.ForUserAsync(cuong.Id), x => x.CourseId == course.Id);
        }
        finally
        {
            db.RemoveRange(db.Set<Lms.Modules.Learning.Domain.Enrollment>().Where(e => e.UserId == cuong.Id && e.CourseId == course.Id && e.Status == Lms.Modules.Learning.Domain.EnrollmentStatus.NotStarted && !had));
            if (c is not null) { db.RemoveRange(db.Set<JobTitleCompetency>().Where(x => x.CompetencyId == c.Id)); db.RemoveRange(db.Set<CompetencyCourse>().Where(x => x.CompetencyId == c.Id)); db.RemoveRange(db.Set<Competency>().Where(x => x.Id == c.Id)); }
            uRow.JobTitleId = oldJt; await db.SaveChangesAsync();
            db.Remove(await db.Set<Lms.Modules.Organization.Domain.JobTitle>().SingleAsync(j => j.Id == jt.Id)); await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class ReportSubscriptionTests(LmsFixture f)
{
    [Fact]
    public async Task SendDue_SendsOncePerPeriod_AndRespectsInactive()
    {
        var an = await f.DemoUserAsync("truongphong.it@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<ReportSubscriptionService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var subs = new[]
        {
            new ReportSubscription { UserId = an.Id, Scope = ReportScope.Team, Frequency = ReportFrequency.Weekly },
            new ReportSubscription { UserId = binh.Id, Scope = ReportScope.Team, Frequency = ReportFrequency.Monthly, Active = false },
        };
        try
        {
            db.AddRange(subs);
            await db.SaveChangesAsync();
            var before = await db.Set<Lms.Modules.Engagement.Domain.Notification>().CountAsync(n => n.UserId == an.Id && n.Title == "Báo cáo đào tạo tuần này");
            Assert.True(await svc.SendDueAsync() >= 1);
            var after = await db.Set<Lms.Modules.Engagement.Domain.Notification>().CountAsync(n => n.UserId == an.Id && n.Title == "Báo cáo đào tạo tuần này");
            Assert.Equal(before + 1, after);
            Assert.NotNull((await db.Set<ReportSubscription>().AsNoTracking().FirstAsync(x => x.Id == subs[0].Id)).LastSentAt);
            Assert.Null((await db.Set<ReportSubscription>().AsNoTracking().FirstAsync(x => x.Id == subs[1].Id)).LastSentAt);   // tạm dừng: không gửi
            await svc.SendDueAsync();                                                                                         // cùng kỳ: không gửi lại
            Assert.Equal(after, await db.Set<Lms.Modules.Engagement.Domain.Notification>().CountAsync(n => n.UserId == an.Id && n.Title == "Báo cáo đào tạo tuần này"));
        }
        finally
        {
            db.RemoveRange(await db.Set<ReportSubscription>().Where(x => subs.Select(y => y.Id).Contains(x.Id)).ToListAsync());
            await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class CourseIntakeTests(LmsFixture f)
{
    [Fact]
    public async Task SelfEnroll_RequiresOpenIntake_CapacityAndDeadline()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var dung = await f.DemoUserAsync("dung@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var intakes = s.ServiceProvider.GetRequiredService<CourseIntakeService>();
        var enroll = s.ServiceProvider.GetRequiredService<EnrollmentService>();
        var course = new Course { Code = "TEST-INTAKE", Title = "Khoá thử đợt khai giảng", Slug = "test-intake-" + Guid.NewGuid().ToString("N")[..8], Status = CourseStatus.Published, Visibility = CourseVisibility.Catalog, SelfEnrollAllowed = true };
        db.Add(course);
        await db.SaveChangesAsync();
        var now = DateTime.UtcNow;
        var created = new List<Guid>();
        try
        {
            await Assert.ThrowsAsync<ValidationException>(() => intakes.SaveAsync(course.Id, null, new IntakeInput { Name = "Sai", OpenAt = now, CloseAt = now.AddDays(-1) }));
            var past = await intakes.SaveAsync(course.Id, null, new IntakeInput { Name = "Đợt đã đóng", OpenAt = now.AddDays(-10), CloseAt = now.AddDays(-5) }); created.Add(past.Id);
            await Assert.ThrowsAsync<ValidationException>(() => enroll.EnrollSelfAsync(cuong.Id, course.Id));                    // không có đợt mở
            var end = new DateTime(now.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var open = await intakes.SaveAsync(course.Id, null, new IntakeInput { Name = "Đợt mở", OpenAt = now.AddDays(-1), CloseAt = now.AddDays(5), EndAt = end, Capacity = 1 }); created.Add(open.Id);
            var e1 = await enroll.EnrollSelfAsync(cuong.Id, course.Id);                                                           // đúng một đợt mở → tự chọn
            Assert.Equal(open.Id, e1.IntakeId);
            Assert.Equal(end, e1.DueAt);
            await Assert.ThrowsAsync<ValidationException>(() => enroll.EnrollSelfAsync(dung.Id, course.Id));                      // đã đủ sĩ số
            await Assert.ThrowsAsync<ValidationException>(() => intakes.DeleteAsync(course.Id, open.Id));                         // đã có học viên
            Assert.Contains(await intakes.ListAsync(course.Id), r => r.Id == open.Id && r.Enrolled == 1 && r.State == IntakeState.Full);
            // Giao bắt buộc/ghi danh bởi quản trị không bị chặn bởi đợt
            await enroll.EnrollManyAsync(course.Id, [dung.Id], EnrollmentSource.Admin, null);
        }
        finally
        {
            db.RemoveRange(await db.Set<Enrollment>().Where(e => e.CourseId == course.Id && (e.UserId == cuong.Id || e.UserId == dung.Id)).ToListAsync());
            await db.SaveChangesAsync();
            db.RemoveRange(await db.Set<CourseIntake>().Where(i => created.Contains(i.Id)).ToListAsync());
            await db.SaveChangesAsync();
            db.Remove(course);
            await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class DiscussionTests(LmsFixture f)
{
    [Fact]
    public async Task Discussion_EnrolledOnly_Accept_Moderate_AndNotes()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var dung = await f.DemoUserAsync("dung@demo.vn");
        var an = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var svc = s.ServiceProvider.GetRequiredService<DiscussionService>();
        var enroll = s.ServiceProvider.GetRequiredService<EnrollmentService>();
        var course = new Course { Code = "TEST-QA", Title = "Khoá thử hỏi đáp", Slug = "test-qa-" + Guid.NewGuid().ToString("N")[..8], Status = CourseStatus.Published };
        db.Add(course);
        await db.SaveChangesAsync();
        var section = new CourseSection { CourseId = course.Id, Title = "Chương 1" };
        db.Add(section);
        await db.SaveChangesAsync();
        var lesson = new Lesson { CourseId = course.Id, SectionId = section.Id, Title = "Bài 1", Type = LessonType.Text };
        db.Add(lesson);
        await db.SaveChangesAsync();
        try
        {
            await enroll.EnrollManyAsync(course.Id, [cuong.Id, dung.Id], EnrollmentSource.Admin, null);
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.AskAsync(an.Id, course.Id, null, "Hỏi", "Nội dung", false));        // chưa ghi danh
            await Assert.ThrowsAsync<ValidationException>(() => svc.AskAsync(cuong.Id, course.Id, null, "", "Nội dung", false));
            var t = await svc.AskAsync(cuong.Id, course.Id, lesson.Id, "Câu hỏi 1", "Giải thích giúp em?", false);
            await svc.ReplyAsync(dung.Id, t.Id, "Bạn xem lại bài 1.", false);
            var detail = await svc.GetAsync(cuong.Id, t.Id, false);
            var reply = Assert.Single(detail.Replies);
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.AcceptAsync(dung.Id, reply.Id, false));                          // người khác không chọn được
            await svc.AcceptAsync(cuong.Id, reply.Id, false);
            Assert.True((await svc.GetAsync(cuong.Id, t.Id, false)).Resolved);
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.DeleteThreadAsync(dung.Id, t.Id, false));                         // không xoá của người khác
            Assert.Contains(await svc.ThreadsAsync(cuong.Id, course.Id, false), x => x.Id == t.Id && x.Resolved && x.Replies == 1);

            await svc.SaveNoteAsync(cuong.Id, course.Id, lesson.Id, "Nhớ xem lại", true);
            Assert.Contains(await svc.NotesAsync(cuong.Id, course.Id), n => n.LessonId == lesson.Id && n.Bookmarked && n.Text == "Nhớ xem lại");
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.SaveNoteAsync(an.Id, course.Id, lesson.Id, "x", false));
            await svc.SaveNoteAsync(cuong.Id, course.Id, lesson.Id, "", false);                                                      // rỗng = xoá
            Assert.Empty(await svc.NotesAsync(cuong.Id, course.Id));

            await svc.DeleteThreadAsync(an.Id, t.Id, moderator: true);                                                              // quản lý khoá xoá được
            Assert.Empty(await svc.ThreadsAsync(cuong.Id, course.Id, false));
        }
        finally
        {
            db.RemoveRange(await db.Set<CourseReply>().Where(r => db.Set<CourseThread>().Any(t => t.Id == r.ThreadId && t.CourseId == course.Id)).ToListAsync());
            db.RemoveRange(await db.Set<CourseThread>().Where(t => t.CourseId == course.Id).ToListAsync());
            db.RemoveRange(await db.Set<LessonNote>().Where(n => n.CourseId == course.Id).ToListAsync());
            db.RemoveRange(await db.Set<Enrollment>().Where(e => e.CourseId == course.Id).ToListAsync());
            await db.SaveChangesAsync();
            db.Remove(lesson); await db.SaveChangesAsync();
            db.Remove(section); await db.SaveChangesAsync();
            db.Remove(course); await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class CourseTemplateTests(LmsFixture f)
{
    [Fact]
    public async Task Template_HiddenFromCatalog_CreatesCopy_AndKeepsSharedFiles()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var admin = s.ServiceProvider.GetRequiredService<CourseAdminService>();
        var enroll = s.ServiceProvider.GetRequiredService<EnrollmentService>();
        var learner = s.ServiceProvider.GetRequiredService<LearnerService>();
        var tpl = new Course { Code = "TPL-TEST", Title = "Khoá mẫu thử nghiệm", Slug = "tpl-test", Status = CourseStatus.Published };
        db.Add(tpl); await db.SaveChangesAsync();
        var sec = new CourseSection { CourseId = tpl.Id, Title = "Chương mẫu", SortOrder = 1 };
        db.Add(sec); await db.SaveChangesAsync();
        db.Add(new Lesson { CourseId = tpl.Id, SectionId = sec.Id, Title = "Bài mẫu", Type = LessonType.Text, SortOrder = 1 });
        await db.SaveChangesAsync();
        Guid? copyId = null;
        try
        {
            Assert.Contains((await learner.BrowseAsync(cuong.Id, "Khoá mẫu thử nghiệm", null, 1)).Items, x => x.Id == tpl.Id);   // chưa phải mẫu: hiện trong danh mục
            await admin.SetTemplateAsync(tpl.Id, true);
            Assert.DoesNotContain((await learner.BrowseAsync(cuong.Id, "Khoá mẫu thử nghiệm", null, 1)).Items, x => x.Id == tpl.Id);
            await Assert.ThrowsAsync<ForbiddenException>(() => enroll.EnrollSelfAsync(cuong.Id, tpl.Id));
            Assert.Contains(await admin.TemplatesAsync(), x => x.Id == tpl.Id && x.LessonCount == 1);
            await Assert.ThrowsAsync<ValidationException>(() => admin.CreateFromTemplateAsync(tpl.Id, "TPL-TEST", "Trùng mã"));
            var copy = await admin.CreateFromTemplateAsync(tpl.Id, "kh-moi-01", "Khoá tạo từ mẫu");
            copyId = copy.Id;
            Assert.Equal("KH-MOI-01", copy.Code);
            Assert.False(copy.IsTemplate);
            Assert.Equal(CourseStatus.Draft, copy.Status);
            var loaded = await admin.GetAsync(copy.Id);
            Assert.Single(loaded.Sections); Assert.Single(loaded.Lessons);
            await enroll.EnrollManyAsync(tpl.Id, [cuong.Id], EnrollmentSource.Admin, null);
            await Assert.ThrowsAsync<ValidationException>(() => admin.SetTemplateAsync(tpl.Id, true));   // đã có học viên: không đặt làm mẫu được
        }
        finally
        {
            db.RemoveRange(await db.Set<Enrollment>().Where(e => e.CourseId == tpl.Id).ToListAsync());
            await db.SaveChangesAsync();
            foreach (var id in new[] { copyId, tpl.Id }.Where(i => i is not null).Select(i => i!.Value))
            {
                db.RemoveRange(await db.Set<Lesson>().Where(l => l.CourseId == id).ToListAsync());
                db.RemoveRange(await db.Set<CourseSection>().Where(x => x.CourseId == id).ToListAsync());
                await db.SaveChangesAsync();
                db.RemoveRange(await db.Set<Course>().Where(c => c.Id == id).ToListAsync());
                await db.SaveChangesAsync();
            }
        }
    }
}

[Collection(DbCollection.Name)]
public class SuccessionTests(LmsFixture f)
{
    [Fact]
    public async Task Plan_Candidates_Match_Coverage_AndSuggestions()
    {
        var boss = await f.DemoUserAsync("truongphong.it@demo.vn");
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        var dung = await f.DemoUserAsync("dung@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var comps = s.ServiceProvider.GetRequiredService<CompetencyService>();
        var svc = s.ServiceProvider.GetRequiredService<SuccessionService>();
        var jt = new Lms.Modules.Organization.Domain.JobTitle { Code = "TEST-KN", Name = "Vị trí kiểm thử kế nhiệm" };
        db.Add(jt); await db.SaveChangesAsync();
        Competency? comp = null; Guid? planId = null;
        try
        {
            comp = await comps.SaveAsync(null, new CompetencyInput { Code = "TEST-LEAD", Name = "Lãnh đạo (kiểm thử kế nhiệm)" });
            await comps.SaveMatrixAsync(new Dictionary<(Guid, Guid), int> { [(jt.Id, comp.Id)] = 4 });
            await comps.AssessAsync(boss.Id, true, cuong.Id, comp.Id, 4, null);     // đạt
            await comps.AssessAsync(boss.Id, true, binh.Id, comp.Id, 1, null);      // thiếu

            await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(null, new SuccessionInput { Title = "", JobTitleId = jt.Id }));
            var plan = await svc.SaveAsync(null, new SuccessionInput { Title = "Trưởng nhóm kiểm thử", JobTitleId = jt.Id, IncumbentId = dung.Id, Criticality = SuccessionCriticality.High });
            planId = plan.Id;
            Assert.Equal(SuccessionCoverage.NoSuccessor, (await svc.ListAsync()).Single(r => r.Id == plan.Id).Coverage);
            await Assert.ThrowsAsync<ValidationException>(() => svc.AddCandidateAsync(plan.Id, dung.Id, SuccessionReadiness.ReadyNow, null));   // người đang giữ vị trí

            await svc.AddCandidateAsync(plan.Id, cuong.Id, SuccessionReadiness.ReadyNow, "Tiềm năng");
            Assert.Equal(SuccessionCoverage.NotReady, (await svc.ListAsync()).Single(r => r.Id == plan.Id).Coverage);                      // vị trí quan trọng cao cần ≥ 2 ứng viên
            await svc.AddCandidateAsync(plan.Id, binh.Id, SuccessionReadiness.OneToTwoYears, null);
            await svc.AddCandidateAsync(plan.Id, binh.Id, SuccessionReadiness.ThreeOrMoreYears, null);                                       // cập nhật, không nhân đôi
            var d = await svc.DetailAsync(plan.Id);
            Assert.Equal(SuccessionCoverage.Covered, d.Coverage);
            Assert.Equal(2, d.Candidates.Count);
            var c1 = d.Candidates.Single(c => c.UserId == cuong.Id); var c2 = d.Candidates.Single(c => c.UserId == binh.Id);
            Assert.Equal((100, 0), (c1.MatchPercent, c1.Gaps));
            Assert.Equal((0, 1), (c2.MatchPercent, c2.Gaps));
            Assert.Equal(SuccessionReadiness.ThreeOrMoreYears, c2.Readiness);
            Assert.DoesNotContain(d.Suggestions, x => x.UserId == cuong.Id || x.UserId == binh.Id || x.UserId == dung.Id);

            // Lập mục tiêu phát triển từ khoảng cách so với chức danh đích: chỉ thêm một lần, không nêu vị trí kế nhiệm
            var idp = s.ServiceProvider.GetRequiredService<DevelopmentPlanService>();
            Assert.Equal(1, await idp.AddGapsForTitleAsync(binh.Id, 2099, jt.Id));
            Assert.Equal(0, await idp.AddGapsForTitleAsync(binh.Id, 2099, jt.Id));
            var goals = await db.Set<DevelopmentPlan>().AsNoTracking().Include(p => p.Goals).SingleAsync(p => p.UserId == binh.Id && p.Year == 2099);
            Assert.DoesNotContain("Trưởng nhóm kiểm thử", Assert.Single(goals.Goals).Title);   // không lộ tên vị trí
            db.RemoveRange(await db.Set<DevelopmentPlan>().Where(p => p.UserId == binh.Id && p.Year == 2099).ToListAsync());
            await db.SaveChangesAsync();

            // Đổi người đang giữ vị trí thành ứng viên → bị bỏ khỏi danh sách ứng viên
            await svc.SaveAsync(plan.Id, new SuccessionInput { Title = plan.Title, JobTitleId = jt.Id, IncumbentId = cuong.Id, Criticality = SuccessionCriticality.High });
            Assert.DoesNotContain((await svc.DetailAsync(plan.Id)).Candidates, c => c.UserId == cuong.Id);
        }
        finally
        {
            if (planId is { } pid) await svc.DeleteAsync(pid);
            if (comp is not null)
            {
                db.RemoveRange(await db.Set<UserCompetency>().Where(u => u.CompetencyId == comp.Id).ToListAsync());
                db.RemoveRange(await db.Set<JobTitleCompetency>().Where(j => j.CompetencyId == comp.Id).ToListAsync());
                await db.SaveChangesAsync();
                db.RemoveRange(await db.Set<Competency>().Where(c => c.Id == comp.Id).ToListAsync());
            }
            db.Remove(jt);
            await db.SaveChangesAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class DistributedLockTests(LmsFixture f)
{
    [Fact]
    public async Task Lock_IsExclusive_AndReleasedOnDispose()
    {
        await using var s = f.Scope();
        var locks = s.ServiceProvider.GetRequiredService<IDistributedLock>();
        var first = await locks.TryAcquireAsync("test-lock");
        Assert.NotNull(first);
        Assert.Null(await locks.TryAcquireAsync("test-lock"));          // đang có người giữ
        await using (var other = await locks.TryAcquireAsync("test-lock-2")) Assert.NotNull(other);   // tên khác không ảnh hưởng
        var waiting = locks.AcquireAsync("test-lock");
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        await first!.DisposeAsync();
        await using var second = await waiting;                          // nhả xong thì người chờ lấy được
        Assert.NotNull(second);
    }
}

[Collection(DbCollection.Name)]
public class ConcurrencyTests(LmsFixture f)
{
    [Fact]
    public async Task StaleWrite_IsRejected_WithConflict()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        await using var s1 = f.Scope();
        await using var s2 = f.Scope();
        var db1 = s1.ServiceProvider.GetRequiredService<LmsDbContext>();
        var db2 = s2.ServiceProvider.GetRequiredService<LmsDbContext>();
        var req = new TrainingRequest { UserId = an.Id, Title = "Kiểm thử ghi đè", Reason = "x" };
        db1.Add(req);
        await db1.SaveChangesAsync();
        try
        {
            var other = await db2.Set<TrainingRequest>().SingleAsync(r => r.Id == req.Id);
            req.Title = "Người thứ nhất";
            await db1.SaveChangesAsync();
            other.Title = "Người thứ hai (dữ liệu cũ)";
            await Assert.ThrowsAsync<ConflictException>(() => db2.SaveChangesAsync());
        }
        finally
        {
            db1.Remove(req);
            await db1.SaveChangesAsync();
        }
    }
}

/// <summary>Handler thử nghiệm: lỗi chừng nào <see cref="Fail"/> còn bật.</summary>
public sealed class FlakyHandler : Lms.SharedKernel.Events.IEventHandler<Lms.SharedKernel.Events.LessonCompleted>
{
    public static bool Fail;
    public static Guid Marker;
    public static int Succeeded;

    public Task HandleAsync(Lms.SharedKernel.Events.LessonCompleted e, CancellationToken ct)
    {
        if (e.LessonId != Marker) return Task.CompletedTask;
        if (Fail) throw new InvalidOperationException("lỗi tạm thời");
        Succeeded++;
        return Task.CompletedTask;
    }
}

[Collection(DbCollection.Name)]
public class EventRetryTests(LmsFixture f)
{
    [Fact]
    public async Task FailedHandler_IsStored_Retried_AndRemovedOnSuccess()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var bus = s.ServiceProvider.GetRequiredService<Lms.SharedKernel.Events.IEventBus>();
        var retry = s.ServiceProvider.GetRequiredService<Lms.Infrastructure.Events.EventRetryService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        FlakyHandler.Marker = Guid.NewGuid(); FlakyHandler.Fail = true; FlakyHandler.Succeeded = 0;
        var tenant = an.TenantId;
        await bus.PublishAsync(new Lms.SharedKernel.Events.LessonCompleted(tenant, an.Id, Guid.NewGuid(), FlakyHandler.Marker));

        var row = await db.Set<FailedEvent>().AsNoTracking().SingleAsync(x => x.Handler.EndsWith("FlakyHandler"));
        Assert.Equal((1, "lỗi tạm thời", FailedEventStatus.Pending), (row.Attempts, row.LastError, row.Status));
        Assert.Equal(0, await retry.RunDueAsync(tenant));                                        // chưa đến hạn
        Assert.Equal(0, await retry.RunDueAsync(tenant, at: DateTime.UtcNow.AddDays(1)));          // vẫn lỗi
        Assert.Equal(2, (await db.Set<FailedEvent>().AsNoTracking().SingleAsync(x => x.Id == row.Id)).Attempts);
        FlakyHandler.Fail = false;
        Assert.Equal(1, await retry.RunDueAsync(tenant, at: DateTime.UtcNow.AddDays(2)));
        Assert.Equal(1, FlakyHandler.Succeeded);
        Assert.False(await db.Set<FailedEvent>().AnyAsync(x => x.Id == row.Id));
    }
}

[Collection(DbCollection.Name)]
public class FormVersionTests(LmsFixture f)
{
    [Fact]
    public async Task SecondSaveWithStaleVersion_IsRejected()
    {
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var courses = s.ServiceProvider.GetRequiredService<CourseAdminService>();
        var c = await courses.SaveAsync(null, new CourseInput { Code = "VER-TEST", Title = "Khoá thử phiên bản" });
        try
        {
            var version = await courses.VersionOfAsync(c.Id);                                                     // hai người cùng mở trang sửa
            await courses.SaveAsync(c.Id, new CourseInput { Code = "VER-TEST", Title = "Người thứ nhất", Version = version });
            await Assert.ThrowsAsync<ConflictException>(() => courses.SaveAsync(c.Id, new CourseInput { Code = "VER-TEST", Title = "Người thứ hai", Version = version }));
            await courses.SaveAsync(c.Id, new CourseInput { Code = "VER-TEST", Title = "Sau khi tải lại", Version = await courses.VersionOfAsync(c.Id) });
        }
        finally { await courses.DeleteAsync(c.Id); }
    }
}

[Collection(DbCollection.Name)]
public class OutboxTests(LmsFixture f)
{
    [Fact]
    public async Task StagedEvent_IsSavedWithData_AndReplayedAfterCrash()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var tenant = an.TenantId;
        await using var s = f.Scope();
        var bus = s.ServiceProvider.GetRequiredService<Lms.SharedKernel.Events.IEventBus>();
        var retry = s.ServiceProvider.GetRequiredService<Lms.Infrastructure.Events.EventRetryService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        FlakyHandler.Marker = Guid.NewGuid(); FlakyHandler.Fail = false; FlakyHandler.Succeeded = 0;
        var marker = FlakyHandler.Marker;

        // Phát bình thường: không để lại dòng nào trong outbox
        var normal = new Lms.SharedKernel.Events.LessonCompleted(tenant, an.Id, Guid.NewGuid(), marker);
        bus.Stage(normal);
        await db.SaveChangesAsync();
        Assert.True(await db.Set<OutboxMessage>().AnyAsync(m => m.Payload.Contains(marker.ToString())));   // đã nằm trong database cùng giao dịch
        await bus.PublishAsync(normal);
        Assert.False(await db.Set<OutboxMessage>().AnyAsync(m => m.Payload.Contains(marker.ToString())));
        Assert.Equal(1, FlakyHandler.Succeeded);

        // Ứng dụng "tắt" ngay sau khi lưu: không phát → job nền phát lại
        bus.Stage(new Lms.SharedKernel.Events.LessonCompleted(tenant, an.Id, Guid.NewGuid(), marker));
        await db.SaveChangesAsync();
        await retry.RunDueAsync(tenant);                                        // còn mới: chưa đụng tới
        Assert.Equal(1, FlakyHandler.Succeeded);
        await retry.RunDueAsync(tenant, at: DateTime.UtcNow.AddMinutes(10));
        Assert.Equal(2, FlakyHandler.Succeeded);
        Assert.False(await db.Set<OutboxMessage>().AnyAsync(m => m.Payload.Contains(marker.ToString())));
    }
}

[Collection(DbCollection.Name)]
public class CustomReportTests(LmsFixture f)
{
    [Fact]
    public async Task Run_IsScopedToOwner_AndScheduleSendsOnce()
    {
        var manager = await f.DemoUserAsync("truongphong.it@demo.vn");
        var learner = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<CustomReportService>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var input = new CustomReportInput { Name = "Ghi danh nhóm", Dataset = ReportDataset.Enrollments, Columns = ["name", "email", "status"], Schedule = ReportFrequency.Weekly };
        var id = await svc.SaveAsync(manager.Id, input);
        // Chủ báo cáo không còn quyền (người học thường): không được gửi
        var noRight = await svc.SaveAsync(learner.Id, input);
        try
        {
            await Assert.ThrowsAsync<Lms.SharedKernel.Errors.NotFoundException>(() => svc.GetAsync(id, learner.Id));
            var report = await svc.GetAsync(id, manager.Id);
            var everyone = await svc.RunAsync(report, canSeeAll: true, canSeeTeam: true);
            var team = await svc.RunAsync(report, canSeeAll: false, canSeeTeam: true);
            Assert.Equal(["Họ tên", "Email", "Trạng thái"], team.Headers);
            Assert.True(team.Rows.Count < everyone.Rows.Count);

            Assert.Equal(1, await svc.SendDueAsync());
            Assert.Equal(0, await svc.SendDueAsync());
            Assert.Null((await db.Set<CustomReport>().AsNoTracking().FirstAsync(x => x.Id == noRight)).LastSentAt);
        }
        finally
        {
            await svc.DeleteAsync(id, manager.Id);
            await svc.DeleteAsync(noRight, learner.Id);
        }
    }
}

[Collection(DbCollection.Name)]
public class SystemAlertTests(LmsFixture f)
{
    [Fact]
    public async Task Incidents_Merge_AndAlertAdminsOncePerInterval()
    {
        var admin = await f.DemoUserAsync("admin@demo.vn");
        await using var s = f.Scope();
        var incidents = s.ServiceProvider.GetRequiredService<IncidentService>();
        var alerts = s.ServiceProvider.GetRequiredService<Lms.Infrastructure.Jobs.SystemAlertService>();
        var settings = s.ServiceProvider.GetRequiredService<ITenantSettings>();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        try
        {
            await incidents.RecordAsync(IncidentKinds.EmailFailed, "SmtpException — lần 1");
            await incidents.RecordAsync(IncidentKinds.EmailFailed, "SmtpException — lần 2");
            var row = Assert.Single(await db.Set<SystemIncident>().AsNoTracking().Where(i => i.Kind == IncidentKinds.EmailFailed).ToListAsync());
            Assert.Equal(2, row.Count);

            var before = await db.Set<Lms.Modules.Engagement.Domain.Notification>().CountAsync(n => n.UserId == admin.Id && n.Title == "Cảnh báo hệ thống");
            Assert.True(await alerts.RunAsync());
            var msg = await db.Set<Lms.Modules.Engagement.Domain.Notification>().AsNoTracking()
                .Where(n => n.UserId == admin.Id && n.Title == "Cảnh báo hệ thống").OrderByDescending(n => n.CreatedAt).FirstAsync();
            Assert.Contains("Gửi email thất bại: 2 lần", msg.Message);

            await incidents.RecordAsync(IncidentKinds.JobFailed, "Lỗi mới");
            Assert.False(await alerts.RunAsync());   // chưa đủ 3 giờ: không gửi lại
            Assert.Equal(before + 1, await db.Set<Lms.Modules.Engagement.Domain.Notification>().CountAsync(n => n.UserId == admin.Id && n.Title == "Cảnh báo hệ thống"));
        }
        finally
        {
            await db.Set<SystemIncident>().ExecuteDeleteAsync();
            await settings.SetAsync(Lms.Infrastructure.Jobs.SystemAlertService.LastSentKey, null);
            await settings.SetAsync(Lms.Infrastructure.Jobs.SystemAlertService.StuckSentKey, null);
        }
    }
}

[Collection(DbCollection.Name)]
public class FormVersionExpectationTests(LmsFixture f)
{
    [Fact]
    public async Task StaleFormVersion_IsRejected_FreshOneSaves()
    {
        Guid id;
        uint opened;
        await using (var s = f.Scope())
        {
            var path = await s.ServiceProvider.GetRequiredService<LearningPathService>()
                .SaveAsync(null, "PW lộ trình phiên bản", null, false, false, CourseVisibility.AssignedOnly, PathStatus.Draft);
            id = path.Id;
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            opened = await db.Set<LearningPath>().Where(p => p.Id == id).Select(p => EF.Property<uint>(p, "Version")).FirstAsync();
        }
        try
        {
            // Người khác lưu sau khi form được mở
            await using (var s = f.Scope())
                await s.ServiceProvider.GetRequiredService<LearningPathService>().SaveAsync(id, "PW lộ trình (người khác sửa)", null, false, false, CourseVisibility.AssignedOnly, PathStatus.Draft);

            await using (var s = f.Scope())
            {
                s.ServiceProvider.GetRequiredService<ConcurrencyExpectations>().Expect<LearningPath>(id, opened);
                await Assert.ThrowsAsync<ConflictException>(() =>
                    s.ServiceProvider.GetRequiredService<LearningPathService>().SaveAsync(id, "PW ghi đè", null, false, false, CourseVisibility.AssignedOnly, PathStatus.Draft));
            }
            await using (var s = f.Scope())
            {
                var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
                Assert.Equal("PW lộ trình (người khác sửa)", (await db.Set<LearningPath>().AsNoTracking().FirstAsync(p => p.Id == id)).Title);
                var fresh = await db.Set<LearningPath>().Where(p => p.Id == id).Select(p => EF.Property<uint>(p, "Version")).FirstAsync();
                s.ServiceProvider.GetRequiredService<ConcurrencyExpectations>().Expect<LearningPath>(id, fresh);
                await s.ServiceProvider.GetRequiredService<LearningPathService>().SaveAsync(id, "PW lưu đúng phiên bản", null, false, false, CourseVisibility.AssignedOnly, PathStatus.Draft);
            }
        }
        finally
        {
            await using var s = f.Scope();
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            await db.Set<LearningPath>().Where(p => p.Id == id).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class CustomReportDatasetTests(LmsFixture f)
{
    [Fact]
    public async Task AllDatasets_Run_AndExpensesNeedOrgScope()
    {
        var admin = await f.DemoUserAsync("admin@demo.vn");
        var manager = await f.DemoUserAsync("truongphong.it@demo.vn");
        await using var s = f.Scope();
        var svc = s.ServiceProvider.GetRequiredService<CustomReportService>();
        var ids = new List<Guid>();
        try
        {
            foreach (var d in Enum.GetValues<ReportDataset>())
            {
                var id = await svc.SaveAsync(admin.Id, new CustomReportInput { Name = "PW " + d, Dataset = d });
                ids.Add(id);
                var table = await svc.RunAsync(await svc.GetAsync(id, admin.Id), canSeeAll: true, canSeeTeam: true);
                Assert.Equal(CustomReportRules.Columns(d).Count, table.Headers.Count);
                var grouped = await svc.SaveAsync(admin.Id, new CustomReportInput { Id = id, Name = "PW " + d, Dataset = d, GroupBy = CustomReportRules.Groups(d)[0].Key });
                Assert.Equal(id, grouped);
                await svc.RunAsync(await svc.GetAsync(id, admin.Id), canSeeAll: true, canSeeTeam: true);
            }
            await Assert.ThrowsAsync<ForbiddenException>(() => svc.SaveAsync(manager.Id, new CustomReportInput { Name = "PW chi phí", Dataset = ReportDataset.Expenses }, canSeeAll: false));
        }
        finally
        {
            foreach (var id in ids) await svc.DeleteAsync(id, admin.Id);
        }
    }

    [Fact]
    public async Task ExamAttempts_DemoData_HasPassAndFail()
    {
        await using var s = f.Scope();
        var source = s.ServiceProvider.GetServices<IReportRecordSource>().Single(x => x.Dataset == ReportDataset.ExamAttempts);
        var records = await source.LoadAsync(new ReportQuery(null, null, null, TimeZoneInfo.Utc));
        Assert.Contains(records, r => r.Status == "Passed" && r.Values["name"] as string == "Hoàng Văn An" && r.Progress == 100);
        Assert.Contains(records, r => r.Status == "Failed" && r.Values["name"] as string == "Vũ Thị Bình");
        var byExam = CustomReportRules.Build(ReportDataset.ExamAttempts, records, null, null, "title");
        var row = Assert.Single(byExam.Rows, r => r[0] as string == "Kiểm tra An toàn thông tin");
        Assert.Equal(2, Convert.ToInt32(row[1]));   // 2 lượt
        Assert.Equal(1, Convert.ToInt32(row[2]));   // 1 đạt
    }
}

[Collection(DbCollection.Name)]
public class UserLanguageTests(LmsFixture f)
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public async Task Language_IsSaved_Normalized_AndSetByScim()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var users = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserService>();
        var dir = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserDirectory>();
        try
        {
            await users.SetLanguageAsync(an.Id, "EN");
            Assert.Equal("en", await dir.LanguageAsync(an.Id));
            Assert.Equal("en", (await dir.GetAsync(an.Id))!.Language);
            await users.SetLanguageAsync(an.Id, "fr");                 // ngôn ngữ không hỗ trợ → về mặc định
            Assert.Null(await dir.LanguageAsync(an.Id));

            var scim = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimService>();
            var email = $"lang.{Guid.NewGuid():N}"[..17] + "@demo.vn";
            var created = await scim.CreateAsync(J($$"""{"userName":"{{email}}","displayName":"Nhân viên EN","preferredLanguage":"en-US"}"""));
            Assert.Equal("en", created["preferredLanguage"]);
            var id = Guid.Parse((string)created["id"]!);
            await scim.PatchAsync(id, J("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"preferredLanguage","value":"vi-VN"}]}"""));
            Assert.Equal("vi", await dir.LanguageAsync(id));
            await scim.DeactivateAsync(id);
        }
        finally { await users.SetLanguageAsync(an.Id, null); }
    }
}

[Collection(DbCollection.Name)]
public class ScimGroupTests(LmsFixture f)
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public async Task ScimGroups_AreUserGroups_CreatePatchPutDelete_AndKeepDepartments()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var scim = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.Scim.ScimGroupService>();
        var groups = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserGroupService>();
        var name = "PW Nhóm SCIM " + Guid.NewGuid().ToString("N")[..6];
        Guid? groupId = null;
        async Task<List<Guid>> Members(Guid g) => (await groups.MembersAsync(g)).Select(m => m.UserId).ToList();
        try
        {
            var deptBefore = an.DepartmentId;
            var created = await scim.CreateAsync(J($$"""{"displayName":"{{name}}","members":[{"value":"{{an.Id}}"},{"value":"{{binh.Id}}"},{"value":"{{Guid.NewGuid()}}"}]}"""));
            groupId = Guid.Parse((string)created["id"]!);
            Assert.Equal(2, (await Members(groupId.Value)).Count);                     // id lạ bị bỏ qua
            Assert.Equal(deptBefore, (await db.Set<User>().AsNoTracking().FirstAsync(u => u.Id == an.Id)).DepartmentId);   // phòng ban không đổi
            Assert.Equal(409, (await Assert.ThrowsAsync<Lms.Modules.Organization.Application.Scim.ScimException>(() => scim.CreateAsync(J($$"""{"displayName":"{{name.ToUpper()}}"}""")))).Status);
            Assert.Equal(1, (await scim.ListAsync($"displayName eq \"{name}\"", 1, 10, false)).Total);

            await scim.PatchAsync(groupId.Value, J($$"""{"Operations":[{"op":"Remove","path":"members[value eq \"{{an.Id}}\"]"},{"op":"Replace","path":"displayName","value":"{{name}} 2"}]}"""));
            Assert.Equal([binh.Id], await Members(groupId.Value));
            Assert.Equal(name + " 2", (await groups.GetAsync(groupId.Value)).Name);
            // Nhóm từ SCIM không sửa/xoá được trong trang quản trị
            await Assert.ThrowsAsync<ValidationException>(() => groups.SaveAsync(groupId, "đổi tay", null));
            await Assert.ThrowsAsync<ValidationException>(() => groups.DeleteAsync(groupId.Value));

            await scim.ReplaceAsync(groupId.Value, J($$"""{"displayName":"{{name}}","members":[{"value":"{{an.Id}}"}]}"""));
            Assert.Equal([an.Id], await Members(groupId.Value));

            await scim.DeactivateAsync(groupId.Value);                                     // xoá nhóm = ngưng dùng
            Assert.Equal(0, (await scim.ListAsync($"displayName eq \"{name}\"", 1, 10, false)).Total);
            Assert.Empty(await s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserDirectory>().GroupsAsync().ContinueWith(t => t.Result.Where(g => g.Id == groupId).ToList()));
            var again = await scim.CreateAsync(J($$"""{"displayName":"{{name}}"}"""));     // tạo lại cùng tên → bật lại nhóm cũ
            Assert.Equal(groupId.ToString(), again["id"]);
        }
        finally
        {
            if (groupId is { } gid) await db.Set<Lms.Modules.Organization.Domain.UserGroup>().Where(g => g.Id == gid).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Assignment_ToGroup_AssignsMembersOnly()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var groups = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserGroupService>();
        var assignments = s.ServiceProvider.GetRequiredService<AssignmentService>();
        var course = await db.Set<Course>().AsNoTracking().FirstAsync(c => c.Code == "KN-01");
        var g = await groups.SaveAsync(null, "PW Đội thử " + Guid.NewGuid().ToString("N")[..6], "Nhóm tạo tay");
        Guid? assignmentId = null;
        try
        {
            await groups.SetMembersAsync(g.Id, [cuong.Id], replace: false);
            var a = await assignments.SaveAsync(null, new AssignmentInput
            {
                Title = "PW giao theo nhóm", TargetType = AssignmentTargetType.Course, CourseId = course.Id, IsMandatory = false,
                Audiences = [new AudienceRule(AudienceKind.Group, g.Id, false)],
            });
            assignmentId = a.Id;
            var r = await assignments.SyncAsync(a.Id);
            var targets = await db.Set<AssignmentTarget>().AsNoTracking().Where(t => t.AssignmentId == a.Id).Select(t => t.UserId).ToListAsync();
            Assert.Equal([cuong.Id], targets);
            await groups.SetActiveAsync(g.Id, false);                                       // nhóm ngưng dùng → không giao thêm ai
            Assert.Equal(0, (await assignments.SyncAsync(a.Id)).Added);
        }
        finally
        {
            if (assignmentId is { } aid)
            {
                await db.Set<AssignmentTarget>().Where(t => t.AssignmentId == aid).ExecuteDeleteAsync();
                await db.Set<Enrollment>().Where(e => e.UserId == cuong.Id && e.CourseId == course.Id).ExecuteDeleteAsync();
                await db.Set<TrainingAssignment>().Where(t => t.Id == aid).ExecuteDeleteAsync();
            }
            await db.Set<Lms.Modules.Organization.Domain.UserGroup>().Where(x => x.Id == g.Id).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class DemoTopUpTests(LmsFixture f)
{
    [Fact]
    public async Task TopUp_IsIdempotent_WhenSamplesExist()
    {
        await using var s = f.Scope();
        var seeder = typeof(Lms.Infrastructure.Persistence.DbInitializer).Assembly.GetType("Lms.Infrastructure.Persistence.DemoSeeder")!;
        var topUp = seeder.GetMethod("TopUpAsync")!;
        var added = await (Task<List<string>>)topUp.Invoke(null, [s.ServiceProvider, CancellationToken.None])!;
        Assert.Empty(added);   // dữ liệu demo mới đã có lượt thi mẫu → không thêm gì
    }
}

[Collection(DbCollection.Name)]
public class PlatformMonitorTests(LmsFixture f)
{
    [Fact]
    public async Task Tenants_CountAcrossTenants_AndFlagDeadEvents()
    {
        await using var s = f.Scope(Guid.Empty);   // quản trị nền tảng: không gắn doanh nghiệp
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var monitor = s.ServiceProvider.GetRequiredService<Lms.Infrastructure.Jobs.PlatformMonitorService>();
        var dead = new FailedEvent { TenantId = f.DemoTenantId, EventType = "PW", Handler = "PW", Payload = "{}", Status = FailedEventStatus.Dead, NextAttemptAt = DateTime.UtcNow };
        db.Add(dead);
        await db.SaveChangesAsync();
        try
        {
            var demo = (await monitor.TenantsAsync(DateTime.UtcNow)).Single(t => t.TenantId == f.DemoTenantId);
            Assert.True(demo.DeadEvents >= 1);
            Assert.Equal(Lms.Infrastructure.Jobs.MonitorLevel.Error, demo.Level);
            Assert.DoesNotContain((await monitor.TenantsAsync(DateTime.UtcNow)), t => t.Code == "system");   // tenant hệ thống không liệt kê
        }
        finally { await db.Set<FailedEvent>().IgnoreQueryFilters().Where(e => e.Id == dead.Id).ExecuteDeleteAsync(); }
    }
}

[Collection(DbCollection.Name)]
public class XapiCmi5Tests(LmsFixture f)
{
    private static System.Text.Json.JsonElement J(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    private static byte[] Cmi5Zip(string moveOn)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("cmi5.xml").Open()))
                w.Write($"""<courseStructure xmlns="https://w3id.org/xapi/profiles/cmi5/v1/CourseStructure.xsd"><course id="https://pw/course"><title><langstring>PW</langstring></title></course><au id="https://pw/au/1" moveOn="{moveOn}" masteryScore="0.7"><title><langstring>AU PW</langstring></title><url>au/index.html</url></au></courseStructure>""");
            using (var w = new StreamWriter(zip.CreateEntry("au/index.html").Open())) w.Write("<html></html>");
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task Cmi5_Launch_MoveOnCompletedAndPassed_AndStatementFilters()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var courses = sp.GetRequiredService<CourseAdminService>();
        var packages = sp.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>();
        var xapi = sp.GetRequiredService<Lms.Modules.Learning.Packages.XapiService>();
        var course = await db.Set<Course>().AsNoTracking().FirstAsync(c => c.Code == "KN-01");
        var section = await db.Set<CourseSection>().AsNoTracking().FirstAsync(x => x.CourseId == course.Id);
        var pkg = await packages.ImportAsync(new MemoryStream(Cmi5Zip("CompletedAndPassed")), "pw-cmi5.zip", null);
        Guid? lessonId = null;
        try
        {
            Assert.Equal(PackageStandard.Cmi5, pkg.Standard);
            Assert.Equal("https://pw/au/1", pkg.ActivityId);
            Assert.Equal("au/index.html", pkg.LaunchPath);
            Assert.Equal(0.7m, pkg.MasteryScore);
            var lesson = await courses.SaveLessonAsync(course.Id, null, new LessonInput { SectionId = section.Id, Title = "PW cmi5", Type = LessonType.Package, PackageId = pkg.Id });
            lessonId = lesson.Id;
            if (!await db.Set<Enrollment>().AnyAsync(e => e.UserId == cuong.Id && e.CourseId == course.Id))
                await sp.GetRequiredService<EnrollmentService>().EnrollSelfAsync(cuong.Id, course.Id);

            var actor = """{"objectType":"Agent","name":"Cường","account":{"homePage":"http://lms.test","name":"CUONG"}}""".Replace("CUONG", cuong.Id.ToString());
            await sp.GetRequiredService<Lms.Modules.Learning.Packages.Cmi5LaunchService>().PrepareAsync(cuong.Id, lesson.Id, pkg, actor, "http://lms.test/back");
            var launchData = await sp.GetRequiredService<Lms.Modules.Learning.Packages.XapiDocumentService>()
                .GetAsync(new(XapiDocumentKind.State, cuong.Id, "https://pw/au/1", lesson.Id), "LMS.LaunchData");
            Assert.Contains("CompletedAndPassed", System.Text.Encoding.UTF8.GetString(launchData!.Content));

            async Task<bool> Done() => await db.Set<LessonProgress>().AsNoTracking().AnyAsync(p => p.LessonId == lesson.Id && p.UserId == cuong.Id && p.Status == EnrollmentStatus.Completed);
            string St(string verb) => new System.Text.Json.Nodes.JsonObject
            {
                ["actor"] = System.Text.Json.Nodes.JsonNode.Parse(actor), ["verb"] = new System.Text.Json.Nodes.JsonObject { ["id"] = verb },
                ["object"] = new System.Text.Json.Nodes.JsonObject { ["id"] = "https://pw/au/1" },
                ["context"] = System.Text.Json.Nodes.JsonNode.Parse("{\"registration\":\"" + lesson.Id + "\",\"contextActivities\":{\"grouping\":[{\"id\":\"https://pw/course\"}]},\"instructor\":{\"mbox\":\"mailto:gv@demo.vn\"}}"),
            }.ToJsonString();
            await xapi.StoreAsync(cuong.Id, J(St(Lms.Modules.Learning.Packages.Cmi5Rules.Completed)), null);
            Assert.False(await Done());                                                     // CompletedAndPassed: mới completed
            await xapi.StoreAsync(cuong.Id, J(St(Lms.Modules.Learning.Packages.Cmi5Rules.Passed)), null);
            Assert.True(await Done());
            Assert.True(await db.Set<XapiStatement>().AnyAsync(x => x.Registration == lesson.Id && x.Verb == Lms.Modules.Learning.Packages.Cmi5Rules.Satisfied));

            // Lọc: agent (actor), related_activities (grouping), related_agents (instructor)
            var me = "account:http://lms.test|" + cuong.Id;
            Assert.Equal(4, (await xapi.QueryAsync(cuong.Id, new(Registration: lesson.Id, AgentKey: me))).Items.Count);          // launched, completed, passed, satisfied
            Assert.Empty((await xapi.QueryAsync(cuong.Id, new(Registration: lesson.Id, AgentKey: "mbox:mailto:khac@demo.vn"))).Items);
            Assert.Empty((await xapi.QueryAsync(cuong.Id, new(Activity: "https://pw/course", Registration: lesson.Id))).Items);
            Assert.Equal(2, (await xapi.QueryAsync(cuong.Id, new(Activity: "https://pw/course", Registration: lesson.Id, RelatedActivities: true))).Items.Count);
            Assert.Equal(2, (await xapi.QueryAsync(cuong.Id, new(Registration: lesson.Id, AgentKey: "mbox:mailto:gv@demo.vn", RelatedAgents: true))).Items.Count);
        }
        finally
        {
            if (lessonId is { } lid)
            {
                await db.Set<XapiStatement>().Where(x => x.Registration == lid).ExecuteDeleteAsync();
                await db.Set<XapiDocument>().Where(x => x.Registration == lid).ExecuteDeleteAsync();
                await db.Set<LessonProgress>().Where(p => p.LessonId == lid).ExecuteDeleteAsync();
                await db.Set<Lesson>().Where(l => l.Id == lid).ExecuteDeleteAsync();
            }
            await db.Set<Enrollment>().Where(e => e.UserId == cuong.Id && e.CourseId == course.Id).ExecuteDeleteAsync();
            await using (var clean = f.Scope()) await clean.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>().DeleteAsync(pkg.Id);
        }
    }

    [Fact]
    public async Task Cmi5_MultiAu_ImportsOnePackagePerAu_AndBuildsSection()
    {
        byte[] zipBytes;
        using (var ms = new MemoryStream())
        {
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("goi/cmi5.xml").Open()))
                    w.Write("""<courseStructure><course id="https://multi/c"><title><langstring>Gói nhiều AU</langstring></title></course><au id="https://multi/au/1"><title><langstring>Mở đầu</langstring></title><url>a/index.html</url></au><block id="https://multi/b"><title><langstring>Phần 2</langstring></title><au id="https://multi/au/2" moveOn="Completed"><title><langstring>Thực hành</langstring></title><url>b/index.html</url></au></block></courseStructure>""");
                foreach (var p in new[] { "goi/a/index.html", "goi/b/index.html" })
                    using (var w = new StreamWriter(zip.CreateEntry(p).Open())) w.Write("<html></html>");
            }
            zipBytes = ms.ToArray();
        }
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var courses = sp.GetRequiredService<CourseAdminService>();
        var packages = sp.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>();
        var storage = sp.GetRequiredService<Lms.SharedKernel.Abstractions.IFileStorage>();
        var course = await db.Set<Course>().AsNoTracking().FirstAsync(c => c.Code == "KN-01");

        var pkgs = await packages.ImportAllAsync(new MemoryStream(zipBytes), "multi.zip", null);
        Guid? sectionId = null;
        try
        {
            Assert.Equal(2, pkgs.Count);
            Assert.Equal(["Gói nhiều AU — Mở đầu", "Gói nhiều AU — Phần 2 — Thực hành"], pkgs.Select(p => p.Title));
            Assert.Equal(["goi/a/index.html", "goi/b/index.html"], pkgs.Select(p => p.LaunchPath));
            Assert.Single(pkgs.Select(p => p.StorageFolder).Distinct());       // dùng chung thư mục đã giải nén
            Assert.Equal("Completed", pkgs[1].MoveOn);

            var section = await courses.AddPackageSectionAsync(course.Id, pkgs[1].Id, null);
            sectionId = section.Id;
            Assert.Equal("Gói nhiều AU", section.Title);
            var lessons = await db.Set<Lesson>().AsNoTracking().Where(l => l.SectionId == section.Id).OrderBy(l => l.SortOrder).ToListAsync();
            Assert.Equal(["Mở đầu", "Phần 2 — Thực hành"], lessons.Select(l => l.Title));
            Assert.All(lessons, l => Assert.Equal(LessonType.Package, l.Type));
            Assert.Equal(pkgs.Select(p => (Guid?)p.Id), lessons.Select(l => l.PackageId));
        }
        finally
        {
            if (sectionId is { } sid)
            {
                await db.Set<Lesson>().Where(l => l.SectionId == sid).ExecuteDeleteAsync();
                await db.Set<CourseSection>().Where(x => x.Id == sid).ExecuteDeleteAsync();
            }
            var folder = storage.GetPhysicalPath(pkgs[0].StorageFolder);
            await using (var c1 = f.Scope()) await c1.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>().DeleteAsync(pkgs[0].Id);
            Assert.True(Directory.Exists(folder));                              // còn AU khác dùng thư mục
            await using (var c2 = f.Scope()) await c2.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.PackageService>().DeleteAsync(pkgs[1].Id);
            Assert.False(Directory.Exists(folder));
        }
    }
}

[Collection(DbCollection.Name)]
public class SharedTemplateTests(LmsFixture f)
{
    [Fact]
    public async Task PlatformTemplate_IsSharedAndCopiedIntoTenant()
    {
        Guid platformId;
        await using (var s0 = f.Scope(Guid.Empty))
            platformId = await s0.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lms.Modules.Organization.Domain.Tenant>().Where(t => t.IsPlatform).Select(t => t.Id).FirstAsync();
        var img = "0123456789abcdef0123456789abcdef_img.png";
        Guid templateId; string? srcFileKey; Guid? copyId = null; Guid sourceExamId = default, sourceBankId = default;
        await using (var sp = f.Scope(platformId))
        {
            var courses = sp.ServiceProvider.GetRequiredService<CourseAdminService>();
            var storage = sp.ServiceProvider.GetRequiredService<IFileStorage>();
            var t = await courses.SaveAsync(null, new CourseInput { Code = "PW-SHARED-" + Guid.NewGuid().ToString("N")[..4].ToUpper(), Title = "PW Khoá mẫu nền tảng", EstimatedMinutes = 20 });
            templateId = t.Id;
            var section = (await courses.GetAsync(t.Id)).Sections[0];
            var imgPath = storage.GetPhysicalPath($"{Lms.Modules.Learning.Application.EditorImageService.Folder(platformId)}/{img}");
            Directory.CreateDirectory(Path.GetDirectoryName(imgPath)!); await File.WriteAllBytesAsync(imgPath, [1, 2, 3]);
            await courses.SaveLessonAsync(t.Id, null, new LessonInput { SectionId = section.Id, Title = "Bài đọc", Type = LessonType.Text, Body = $"<p>Xem ảnh</p><img src=\"/files/editor/{platformId}/{img}\">" });
            var doc = await courses.SaveLessonAsync(t.Id, null, new LessonInput { SectionId = section.Id, Title = "Tài liệu", Type = LessonType.Document });
            await courses.AttachLessonFileAsync(t.Id, doc.Id, new MemoryStream("nội dung"u8.ToArray()), "tai-lieu.txt", 12);
            // Đề thi của khoá mẫu: 1 câu cố định + quy tắc lấy ngẫu nhiên từ cùng ngân hàng
            var banks = sp.ServiceProvider.GetRequiredService<QuestionBankService>();
            var bank = await banks.SaveAsync(null, "PW Ngân hàng mẫu " + Guid.NewGuid().ToString("N")[..4], null);
            var q1 = await banks.SaveQuestionAsync(bank.Id, null, new QuestionInput { Type = QuestionType.TrueFalse, Text = "PW câu 1", Points = 1, Options = [new() { Text = "Đúng", IsCorrect = true }, new() { Text = "Sai" }] });
            await banks.SaveQuestionAsync(bank.Id, null, new QuestionInput { Type = QuestionType.TrueFalse, Text = "PW câu 2", Points = 1, Options = [new() { Text = "Đúng" }, new() { Text = "Sai", IsCorrect = true }] });
            var examsAdmin = sp.ServiceProvider.GetRequiredService<ExamAdminService>();
            var exam = await examsAdmin.SaveAsync(null, new ExamInput { Title = "PW Đề mẫu", PassScorePercent = 60, MaxAttempts = 2 });
            await examsAdmin.AddQuestionsAsync(exam.Id, [q1.Id]);
            await examsAdmin.SetStatusAsync(exam.Id, ExamStatus.Published);
            sourceExamId = exam.Id; sourceBankId = bank.Id;
            await courses.SaveLessonAsync(t.Id, null, new LessonInput { SectionId = section.Id, Title = "Bài thi", Type = LessonType.Exam, ExamId = exam.Id });
            srcFileKey = (await courses.GetAsync(t.Id)).Lessons.First(l => l.Title == "Tài liệu").FileKey;
            await courses.SetTemplateAsync(t.Id, true);
            await sp.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.SharedTemplateService>().SetSharedAsync(t.Id, true);
        }
        try
        {
            await using var s = f.Scope();
            var shared = s.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Application.SharedTemplateService>();
            var storage = s.ServiceProvider.GetRequiredService<IFileStorage>();
            await Assert.ThrowsAsync<ForbiddenException>(() => shared.SetSharedAsync(templateId, false));            // doanh nghiệp thường không chia sẻ được
            var item = Assert.Single(await shared.ListAsync(), x => x.Id == templateId);
            Assert.Equal(3, item.LessonCount);
            var r = await shared.CreateFromSharedAsync(templateId, "PW-FROM-SHARED", "Khoá từ mẫu dùng chung");
            copyId = r.Course.Id;
            Assert.Equal(0, r.ExamLessonsToFix);                                                        // đề thi đã được sao chép và gắn vào bài
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            var lessons = await db.Set<Lesson>().AsNoTracking().Where(l => l.CourseId == copyId).ToListAsync();
            Assert.Equal(3, lessons.Count);
            Assert.All(lessons, l => Assert.Equal(f.DemoTenantId, l.TenantId));
            var docCopy = lessons.Single(l => l.Title == "Tài liệu");
            Assert.NotEqual(srcFileKey, docCopy.FileKey);
            Assert.StartsWith(f.DemoTenantId.ToString(), docCopy.FileKey);
            Assert.True(File.Exists(storage.GetPhysicalPath(docCopy.FileKey!)));
            var body = lessons.Single(l => l.Title == "Bài đọc").Body!;
            Assert.Contains($"/files/editor/{f.DemoTenantId}/{img}", body);
            Assert.True(File.Exists(storage.GetPhysicalPath($"{Lms.Modules.Learning.Application.EditorImageService.Folder(f.DemoTenantId)}/{img}")));
            var examLesson = lessons.Single(l => l.Title == "Bài thi");
            Assert.NotNull(examLesson.ExamId);
            Assert.NotEqual(sourceExamId, examLesson.ExamId);
            var copiedExam = await db.Set<Exam>().AsNoTracking().Include(x => x.Questions).SingleAsync(x => x.Id == examLesson.ExamId);   // lọc tenant: thuộc doanh nghiệp demo
            Assert.Equal("PW Đề mẫu", copiedExam.Title);
            Assert.Equal(ExamStatus.Published, copiedExam.Status);
            Assert.Single(copiedExam.Questions);
            var copiedQ = await db.Set<Question>().AsNoTracking().SingleAsync(x => x.Id == copiedExam.Questions[0].QuestionId);
            Assert.Equal(2, await db.Set<Question>().CountAsync(x => x.BankId == copiedQ.BankId));             // cả ngân hàng được sao chép
            Assert.NotEqual(sourceBankId, copiedQ.BankId);
            await Assert.ThrowsAsync<ValidationException>(() => shared.CreateFromSharedAsync(templateId, "PW-FROM-SHARED", "Trùng mã"));
        }
        finally
        {
            await using var c = f.Scope(Guid.Empty);
            var db = c.ServiceProvider.GetRequiredService<LmsDbContext>();
            foreach (var id in new[] { templateId, copyId ?? Guid.Empty })
            {
                await db.Set<Lesson>().IgnoreQueryFilters().Where(l => l.CourseId == id).ExecuteDeleteAsync();
                await db.Set<CourseSection>().IgnoreQueryFilters().Where(x => x.CourseId == id).ExecuteDeleteAsync();
                await db.Set<Course>().IgnoreQueryFilters().Where(x => x.Id == id).ExecuteDeleteAsync();
            }
        }
    }
}

[Collection(DbCollection.Name)]
public class GroupReportTests(LmsFixture f)
{
    [Fact]
    public async Task ComplianceAndCustomReport_FilterByGroup()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var admin = await f.DemoUserAsync("admin@demo.vn");
        await using var s = f.Scope();
        var groups = s.ServiceProvider.GetRequiredService<Lms.Modules.Organization.Application.UserGroupService>();
        var g = await groups.SaveAsync(null, "PW nhóm báo cáo " + Guid.NewGuid().ToString("N")[..6], null);
        Guid? reportId = null;
        var custom = s.ServiceProvider.GetRequiredService<CustomReportService>();
        try
        {
            await groups.SetMembersAsync(g.Id, [an.Id], replace: false);
            var compliance = s.ServiceProvider.GetRequiredService<ComplianceReportService>();
            var all = await compliance.BuildAsync(new ComplianceFilter(null, null));
            var only = await compliance.BuildAsync(new ComplianceFilter(null, null, GroupId: g.Id));
            Assert.True(all.Rows.Select(r => r.Target.UserId).Distinct().Count() > 1);
            Assert.NotEmpty(only.Rows);
            Assert.All(only.Rows, r => Assert.Equal(an.Id, r.Target.UserId));
            var history = await compliance.HistoryAsync(new ComplianceFilter(null, null, GroupId: g.Id), PeriodKind.Month, 3, TimeZoneInfo.Utc);
            Assert.Equal(only.Totals.Total, history[^1].Total);

            reportId = await custom.SaveAsync(admin.Id, new CustomReportInput { Name = "PW theo nhóm", Dataset = ReportDataset.Assignments, GroupId = g.Id, Columns = ["email"] });
            var table = await custom.RunAsync(await custom.GetAsync(reportId.Value, admin.Id), canSeeAll: true, canSeeTeam: true);
            Assert.NotEmpty(table.Rows);
            Assert.All(table.Rows, r => Assert.Equal("an@demo.vn", r[0]));
        }
        finally
        {
            if (reportId is { } id) await custom.DeleteAsync(id, admin.Id);
            await groups.DeleteAsync(g.Id);
        }
    }
}

[Collection(DbCollection.Name)]
public class DynamicGroupTests(LmsFixture f)
{
    [Fact]
    public async Task NewHire_JoinsDynamicGroup_AndGetsAssigned()
    {
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var groups = sp.GetRequiredService<Lms.Modules.Organization.Application.UserGroupService>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var course = await db.Set<Course>().AsNoTracking().FirstAsync(c => c.Code == "HN-01");
        var g = await groups.SaveDynamicAsync(null, "PW Nhân viên mới " + Guid.NewGuid().ToString("N")[..6], null, new(null, true, null, 30), today);
        Guid? assignmentId = null, newUser = null;
        try
        {
            var before = (await groups.MembersAsync(g.Id)).Count;   // dữ liệu demo: HireDate 6 tháng trước → không ai
            Assert.Equal(0, before);
            await Assert.ThrowsAsync<ValidationException>(() => groups.SetMembersAsync(g.Id, [Guid.NewGuid()], false));   // không thêm tay
            var a = await sp.GetRequiredService<AssignmentService>().SaveAsync(null, new AssignmentInput
            {
                Title = "PW hội nhập nhân viên mới", TargetType = AssignmentTargetType.Course, CourseId = course.Id, IsMandatory = false,
                Audiences = [new AudienceRule(AudienceKind.Group, g.Id, false)],
            });
            assignmentId = a.Id;
            var roles = await db.Set<Role>().AsNoTracking().Where(r => r.Name == DefaultRoles.Learner).Select(r => r.Id).ToListAsync();
            newUser = (await sp.GetRequiredService<Lms.Modules.Organization.Application.UserService>().CreateAsync(new Lms.Modules.Organization.Application.UserInput
            {
                FullName = "PW Nhân viên mới", Email = $"pw.new.{Guid.NewGuid():N}"[..20] + "@demo.vn", HireDate = today.AddDays(-3), RoleIds = roles, Password = "Demo@2026xx",
            })).User.Id;
            Assert.Equal(1, await groups.RefreshDynamicAsync(today));
            Assert.Equal([newUser.Value], (await groups.MembersAsync(g.Id)).Select(m => m.UserId));
            Assert.Equal(0, await groups.RefreshDynamicAsync(today));                                   // không đổi → không ghi
            Assert.Equal(1, (await sp.GetRequiredService<AssignmentService>().SyncAsync(a.Id)).Added);  // được giao ngay
            Assert.Equal(1, await groups.RefreshDynamicAsync(today.AddDays(40)));                      // hết 30 ngày → ra khỏi nhóm
            Assert.Empty(await groups.MembersAsync(g.Id));
        }
        finally
        {
            if (assignmentId is { } aid)
            {
                await db.Set<AssignmentTarget>().Where(t => t.AssignmentId == aid).ExecuteDeleteAsync();
                await db.Set<TrainingAssignment>().Where(t => t.Id == aid).ExecuteDeleteAsync();
            }
            if (newUser is { } uid)
            {
                await db.Set<Enrollment>().Where(e => e.UserId == uid).ExecuteDeleteAsync();
                await db.Set<User>().Where(u => u.Id == uid).ExecuteUpdateAsync(x => x.SetProperty(u => u.Status, UserStatus.Inactive));
            }
            await db.Set<Lms.Modules.Organization.Domain.UserGroup>().Where(x => x.Id == g.Id).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class MultiServerStateTests(LmsFixture f)
{
    [Fact]
    public async Task Cmi5Token_IsOneTime_PerUser_AndWorksAcrossScopes()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var binh = await f.DemoUserAsync("binh@demo.vn");
        string token;
        await using (var s1 = f.Scope()) token = await s1.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.Cmi5TokenService>().IssueAsync(an.Id);
        await using (var s2 = f.Scope())   // "máy chủ khác": scope mới, chỉ dựa vào database
        {
            var tokens = s2.ServiceProvider.GetRequiredService<Lms.Modules.Learning.Packages.Cmi5TokenService>();
            Assert.Null(await tokens.RedeemAsync(token, binh.Id));       // người khác không dùng được
            Assert.NotNull(await tokens.RedeemAsync(token, an.Id));
            Assert.Null(await tokens.RedeemAsync(token, an.Id));         // chỉ một lần
            Assert.Null(await tokens.RedeemAsync("sai", an.Id));
            Assert.False(await s2.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Cmi5FetchToken>().AnyAsync(t => t.TokenHash == token));   // không lưu mã gốc
        }
    }

    [Fact]
    public async Task JobHeartbeat_PersistsPerMachine()
    {
        await using var s = f.Scope(Guid.Empty);
        var hb = new Lms.Infrastructure.Jobs.JobHeartbeat(s.ServiceProvider.GetRequiredService<IServiceScopeFactory>());
        var name = "PW job " + Guid.NewGuid().ToString("N")[..6];
        var now = DateTime.UtcNow;
        hb.Started(name, now.AddSeconds(-2)); hb.Finished(name, now);
        await hb.PersistAsync(name);
        hb.Started(name, now.AddSeconds(1)); hb.Failed(name, "lỗi thử", now.AddSeconds(2)); hb.Finished(name, now.AddSeconds(3));
        await hb.PersistAsync(name);
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var beat = Assert.Single(await Lms.Infrastructure.Jobs.JobHeartbeat.AllAsync(db, DateTime.UtcNow), b => b.Name == name);
        Assert.Equal(2, beat.Runs);
        Assert.Equal("lỗi thử", beat.LastError);
        Assert.Equal(Lms.Infrastructure.Jobs.JobHeartbeat.MachineName, beat.Machine);
        await db.Set<JobHeartbeatRecord>().Where(r => r.Name == name).ExecuteDeleteAsync();
    }
}

[Collection(DbCollection.Name)]
public class ExamAccessTests(LmsFixture f)
{
    [Fact]
    public async Task Exam_RequiresEnrollment()
    {
        var admin = await f.DemoUserAsync("admin@demo.vn");   // không ghi danh AT-01? kiểm tra theo người chưa có ghi danh nào với khoá chứa đề
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var exam = await db.Set<Exam>().AsNoTracking().FirstAsync(e => e.Title == "Kiểm tra An toàn thông tin");
        var lesson = await db.Set<Lesson>().AsNoTracking().FirstAsync(l => l.ExamId == exam.Id);
        var outsider = await db.Set<User>().AsNoTracking()
            .Where(u => !db.Set<Enrollment>().Any(e => e.UserId == u.Id && e.CourseId == lesson.CourseId)).Select(u => u.Id).FirstOrDefaultAsync();
        if (outsider == Guid.Empty)   // dữ liệu demo giao AT-01 cho mọi người: tạm bỏ ghi danh của admin
        {
            outsider = admin.Id;
            await db.Set<Enrollment>().Where(e => e.UserId == outsider && e.CourseId == lesson.CourseId).ExecuteUpdateAsync(x => x.SetProperty(e => e.UserId, Guid.Empty));
        }
        try
        {
            var attempts = s.ServiceProvider.GetRequiredService<AttemptService>();
            Assert.Equal("Bạn cần ghi danh khoá học trước khi học.", (await attempts.GetInfoAsync(outsider, exam.Id)).Reason);
            await Assert.ThrowsAsync<ValidationException>(() => attempts.StartAsync(outsider, exam.Id));
        }
        finally
        {
            await db.Set<Enrollment>().Where(e => e.UserId == Guid.Empty && e.CourseId == lesson.CourseId).ExecuteUpdateAsync(x => x.SetProperty(e => e.UserId, outsider));
        }
    }
}

[Collection(DbCollection.Name)]
public class LessonLockTests(LmsFixture f)
{
    [Fact]
    public async Task LearnerCannotSkipSequence_ViaApi()
    {
        var cuong = await f.DemoUserAsync("cuong@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var course = await db.Set<Course>().AsNoTracking().FirstAsync(c => c.Code == "AT-01");   // học theo thứ tự
        var video = await db.Set<Lesson>().AsNoTracking().FirstAsync(l => l.CourseId == course.Id && l.Type == LessonType.Video);
        var progress = s.ServiceProvider.GetRequiredService<ProgressService>();
        if (await progress.LessonBlockReasonAsync(cuong.Id, video.Id) is null) return;   // đã học bài trước ở test khác
        await Assert.ThrowsAsync<ForbiddenException>(() => progress.RecordVideoAsync(cuong.Id, video.Id, 300, 300, 120));
        Assert.False(await db.Set<LessonProgress>().AnyAsync(p => p.UserId == cuong.Id && p.LessonId == video.Id && p.Status == EnrollmentStatus.Completed));
    }
}

[Collection(DbCollection.Name)]
public class TenantExportTests(LmsFixture f)
{
    [Fact]
    public async Task Export_ContainsTenantData_WithoutSecrets_AndIsAudited()
    {
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var settings = sp.GetRequiredService<Lms.SharedKernel.Abstractions.ITenantSettings>();
        var before = await settings.GetAsync("scim.token_hash");
        await settings.SetAsync("scim.token_hash", "bi-mat-khong-duoc-xuat");
        try
        {
            using var ms = new MemoryStream();
            var result = await sp.GetRequiredService<Lms.Infrastructure.Export.TenantExportService>().WriteAsync(f.DemoTenantId, ms, includeFiles: false);
            Assert.Equal("demo", result.TenantCode);
            ms.Position = 0;
            using var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read);
            string Read(string name) { using var r = new StreamReader(zip.GetEntry(name)!.Open()); return r.ReadToEnd(); }

            Assert.NotNull(zip.GetEntry("README.txt"));
            foreach (var t in new[] { "org.users", "org.tenants", "learning.enrollments", "assessment.exam_attempts", "assessment.certificates", "training.assignments", "audit.audit_logs" })
                Assert.NotNull(zip.GetEntry($"data/{t}.csv"));
            Assert.Null(zip.GetEntry("data/org.job_heartbeats.csv"));
            Assert.Null(zip.GetEntry("data/engagement.device_tokens.csv"));

            var users = Read("data/org.users.csv");
            Assert.Contains("an@demo.vn", users);
            Assert.DoesNotContain("PasswordHash", users);
            Assert.DoesNotContain("SecurityStamp", users);
            Assert.DoesNotContain("TwoFactorSecret", users);
            var demoUsers = await db.Set<Lms.Modules.Organization.Domain.User>().CountAsync();
            Assert.Equal(demoUsers + 1, users.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);   // + dòng tiêu đề

            // Bảng con không có TenantId: chỉ vai trò của người dùng doanh nghiệp này
            var demoUserIds = (await db.Set<Lms.Modules.Organization.Domain.User>().Select(u => u.Id).ToListAsync()).Select(x => x.ToString()).ToHashSet();
            var roleRows = Read("data/org.user_roles.csv").Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            Assert.NotEmpty(roleRows);
            Assert.All(roleRows, r => Assert.Contains(r.Split(',')[0].Trim('\uFEFF'), demoUserIds));

            Assert.Single(Read("data/org.tenants.csv").Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1));
            Assert.DoesNotContain("bi-mat-khong-duoc-xuat", Read("data/org.tenant_settings.csv"));
            Assert.DoesNotContain("scim.token_hash", Read("data/org.tenant_settings.csv"));
            Assert.True(await db.Set<Lms.Infrastructure.Persistence.AuditLog>().AnyAsync(a => a.TenantId == f.DemoTenantId && a.Action == "Export"));
        }
        finally
        {
            await settings.SetAsync("scim.token_hash", before);
        }
    }
}

[Collection(DbCollection.Name)]
public class EmailQueueTests(LmsFixture f)
{
    private sealed class FakeSender(string failFor) : Lms.SharedKernel.Abstractions.IEmailSender
    {
        public System.Collections.Concurrent.ConcurrentBag<string> Sent { get; } = [];
        public bool IsConfigured => true;
        public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default, Lms.SharedKernel.Abstractions.EmailAttachment? attachment = null)
        {
            await Task.Delay(20, ct);
            if (to == failFor) throw new System.Net.Mail.SmtpException("Máy chủ từ chối");
            Sent.Add(to);
        }
    }

    [Fact]
    public async Task Notify_Enqueues_ThenWorkerSendsInParallel_RetriesAndGivesUp()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        var fake = new FakeSender("loi@demo.vn");
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var marker = "Hàng đợi " + Guid.NewGuid().ToString("N")[..8];
        try
        {
            // Thông báo có email → chỉ xếp hàng (không gửi ngay), cùng giao dịch với chuông
            var notifier = ActivatorUtilities.CreateInstance<Lms.Modules.Engagement.Application.NotificationService>(sp, (Lms.SharedKernel.Abstractions.IEmailSender)fake);
            await notifier.NotifyAsync(an.Id, marker, "Nội dung", null, sendEmail: true);
            Assert.Empty(fake.Sent);
            var queued = await db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().AsNoTracking().SingleAsync(m => m.Subject.Contains(marker));
            Assert.Equal("an@demo.vn", queued.To);
            Assert.NotNull(queued.NotificationId);

            var queue = ActivatorUtilities.CreateInstance<Lms.Modules.Engagement.Application.EmailQueueService>(sp, (Lms.SharedKernel.Abstractions.IEmailSender)fake);
            for (var i = 0; i < 5; i++) queue.Enqueue($"nv{i}@demo.vn", marker + " lô", "<p>x</p>");
            var bad = queue.Enqueue("loi@demo.vn", marker + " lỗi", "<p>x</p>");
            await db.SaveChangesAsync();
            Assert.Contains(f.DemoTenantId, await Lms.Modules.Engagement.Application.EmailQueueService.TenantsWithDueAsync(db, DateTime.UtcNow, default));

            var r = await queue.SendDueAsync(100, 4);
            Assert.Equal(6, r.Sent);
            Assert.Equal(1, r.Retrying);
            Assert.Contains("an@demo.vn", fake.Sent);
            Assert.True(await db.Set<Lms.Modules.Engagement.Domain.Notification>().AsNoTracking().AnyAsync(n => n.Id == queued.NotificationId && n.EmailSent));
            var b = await db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().AsNoTracking().SingleAsync(m => m.Id == bad.Id);
            Assert.Equal(Lms.Modules.Engagement.Domain.EmailStatus.Pending, b.Status);
            Assert.Equal(1, b.Attempts);
            Assert.True(b.NextAttemptAt > DateTime.UtcNow);                       // chờ 1 phút mới thử lại
            Assert.Equal(0, (await queue.SendDueAsync(100, 4)).Retrying);         // chưa đến hạn

            // Lần thử cuối vẫn lỗi → hết lượt, hiện ở danh sách email lỗi, gửi lại được
            await db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().Where(m => m.Id == bad.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.Attempts, Lms.Modules.Engagement.Application.EmailRetryPolicy.MaxAttempts - 1).SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
            db.ChangeTracker.Clear();
            Assert.Equal(1, (await queue.SendDueAsync(100, 4)).Failed);
            Assert.Contains(await queue.RecentFailedAsync(), m => m.Id == bad.Id);
            Assert.Equal(1, await queue.RetryAsync(bad.Id));
            Assert.Equal(Lms.Modules.Engagement.Domain.EmailStatus.Pending, (await db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().AsNoTracking().SingleAsync(m => m.Id == bad.Id)).Status);
        }
        finally
        {
            await db.Set<Lms.Modules.Engagement.Domain.EmailMessage>().Where(m => m.Subject.Contains(marker)).ExecuteDeleteAsync();
            await db.Set<Lms.Modules.Engagement.Domain.Notification>().Where(n => n.Title == marker).ExecuteDeleteAsync();
            await db.Set<SystemIncident>().Where(i => i.Message.Contains("Máy chủ từ chối")).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class DataExportTests(LmsFixture f)
{
    [Fact]
    public async Task BackgroundExport_RequestRunDownloadExpire()
    {
        var admin = await f.DemoUserAsync("admin@demo.vn");
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var exports = sp.GetRequiredService<Lms.Infrastructure.Export.DataExportService>();
        var storage = sp.GetRequiredService<Lms.SharedKernel.Abstractions.IFileStorage>();
        var row = await exports.RequestAsync(admin.Id, includeFiles: false);
        try
        {
            await Assert.ThrowsAsync<Lms.SharedKernel.Errors.ValidationException>(() => exports.RequestAsync(admin.Id, false));   // một lần tại một thời điểm
            Assert.Equal(row.Id, (await Lms.Infrastructure.Export.DataExportService.NextAsync(db, DateTime.UtcNow, default))?.Id);

            await using (var run = f.Scope()) await run.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.DataExportService>().RunAsync(row.Id);
            var done = await db.Set<Lms.Modules.Organization.Domain.DataExport>().AsNoTracking().SingleAsync(x => x.Id == row.Id);
            Assert.Equal(Lms.Modules.Organization.Domain.DataExportStatus.Ready, done.Status);
            Assert.StartsWith($"exports/{f.DemoTenantId}/", done.FileKey);
            Assert.True(done.Tables > 50);
            Assert.True(await db.Set<Lms.Modules.Engagement.Domain.Notification>().AnyAsync(n => n.UserId == admin.Id && n.Title == "Dữ liệu doanh nghiệp đã sẵn sàng để tải"));

            await using (var dl = f.Scope())
            {
                var (path, name) = await dl.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.DataExportService>().OpenAsync(row.Id);
                Assert.StartsWith("du-lieu-demo-", name);
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                Assert.NotNull(zip.GetEntry("data/org.users.csv"));
            }

            // Hết 24 giờ: xoá file, giữ dòng lịch sử
            await db.Set<Lms.Modules.Organization.Domain.DataExport>().Where(x => x.Id == row.Id).ExecuteUpdateAsync(x => x.SetProperty(e => e.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
            db.ChangeTracker.Clear();   // như worker: đọc trạng thái mới trong database
            Assert.Equal(1, await Lms.Infrastructure.Export.DataExportService.ExpireAsync(db, storage, DateTime.UtcNow, default));
            Assert.False(File.Exists(storage.GetPhysicalPath(done.FileKey!)));
            await using (var dl2 = f.Scope())
                await Assert.ThrowsAsync<Lms.SharedKernel.Errors.ValidationException>(() => dl2.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.DataExportService>().OpenAsync(row.Id));
        }
        finally
        {
            await db.Set<Lms.Modules.Organization.Domain.DataExport>().Where(x => x.Id == row.Id).ExecuteDeleteAsync();
            await db.Set<Lms.Modules.Engagement.Domain.Notification>().Where(n => n.UserId == admin.Id && n.Link == "/Admin/Export").ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class AnonymizationTests(LmsFixture f)
{
    [Fact]
    public async Task Anonymize_ReplacesPersonalData_KeepsHistory_AndAutoRuns()
    {
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var users = sp.GetRequiredService<UserService>();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (u, _) = await users.CreateAsync(new UserInput { FullName = "Nguyễn Nghỉ Việc", Email = $"nghi{tag}@demo.vn", Phone = "0901234567", EmployeeCode = "NV" + tag });
        var (u2, _) = await users.CreateAsync(new UserInput { FullName = "Trần Nghỉ Lâu", Email = $"nghilau{tag}@demo.vn" });
        var lesson = await db.Set<Lesson>().AsNoTracking().FirstAsync();
        try
        {
            db.Add(new LessonNote { UserId = u.Id, CourseId = lesson.CourseId, LessonId = lesson.Id, Text = "Ghi chú riêng" });
            db.Add(new Lms.Modules.Engagement.Domain.Notification { UserId = u.Id, Title = "Chào", Message = "Nội dung" });
            db.Add(new Lms.Modules.Training.Domain.InstructorProfile { UserId = u.Id, FullName = "Nguyễn Nghỉ Việc", Email = $"nghi{tag}@demo.vn", Phone = "0901234567" });
            var manager = await f.DemoUserAsync("admin@demo.vn");
            db.Add(new Lms.Modules.Engagement.Domain.Notification { UserId = manager.Id, Title = "Nhân viên quá hạn đào tạo", Message = "Nguyễn Nghỉ Việc chưa hoàn thành \"An toàn\"" });
            db.Add(new ScormRuntime { UserId = u.Id, LessonId = lesson.Id, PackageId = Guid.NewGuid(), DataJson = """{"cmi.core.student_name":"Nguyễn Nghỉ Việc","cmi.core.lesson_status":"completed"}""" });
            db.Add(new XapiStatement { StatementId = Guid.NewGuid(), UserId = u.Id, Verb = "v", ActivityId = "a", Timestamp = DateTime.UtcNow,
                Raw = """{"actor":{"name":"Nguyễn Nghỉ Việc","account":{"homePage":"x","name":"y"}}}""" });
            await db.SaveChangesAsync();

            var anonymizer = sp.GetRequiredService<UserAnonymizer>();
            await Assert.ThrowsAsync<ValidationException>(() => anonymizer.AnonymizeAsync(u.Id));      // còn hoạt động
            await users.UpdateAsync(u.Id, new UserInput { FullName = u.FullName, Email = u.Email, Phone = u.Phone, EmployeeCode = u.EmployeeCode, Status = UserStatus.Inactive });
            db.ChangeTracker.Clear();
            Assert.NotNull((await db.Set<User>().AsNoTracking().SingleAsync(x => x.Id == u.Id)).DeactivatedAt);

            await anonymizer.AnonymizeAsync(u.Id);
            db.ChangeTracker.Clear();
            var after = await db.Set<User>().AsNoTracking().SingleAsync(x => x.Id == u.Id);
            Assert.Equal(AnonymizationRules.NameFor(u.Id), after.FullName);
            Assert.EndsWith("@an-danh.invalid", after.Email);
            Assert.Null(after.Phone);
            Assert.Null(after.EmployeeCode);
            Assert.Null(after.PasswordHash);
            Assert.NotNull(after.AnonymizedAt);
            Assert.False(await db.Set<LessonNote>().AnyAsync(n => n.UserId == u.Id));
            Assert.False(await db.Set<Lms.Modules.Engagement.Domain.Notification>().AnyAsync(n => n.UserId == u.Id));
            var ins = await db.Set<Lms.Modules.Training.Domain.InstructorProfile>().AsNoTracking().SingleAsync(i => i.UserId == u.Id);
            Assert.Equal(after.FullName, ins.FullName);
            Assert.Null(ins.Phone);
            var raw = (await db.Set<XapiStatement>().AsNoTracking().SingleAsync(x => x.UserId == u.Id)).Raw;
            Assert.DoesNotContain("Nghỉ Việc", raw);
            // Thông báo của người khác: thay tên; dữ liệu SCORM: bỏ tên, giữ trạng thái học
            var mgrNote = await db.Set<Lms.Modules.Engagement.Domain.Notification>().AsNoTracking().SingleAsync(n => n.Message.Contains("chưa hoàn thành \"An toàn\"") && n.Message.Contains(after.FullName));
            Assert.DoesNotContain("Nghỉ Việc", mgrNote.Message);
            var scorm = (await db.Set<ScormRuntime>().AsNoTracking().SingleAsync(r => r.UserId == u.Id)).DataJson;
            Assert.DoesNotContain("Nghỉ Việc", scorm);
            Assert.Contains("completed", scorm);
            // Không còn tên cũ trong chi tiết nhật ký kiểm toán của bất kỳ bản ghi nào (VD hồ sơ giảng viên)
            Assert.False(await db.Database.SqlQueryRaw<int>("SELECT 1 AS \"Value\" FROM audit.audit_logs WHERE \"Changes\"::text LIKE '%Nghỉ Việc%'").AnyAsync());
            // Nhật ký kiểm toán: không còn họ tên/email cũ, có dòng "Anonymize"
            var audits = await db.Set<Lms.Infrastructure.Persistence.AuditLog>().AsNoTracking().Where(a => a.EntityType == "User" && a.EntityId == u.Id.ToString()).ToListAsync();
            Assert.Contains(audits, a => a.Action == "Anonymize");
            Assert.DoesNotContain(audits, a => a.Changes != null && a.Changes.Contains("Nghỉ Việc"));
            await Assert.ThrowsAsync<ValidationException>(() => users.UpdateAsync(u.Id, new UserInput { FullName = "Khôi phục", Email = $"x{tag}@demo.vn", Status = UserStatus.Active }));

            // Tự ẩn danh: ngưng hoạt động quá số tháng cấu hình
            await users.UpdateAsync(u2.Id, new UserInput { FullName = u2.FullName, Email = u2.Email, Status = UserStatus.Inactive });
            await db.Set<User>().Where(x => x.Id == u2.Id).ExecuteUpdateAsync(x => x.SetProperty(e => e.DeactivatedAt, DateTime.UtcNow.AddMonths(-13)));
            var settings = sp.GetRequiredService<ITenantSettings>();
            Assert.Equal(0, await anonymizer.AnonymizeDueAsync());                      // chưa bật
            await settings.SetAsync(SettingKeys.AnonymizeAfterMonths, "12");
            Assert.Equal(1, await anonymizer.AnonymizeDueAsync());
            Assert.NotNull((await db.Set<User>().AsNoTracking().SingleAsync(x => x.Id == u2.Id)).AnonymizedAt);
        }
        finally
        {
            await sp.GetRequiredService<ITenantSettings>().SetAsync(SettingKeys.AnonymizeAfterMonths, null);
            var ids = new[] { u.Id, u2.Id };
            await db.Set<XapiStatement>().Where(x => x.UserId == u.Id).ExecuteDeleteAsync();
            await db.Set<LessonNote>().Where(x => ids.Contains(x.UserId)).ExecuteDeleteAsync();
            await db.Set<Lms.Modules.Engagement.Domain.Notification>().Where(x => ids.Contains(x.UserId)).ExecuteDeleteAsync();
            await db.Set<Lms.Modules.Training.Domain.InstructorProfile>().Where(x => x.UserId == u.Id).ExecuteDeleteAsync();
            await db.Set<Lms.Modules.Engagement.Domain.Notification>().Where(x => x.Title == "Nhân viên quá hạn đào tạo" && x.Message.Contains("chưa hoàn thành \"An toàn\"")).ExecuteDeleteAsync();
            await db.Set<ScormRuntime>().Where(x => x.UserId == u.Id).ExecuteDeleteAsync();
            // Tạo người dùng làm hệ thống tự giao đào tạo/ghi danh/nhóm động: dọn mọi bảng có cột UserId của 2 người thử
            var tables = await db.Database.SqlQueryRaw<string>("""
                SELECT format('%I.%I', table_schema, table_name) AS "Value" FROM information_schema.columns
                WHERE column_name = 'UserId' AND table_schema IN ('org','learning','assessment','training','engagement')
                  AND table_name IN (SELECT table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE')
                """).ToListAsync();
            for (var pass = 0; pass < 3; pass++)   // vài vòng vì khoá ngoại giữa các bảng con
                foreach (var t in tables)
                    try { await db.Database.ExecuteSqlRawAsync($"DELETE FROM {t} WHERE \"UserId\" = ANY(@p0)", [new Npgsql.NpgsqlParameter("p0", ids)]); }
                    catch (Npgsql.PostgresException) { }
            await db.Set<User>().Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class EmailTemplateLanguageTests(LmsFixture f)
{
    [Fact]
    public async Task EnglishTemplate_IsUsedForEnglishRecipients_VietnameseOtherwise()
    {
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var settings = sp.GetRequiredService<ITenantSettings>();
        var kind = EmailKinds.TrainingDueSoon;
        var keys = new[] { EmailKinds.SubjectKey(kind), EmailKinds.En(EmailKinds.SubjectKey(kind)), EmailKinds.En(EmailKinds.LayoutGreeting) };
        var before = new Dictionary<string, string?>();
        foreach (var k in keys) before[k] = await settings.GetAsync(k);
        try
        {
            await settings.SetAsync(EmailKinds.SubjectKey(kind), "Sắp hạn: {{DotGiao}}");
            await settings.SetAsync(EmailKinds.En(EmailKinds.SubjectKey(kind)), "Due soon: {{DotGiao}}");
            await settings.SetAsync(EmailKinds.En(EmailKinds.LayoutGreeting), "Dear {{HoTen}},");
            var values = new Dictionary<string, string?> { ["DotGiao"] = "An toàn", ["Han"] = "31/12/2026" };
            await using (var c1 = f.Scope())
            {
                var en = await c1.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.EmailComposer>().ComposeAsync(kind, "An", "t", "m", null, values, default, "en");
                Assert.EndsWith("Due soon: An toàn", en.Subject);
                Assert.Contains("Dear An,", en.Html);
            }
            await using (var c2 = f.Scope())
            {
                var vi = await c2.ServiceProvider.GetRequiredService<Lms.Modules.Engagement.Application.EmailComposer>().ComposeAsync(kind, "An", "t", "m", null, values, default, null);
                Assert.EndsWith("Sắp hạn: An toàn", vi.Subject);
                Assert.DoesNotContain("Dear", vi.Html);
            }
        }
        finally
        {
            foreach (var (k, v) in before) await settings.SetAsync(k, v);
        }
    }
}

[Collection(DbCollection.Name)]
public class TenantImportTests(LmsFixture f)
{
    [Fact]
    public async Task ExportPurgeImport_RoundTrip_RestoresTenant()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var code = "imp" + tag;
        Guid tenantId;
        await using (var s0 = f.Scope(Guid.Empty))
            tenantId = (await s0.ServiceProvider.GetRequiredService<TenantService>().CreateAsync(code, "Doanh nghiệp nhập thử", $"admin@{code}.vn", "Quản trị Nhập", "Mat-khau-dai-2026!", null)).Id;
        var zipPath = Path.Combine(Path.GetTempPath(), $"lms-import-test-{tag}.zip");
        try
        {
            Guid adminId;
            await using (var s1 = f.Scope(tenantId))
            {
                var db1 = s1.ServiceProvider.GetRequiredService<LmsDbContext>();
                adminId = await db1.Set<User>().Where(u => u.Email == $"admin@{code}.vn").Select(u => u.Id).SingleAsync();
                db1.Add(new Department { Code = "P1", Name = " Phòng có khoảng trắng " });
                db1.Add(new Lms.Modules.Engagement.Domain.Notification { UserId = adminId, Title = "=SUM(1)", Message = "dòng 1\ndòng \"2\"" });
                await db1.SaveChangesAsync();
            }
            async Task<Dictionary<string, long>> CountsAsync()
            {
                await using var s = f.Scope(Guid.Empty);
                var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
                var tables = await db.Database.SqlQueryRaw<string>("""
                    SELECT format('%I.%I', c.table_schema, c.table_name) AS "Value" FROM information_schema.columns c
                    JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
                    WHERE c.column_name = 'TenantId' AND c.table_schema IN ('org','learning','assessment','training','engagement')
                      AND c.table_name NOT IN ('outbox_messages','failed_events','cmi5_fetch_tokens','device_tokens')
                    """).ToListAsync();
                var map = new Dictionary<string, long>();
                foreach (var t in tables)
                    map[t] = await db.Database.SqlQueryRaw<long>($"SELECT count(*) AS \"Value\" FROM {t} WHERE \"TenantId\" = @p0", new Npgsql.NpgsqlParameter("p0", tenantId)).SingleAsync();
                map["org.user_roles"] = await db.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM org.user_roles ur JOIN org.users u ON u.\"Id\" = ur.\"UserId\" WHERE u.\"TenantId\" = @p0", new Npgsql.NpgsqlParameter("p0", tenantId)).SingleAsync();
                return map;
            }
            var before = await CountsAsync();
            await using (var s2 = f.Scope(tenantId))
            await using (var fs = File.Create(zipPath))
                await s2.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.TenantExportService>().WriteAsync(tenantId, fs, includeFiles: false);
            await using (var s3 = f.Scope(Guid.Empty))
                await Lms.Infrastructure.Export.TenantPurge.PurgeAsync(s3.ServiceProvider.GetRequiredService<LmsDbContext>(), tenantId);
            Assert.All(await CountsAsync(), c => Assert.Equal(0, c.Value));

            await using (var s4 = f.Scope(Guid.Empty))
            {
                var r = await s4.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.TenantImportService>().ImportAsync(zipPath, $"admin@{code}.vn", "Mat-khau-moi-2026!");
                Assert.Equal(code, r.Code);
            }
            var after = await CountsAsync();
            foreach (var (t, n) in before) Assert.True(after[t] == n, $"{t}: trước {n}, sau {after[t]}");

            await using (var s5 = f.Scope(tenantId))
            {
                var db5 = s5.ServiceProvider.GetRequiredService<LmsDbContext>();
                Assert.Equal(" Phòng có khoảng trắng ", (await db5.Set<Department>().SingleAsync(d => d.Code == "P1")).Name);
                var n = await db5.Set<Lms.Modules.Engagement.Domain.Notification>().SingleAsync(x => x.UserId == adminId);
                Assert.Equal("=SUM(1)", n.Title);
                Assert.Equal("dòng 1\ndòng \"2\"", n.Message);
                var admin = await db5.Set<User>().SingleAsync(u => u.Id == adminId);
                Assert.True(admin.MustChangePassword);
                Assert.True(s5.ServiceProvider.GetRequiredService<IPasswordHasher>().Verify(admin.PasswordHash!, "Mat-khau-moi-2026!", out _));
            }
            // Nhập lần hai: đã có doanh nghiệp → từ chối, không đụng dữ liệu
            await using (var s6 = f.Scope(Guid.Empty))
                await Assert.ThrowsAsync<ValidationException>(() => s6.ServiceProvider.GetRequiredService<Lms.Infrastructure.Export.TenantImportService>().ImportAsync(zipPath));
        }
        finally
        {
            File.Delete(zipPath);
            await using var sc = f.Scope(Guid.Empty);
            await Lms.Infrastructure.Export.TenantPurge.PurgeAsync(sc.ServiceProvider.GetRequiredService<LmsDbContext>(), tenantId);
        }
    }
}

[Collection(DbCollection.Name)]
public class SessionTests(LmsFixture f)
{
    [Fact]
    public async Task Sessions_ListRevokeOthersAdminAndIdle()
    {
        var binh = await f.DemoUserAsync("binh@demo.vn");
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var sessions = sp.GetRequiredService<LoginSessionService>();
        var settings = sp.GetRequiredService<ITenantSettings>();
        const string chrome = "Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537.36 Chrome/131.0 Safari/537.36";
        var a = await sessions.StartAsync(f.DemoTenantId, binh.Id, "10.0.0.1", chrome);
        var b = await sessions.StartAsync(f.DemoTenantId, binh.Id, "10.0.0.2", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) Safari/604.1");
        var c = await sessions.StartAsync(f.DemoTenantId, binh.Id, "10.0.0.3", chrome);
        try
        {
            var list = await sessions.ActiveAsync(binh.Id, a);
            Assert.Equal(3, list.Count(x => new[] { a, b, c }.Contains(x.Id)));
            Assert.True(list.Single(x => x.Id == a).Current);
            Assert.Equal("Safari · iPhone", list.Single(x => x.Id == b).Device);

            await sessions.RevokeAsync(binh.Id, b);
            Assert.NotNull((await sessions.GetStateAsync(b, f.DemoTenantId))!.RevokedAt);
            await Assert.ThrowsAsync<NotFoundException>(() => sessions.RevokeAsync(Guid.NewGuid(), c));   // không đăng xuất được phiên người khác
            Assert.Equal(1, await sessions.RevokeOthersAsync(binh.Id, a));                               // chỉ còn c
            Assert.Null((await sessions.GetStateAsync(a, f.DemoTenantId))!.RevokedAt);
            Assert.Null(await sessions.GetStateAsync(a, Guid.NewGuid()));                                 // sai doanh nghiệp: không thấy

            // Thời gian không hoạt động theo cấu hình doanh nghiệp
            await settings.SetAsync(SettingKeys.IdleTimeoutMinutes, "30");
            await db.Set<UserSession>().Where(x => x.Id == a).ExecuteUpdateAsync(x => x.SetProperty(e => e.LastSeenAt, DateTime.UtcNow.AddMinutes(-31)));
            var st = await sessions.GetStateAsync(a, f.DemoTenantId);
            Assert.Equal(30, st!.IdleMinutes);
            Assert.True(LoginSessionRules.IsIdle(st.LastSeenAt, st.IdleMinutes, DateTime.UtcNow));
            Assert.DoesNotContain(await sessions.ActiveAsync(binh.Id, null), x => x.Id == a);

            // Quản trị đăng xuất mọi phiên: thu hồi phiên và đổi SecurityStamp
            var stamp = await db.Set<User>().Where(u => u.Id == binh.Id).Select(u => u.SecurityStamp).SingleAsync();
            Assert.Equal(1, await sessions.RevokeAllAsync(binh.Id));
            Assert.NotEqual(stamp, await db.Set<User>().AsNoTracking().Where(u => u.Id == binh.Id).Select(u => u.SecurityStamp).SingleAsync());
        }
        finally
        {
            await settings.SetAsync(SettingKeys.IdleTimeoutMinutes, null);
            await db.Set<UserSession>().Where(x => x.UserId == binh.Id).ExecuteDeleteAsync();
        }
    }
}

[Collection(DbCollection.Name)]
public class AuditRetentionTests(LmsFixture f)
{
    [Fact]
    public async Task OldAuditRows_AreArchivedToGzip_ThenDeleted()
    {
        await using var s = f.Scope();
        var sp = s.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        var settings = sp.GetRequiredService<ITenantSettings>();
        var marker = "e2e-retention-" + Guid.NewGuid().ToString("N")[..8];
        var old = DateTime.UtcNow.AddYears(-3);
        db.AddRange(
            new AuditLog { TenantId = f.DemoTenantId, Action = "Modified", EntityType = "Test", EntityId = marker, At = old, Changes = """{"Ghi chú":"dòng cũ, có dấu phẩy"}""" },
            new AuditLog { TenantId = f.DemoTenantId, Action = "Modified", EntityType = "Test", EntityId = marker, At = old.AddDays(1) },
            new AuditLog { TenantId = f.DemoTenantId, Action = "Modified", EntityType = "Test", EntityId = marker, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var retention = sp.GetRequiredService<AuditRetentionService>();
        string? archive = null;
        try
        {
            Assert.Equal(0, await retention.ArchiveAsync(DateTime.UtcNow));    // mặc định 5 năm: chưa đến hạn
            await settings.SetAsync(AuditRetentionRules.YearsKey, "2");
            Assert.True(await retention.ArchiveAsync(DateTime.UtcNow) >= 2);
            Assert.Equal(1, await db.Set<AuditLog>().CountAsync(a => a.EntityId == marker));   // dòng mới còn lại

            archive = retention.Files().Select(x => retention.FilePath(x.Name)).First(p => p is not null && Read(p).Contains(marker));
            var text = Read(archive!);
            Assert.StartsWith("Id,At,UserId,Action,EntityType,EntityId,Changes", text.TrimStart('\uFEFF'));
            Assert.Contains("dòng cũ, có dấu phẩy", text);
            Assert.Null(retention.FilePath("../../etc/passwd"));                // chặn đường dẫn ra ngoài
        }
        finally
        {
            await settings.SetAsync(AuditRetentionRules.YearsKey, null);
            await db.Set<AuditLog>().Where(a => a.EntityId == marker).ExecuteDeleteAsync();
            if (archive is not null) File.Delete(archive);
        }

        static string Read(string path)
        {
            using var gz = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
            using var r = new StreamReader(gz);
            return r.ReadToEnd();
        }
    }
}

[Collection(DbCollection.Name)]
public class AuditNoiseTests(LmsFixture f)
{
    [Fact]
    public async Task LastLoginOnlyChange_IsNotAudited_RealChangeIs()
    {
        var an = await f.DemoUserAsync("an@demo.vn");
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        int Count() => db.Set<AuditLog>().Count(a => a.EntityType == "User" && a.EntityId == an.Id.ToString());
        var before = Count();
        var user = await db.Set<User>().SingleAsync(u => u.Id == an.Id);
        user.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(before, Count());                       // chỉ đổi lần đăng nhập cuối: không ghi
        var phone = user.Phone;
        user.Phone = "0900000001";
        await db.SaveChangesAsync();
        Assert.Equal(before + 1, Count());                   // đổi thật: có ghi
        user.Phone = phone;
        await db.SaveChangesAsync();
    }
}
