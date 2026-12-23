using System.Diagnostics;
using Lms.Infrastructure.Context;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Dữ liệu kiểm thử tải (chỉ Development): doanh nghiệp riêng mã "loadtest" — 50 phòng ban, 10.000 người dùng (50 trưởng phòng),
/// 10 khoá học, 100.000 lượt ghi danh (~1/3 hoàn thành), 1 đợt giao bắt buộc cho tất cả, 2.000 lượt thi.
/// Nạp bằng SQL generate_series (nhanh, không ghi audit). Không đụng doanh nghiệp demo.
///   LMS_TEST_ADMIN_PASSWORD=... dotnet Lms.Web.dll load-data create   — admin@loadtest.vn và mọi người dùng dùng mật khẩu này
///   dotnet Lms.Web.dll load-data remove                                 — xoá toàn bộ doanh nghiệp loadtest
/// </summary>
public static class LoadData
{
    public const string Code = "loadtest";

    public static async Task<int> RunAsync(IServiceProvider sp, string action)
    {
        var db = sp.GetRequiredService<LmsDbContext>();
        var existing = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(t => t.Code == Code);
        if (action == "remove")
        {
            if (existing is null) { Console.WriteLine("Không có doanh nghiệp loadtest."); return 0; }
            await RemoveAsync(db, existing.Id);
            Console.WriteLine("Đã xoá doanh nghiệp loadtest.");
            return 0;
        }
        if (action != "create") { Console.Error.WriteLine("Dùng: load-data create | load-data remove"); return 1; }
        if (existing is not null) { Console.Error.WriteLine("Đã có doanh nghiệp loadtest — chạy load-data remove trước."); return 1; }
        var password = Environment.GetEnvironmentVariable("LMS_TEST_ADMIN_PASSWORD");
        if (password is not { Length: >= 12 }) { Console.Error.WriteLine("Đặt LMS_TEST_ADMIN_PASSWORD (ít nhất 12 ký tự)."); return 1; }

        var sw = Stopwatch.StartNew();
        var tenant = await sp.GetRequiredService<TenantService>().CreateAsync(Code, "Doanh nghiệp kiểm thử tải", "admin@loadtest.vn", "Quản trị kiểm thử tải", password, null);
        sp.GetRequiredService<RequestContext>().SetTenant(tenant.Id);
        var hash = await db.Set<User>().Where(u => u.TenantId == tenant.Id).Select(u => u.PasswordHash).FirstAsync();
        var learner = await db.Set<Role>().Where(r => r.Name == DefaultRoles.Learner).Select(r => r.Id).FirstAsync();
        var manager = await db.Set<Role>().Where(r => r.Name == DefaultRoles.DepartmentManager).Select(r => r.Id).FirstAsync();
        db.Database.SetCommandTimeout(600);
        var t = tenant.Id;
        string Q(string sql) => sql.Replace("@t", $"'{t}'::uuid").Replace("@hash", $"'{hash!.Replace("'", "''")}'");

        await db.Database.ExecuteSqlRawAsync(Q("""
            INSERT INTO org.departments ("Id","Code","Name","IsActive","SortOrder","CreatedAt","TenantId")
            SELECT gen_random_uuid(), 'D' || g, 'Phòng ' || g, true, g, now(), @t FROM generate_series(1, 50) g;
            INSERT INTO org.users ("Id","Email","NormalizedEmail","FullName","EmployeeCode","PasswordHash","DepartmentId","HireDate","Status","IsPlatformAdmin",
                                   "MustChangePassword","AccessFailedCount","SecurityStamp","CreatedAt","TenantId","TwoFactorEnabled")
            SELECT gen_random_uuid(), 'u' || g || '@loadtest.vn', upper('u' || g || '@loadtest.vn'), 'Nhân viên ' || g, 'LT' || g, @hash,
                   d."Id", current_date - (g % 900), 1, false, false, 0, md5(random()::text), now(), @t, false
            FROM generate_series(1, 10000) g JOIN org.departments d ON d."TenantId" = @t AND d."Code" = 'D' || (g % 50 + 1);
            -- u1..u50 là trưởng phòng của phòng tương ứng; mọi người báo cáo cho trưởng phòng của mình
            UPDATE org.departments d SET "ManagerId" = u."Id" FROM org.users u
             WHERE d."TenantId" = @t AND u."TenantId" = @t AND u."Email" = 'u' || substring(d."Code" from 2) || '@loadtest.vn';
            UPDATE org.users u SET "ManagerId" = d."ManagerId" FROM org.departments d WHERE u."TenantId" = @t AND d."Id" = u."DepartmentId" AND d."ManagerId" <> u."Id";
            """));
        await db.Database.ExecuteSqlRawAsync(Q($"""
            INSERT INTO org.user_roles ("UserId","RoleId") SELECT "Id", '{learner}'::uuid FROM org.users WHERE "TenantId" = @t AND "Email" LIKE 'u%@loadtest.vn';
            INSERT INTO org.user_roles ("UserId","RoleId") SELECT DISTINCT d."ManagerId", '{manager}'::uuid FROM org.departments d WHERE d."TenantId" = @t AND d."ManagerId" IS NOT NULL;
            INSERT INTO learning.courses ("Id","Code","Title","Slug","Level","EstimatedMinutes","Status","Visibility","SelfEnrollAllowed","SequentialLessons","CertificateEnabled",
                                          "PublishedAt","CreatedAt","TenantId","IsTemplate","IsSharedTemplate")
            SELECT gen_random_uuid(), 'LT-' || c, 'Khoá kiểm thử ' || c, 'khoa-kiem-thu-' || c, 1, 30, 1, 1, true, false, false, now(), now(), @t, false, false FROM generate_series(1, 10) c;
            INSERT INTO learning.course_sections ("Id","CourseId","Title","SortOrder","CreatedAt","TenantId")
            SELECT gen_random_uuid(), "Id", 'Chương 1', 1, now(), @t FROM learning.courses WHERE "TenantId" = @t;
            INSERT INTO learning.lessons ("Id","CourseId","SectionId","Title","Type","SortOrder","DurationMinutes","IsRequired","IsPreview","Body","MinWatchPercent","CreatedAt","TenantId","HlsStatus","PreviewStatus")
            SELECT gen_random_uuid(), s."CourseId", s."Id", 'Bài ' || l, 3, l, 10, true, false, '<p>Nội dung</p>', 0, now(), @t, 0, 0
            FROM learning.course_sections s CROSS JOIN generate_series(1, 3) l WHERE s."TenantId" = @t;
            """));
        // 100.000 ghi danh: mọi người × 10 khoá; trạng thái trải đều (0 chưa học, 1 đang học, 2 hoàn thành)
        await db.Database.ExecuteSqlRawAsync(Q("""
            INSERT INTO learning.enrollments ("Id","UserId","CourseId","Source","Status","ProgressPercent","EnrolledAt","StartedAt","CompletedAt","DueAt","Cycle","CreatedAt","TenantId","ViaPathOnly")
            SELECT gen_random_uuid(), u."Id", c."Id", 2, x.s, CASE x.s WHEN 2 THEN 100 WHEN 1 THEN 33 ELSE 0 END,
                   now() - interval '60 days', CASE WHEN x.s > 0 THEN now() - interval '50 days' END, CASE WHEN x.s = 2 THEN now() - ((random() * 40) || ' days')::interval END,
                   now() + ((x.h % 60 - 20) || ' days')::interval, 1, now(), @t, false
            FROM org.users u CROSS JOIN learning.courses c
            CROSS JOIN LATERAL (SELECT abs(hashtext(u."Id"::text || c."Id"::text)) AS h) hh
            CROSS JOIN LATERAL (SELECT hh.h % 3 AS s, hh.h AS h) x
            WHERE u."TenantId" = @t AND c."TenantId" = @t AND u."Email" LIKE 'u%@loadtest.vn';
            INSERT INTO learning.course_completions ("Id","UserId","CourseId","EnrollmentId","Cycle","CompletedAt","CreatedAt","TenantId")
            SELECT gen_random_uuid(), e."UserId", e."CourseId", e."Id", 1, e."CompletedAt", now(), @t FROM learning.enrollments e WHERE e."TenantId" = @t AND e."Status" = 2;
            """));
        await db.Database.ExecuteSqlRawAsync(Q("""
            WITH a AS (
              INSERT INTO training.assignments ("Id","Title","TargetType","CourseId","IsMandatory","DueMode","DueDays","Status","AutoAssignNewUsers","ReminderDaysBefore",
                                                "OverdueReminderEveryDays","EscalateToManager","NotifyOnAssign","CreatedAt","TenantId")
              SELECT gen_random_uuid(), 'Đào tạo bắt buộc kiểm thử', 1, c."Id", true, 2, 30, 1, true, 3, 7, false, false, now(), @t
              FROM learning.courses c WHERE c."TenantId" = @t AND c."Code" = 'LT-1' RETURNING "Id", "CourseId")
            , aud AS (INSERT INTO training.assignment_audiences ("Id","AssignmentId","Kind","IncludeSubDepartments","CreatedAt","TenantId")
                      SELECT gen_random_uuid(), a."Id", 1, true, now(), @t FROM a)
            INSERT INTO training.assignment_targets ("Id","AssignmentId","UserId","Cycle","AssignedAt","DueAt","Status","CompletedAt","EnrollmentId","CreatedAt","TenantId")
            SELECT gen_random_uuid(), a."Id", e."UserId", 1, e."EnrolledAt", e."DueAt", CASE WHEN e."Status" = 2 THEN 2 ELSE 0 END, e."CompletedAt", e."Id", now(), @t
            FROM a JOIN learning.enrollments e ON e."CourseId" = a."CourseId" AND e."TenantId" = @t;
            WITH x AS (INSERT INTO assessment.exams ("Id","Title","PassScorePercent","MaxAttempts","ShuffleQuestions","ShuffleOptions","PartialCredit","ResultVisibility","ShowCorrectAnswers",
                                                     "Status","CreatedAt","TenantId","CameraSnapshots","MaxViolations","ProctorEnabled","RequireFullscreen")
                       VALUES (gen_random_uuid(), 'Đề kiểm thử tải', 70, 3, true, true, false, 1, true, 1, now(), @t, false, 0, false, false) RETURNING "Id")
            INSERT INTO assessment.exam_attempts ("Id","ExamId","UserId","AttemptNo","StartedAt","SubmittedAt","Status","Score","MaxScore","ScorePercent","Passed","CreatedAt","TenantId","ViolationCount")
            SELECT gen_random_uuid(), x."Id", u."Id", 1, now() - interval '10 days', now() - interval '10 days' + interval '20 minutes', 3, s.p / 10.0, 10, s.p, s.p >= 70, now(), @t, 0
            FROM x CROSS JOIN (SELECT "Id", row_number() OVER (ORDER BY "Email") rn FROM org.users WHERE "TenantId" = @t AND "Email" LIKE 'u%@loadtest.vn') u
            CROSS JOIN LATERAL (SELECT (abs(hashtext(u."Id"::text)) % 101)::numeric AS p) s
            WHERE u.rn <= 2000;
            """));
        // Kiểm thử tải đồng thời (tests/load): khoá LT-EXAM có bài thi 10 câu là bài đầu tiên (không cần học trước), mọi người đã ghi danh, thi không giới hạn lượt
        await db.Database.ExecuteSqlRawAsync(Q("""
            WITH bank AS (INSERT INTO assessment.question_banks ("Id","Name","CreatedAt","TenantId") VALUES (gen_random_uuid(), 'Ngân hàng thi đồng thời', now(), @t) RETURNING "Id")
            , q AS (INSERT INTO assessment.questions ("Id","BankId","Type","Text","Difficulty","Points","IsActive","CreatedAt","TenantId")
                    SELECT gen_random_uuid(), bank."Id", 1, 'Câu hỏi kiểm thử ' || g, 1, 1, true, now(), @t FROM bank, generate_series(1, 10) g RETURNING "Id")
            , o AS (INSERT INTO assessment.question_options ("Id","QuestionId","Text","IsCorrect","SortOrder","CreatedAt","TenantId")
                    SELECT gen_random_uuid(), q."Id", 'Đáp án ' || k, k = 1, k, now(), @t FROM q, generate_series(1, 4) k)
            , e AS (INSERT INTO assessment.exams ("Id","Title","TimeLimitMinutes","PassScorePercent","MaxAttempts","ShuffleQuestions","ShuffleOptions","PartialCredit","ResultVisibility",
                                                  "ShowCorrectAnswers","Status","CreatedAt","TenantId","CameraSnapshots","MaxViolations","ProctorEnabled","RequireFullscreen")
                    VALUES (gen_random_uuid(), 'Thi đồng thời', 30, 70, 1000, true, true, false, 1, true, 1, now(), @t, false, 0, false, false) RETURNING "Id")
            , eq AS (INSERT INTO assessment.exam_questions ("Id","ExamId","QuestionId","SortOrder","CreatedAt","TenantId")
                     SELECT gen_random_uuid(), e."Id", q."Id", row_number() OVER (), now(), @t FROM e, q)
            , c AS (INSERT INTO learning.courses ("Id","Code","Title","Slug","Level","EstimatedMinutes","Status","Visibility","SelfEnrollAllowed","SequentialLessons","CertificateEnabled",
                                                  "PublishedAt","CreatedAt","TenantId","IsTemplate","IsSharedTemplate")
                    VALUES (gen_random_uuid(), 'LT-EXAM', 'Khoá thi đồng thời', 'khoa-thi-dong-thoi', 1, 30, 1, 1, true, false, false, now(), now(), @t, false, false) RETURNING "Id")
            , s AS (INSERT INTO learning.course_sections ("Id","CourseId","Title","SortOrder","CreatedAt","TenantId") SELECT gen_random_uuid(), c."Id", 'Bài thi', 1, now(), @t FROM c RETURNING "Id","CourseId")
            , l AS (INSERT INTO learning.lessons ("Id","CourseId","SectionId","Title","Type","SortOrder","DurationMinutes","IsRequired","IsPreview","MinWatchPercent","CreatedAt","TenantId","HlsStatus","PreviewStatus","ExamId")
                    SELECT gen_random_uuid(), s."CourseId", s."Id", 'Bài thi đồng thời', 5, 1, 30, true, false, 0, now(), @t, 0, 0, e."Id" FROM s, e)
            INSERT INTO learning.enrollments ("Id","UserId","CourseId","Source","Status","ProgressPercent","EnrolledAt","StartedAt","Cycle","CreatedAt","TenantId","ViaPathOnly")
            SELECT gen_random_uuid(), u."Id", c."Id", 2, 1, 0, now(), now(), 1, now(), @t, false
            FROM org.users u, c WHERE u."TenantId" = @t AND u."Email" LIKE 'u%@loadtest.vn';
            """));
        await db.Database.ExecuteSqlRawAsync("ANALYZE;");
        Console.WriteLine($"Đã tạo doanh nghiệp loadtest trong {sw.Elapsed.TotalSeconds:0} giây (đăng nhập: mã loadtest, admin@loadtest.vn hoặc u1@loadtest.vn — trưởng phòng).");
        return 0;
    }

    /// <summary>Xoá mọi dữ liệu của doanh nghiệp loadtest (bảng có TenantId, theo thứ tự phụ thuộc bằng cách tạm tắt kiểm tra khoá ngoại trong giao dịch).</summary>
    private static Task RemoveAsync(LmsDbContext db, Guid tenantId) => Lms.Infrastructure.Export.TenantPurge.PurgeAsync(db, tenantId);
}
