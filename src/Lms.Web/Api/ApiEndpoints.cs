using System.Text.Json;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Engagement.Application;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Packages;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Lms.Web.Api;

/// <summary>Code: mã 6 số (hoặc mã dự phòng) khi tài khoản bật xác thực 2 lớp; không bật thì bỏ trống.</summary>
public sealed record ProctorEventRequest(int Type);
public sealed record DeviceRequest(string Token, string Platform, string? Name);
public sealed record UploadStartRequest(string FileName, long Size, string? Purpose = null);
public sealed record UploadPackageRequest(string? Title);
public sealed record LanguageRequest(string? Language);
public sealed record UploadCompleteRequest(Guid CourseId, Guid LessonId);
public sealed record TokenRequest(string Tenant, string Email, string Password, string? Code = null);
public sealed record RefreshRequest(string RefreshToken);
public sealed record VideoProgressRequest(int Position, int Duration, int Watched);
public sealed record TimeRequest(int Seconds);
public sealed record AnswerRequest(List<Guid>? Selected, string? Text);
public sealed record ReadRequest(Guid? Id);
public sealed record PushPrefRequest(List<string>? EnabledKinds);
public sealed record SessionCheckInRequest(string? Code);
public sealed record SessionRatingRequest(int Rating, int? InstructorRating, string? Feedback);
public sealed record TrainingDecisionRequest(bool Approve, string? Note, Guid? PlanId, decimal? ApprovedCost);

/// <summary>
/// REST API v1 cho app mobile và tích hợp (HRM, BI). Xác thực: Bearer token (POST /api/v1/auth/token) hoặc cookie của web.
/// Tài liệu OpenAPI: /openapi/v1.json
/// </summary>
public static class ApiEndpoints
{
    public static WebApplication MapLmsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").AddEndpointFilter<CookieCsrfFilter>().WithTags("LMS API v1");
        MapAuth(api);
        var me = api.MapGroup("").RequireAuthorization();
        MapLearner(me);
        MapExams(me);
        MapAdmin(me);
        MapScormXapi(app, me);
        FileEndpoints.Map(app);
        return app;
    }

    private static void MapAuth(RouteGroupBuilder api)
    {
        api.MapPost("/auth/token", async (TokenRequest req, AuthService auth, TwoFactorService twoFactor, CancellationToken ct) =>
        {
            var tenant = await auth.FindTenantByCodeAsync(req.Tenant, ct);
            if (tenant is null) return Results.Problem("Mã doanh nghiệp không đúng.", statusCode: 400);
            var result = await auth.PasswordSignInAsync(tenant, req.Email, req.Password, ct);
            if (result.RequiresTwoFactor)
            {
                // Mật khẩu đúng, cần thêm mã 2FA: thiếu mã → 401 kèm twoFactorRequired=true để app hiện ô nhập mã rồi gửi lại cùng mật khẩu
                if (string.IsNullOrWhiteSpace(req.Code))
                    return Results.Problem("Tài khoản bật xác thực 2 lớp: gửi kèm mã 6 số trong trường code.", statusCode: 401,
                        extensions: new Dictionary<string, object?> { ["twoFactorRequired"] = true });
                result = await twoFactor.VerifyLoginAsync(result.User!.Id, req.Code, ct);
            }
            if (!result.Success) return Results.Problem(result.Error, statusCode: 400);
            return Results.SignIn(LmsClaims.Build(result.User!, AuthSchemes.Bearer), authenticationScheme: AuthSchemes.Bearer);
        }).AllowAnonymous().RequireRateLimiting("login");

        api.MapPost("/auth/refresh", async (RefreshRequest req, IOptionsMonitor<BearerTokenOptions> options, UserContextCache cache, AuthService auth,
            IClock clock, CancellationToken ct) =>
        {
            var ticket = options.Get(AuthSchemes.Bearer).RefreshTokenProtector.Unprotect(req.RefreshToken);
            if (ticket?.Properties.ExpiresUtc is not { } exp || exp < DateTimeOffset.UtcNow || ticket.Principal.GetUserId() is not { } uid) return Results.Unauthorized();
            cache.Invalidate(uid);
            var sec = await cache.GetAsync(uid, ct);
            if (sec is null || !sec.IsActive || !sec.TenantActive || sec.SecurityStamp != ticket.Principal.FindFirst(LmsClaims.Stamp)?.Value) return Results.Unauthorized();
            return Results.SignIn(ticket.Principal, authenticationScheme: AuthSchemes.Bearer);
        }).AllowAnonymous();
    }

    private static void MapLearner(RouteGroupBuilder me)
    {
        me.MapGet("/me", async (ICurrentUser user, GamificationService game, NotificationService notes, CancellationToken ct) =>
        {
            var uid = user.RequireUserId();
            var g = await game.MineAsync(uid, ct);
            return Results.Ok(new
            {
                user.UserId, user.TenantId, user.FullName, user.Email, user.IsPlatformAdmin, Permissions = user.Permissions.OrderBy(p => p),
                Points = g.Points, g.Rank, Badges = g.Badges.Select(b => new { b.Badge.Name, b.Badge.Icon, b.AwardedAt }),
                UnreadNotifications = await notes.UnreadCountAsync(uid, ct),
                Language = Loc.IsEnglish ? "en" : "vi",   // ngôn ngữ của phản hồi này (Accept-Language của thiết bị)
            });
        });
        // Lưu ngôn ngữ ưa thích (email, thông báo đẩy, chứng chỉ PDF gửi cho người này): {"language":"en"|"vi"}
        me.MapPut("/me/language", async (LanguageRequest r, ICurrentUser u, UserService users, CancellationToken ct) =>
        {
            if (UiLanguages.Normalize(r.Language) is null) throw new Lms.SharedKernel.Errors.ValidationException("Ngôn ngữ không hợp lệ (vi hoặc en).");
            await users.SetLanguageAsync(u.RequireUserId(), r.Language, ct);
            return Results.NoContent();
        });
        me.MapGet("/me/courses", (ICurrentUser u, LearnerService s, CancellationToken ct) => s.MyCoursesAsync(u.RequireUserId(), ct));
        me.MapGet("/me/paths", (ICurrentUser u, LearnerService s, CancellationToken ct) => s.MyPathsAsync(u.RequireUserId(), ct));
        me.MapGet("/me/transcript", (ICurrentUser u, LearnerService s, CancellationToken ct) => s.TranscriptAsync(u.RequireUserId(), ct));
        me.MapGet("/me/certificates", async (ICurrentUser u, CertificateService s, CancellationToken ct) =>
            (await s.MyCertificatesAsync(u.RequireUserId(), ct)).Select(c => new { c.Id, c.Code, c.Title, c.IssuedAt, c.ExpiresAt, c.Score, c.Revoked, Pdf = $"/certificates/{c.Id}/pdf" }));
        me.MapGet("/me/sessions", async (ICurrentUser u, SessionService s, CancellationToken ct) =>
            (await s.MySessionsAsync(u.RequireUserId(), ct)).Select(x => new { x.Session.Id, x.Session.Title, x.Session.StartAt, x.Session.DurationMinutes, x.Session.JoinUrl, x.Session.Status, x.Attended, x.CourseTitle }));

        me.MapGet("/catalog", (ICurrentUser u, LearnerService s, string? q, Guid? categoryId, int? page, CancellationToken ct) =>
            s.BrowseAsync(u.RequireUserId(), q, categoryId, page ?? 1, ct));
        me.MapGet("/courses/{id:guid}", async (Guid id, ICurrentUser u, LearnerService s, CancellationToken ct) =>
        {
            var d = await s.GetCourseDetailAsync(u.RequireUserId(), id, u.HasPermission(Permissions.CoursesManage), ct);
            if (d is null || !d.CanView) return Results.NotFound();
            return Results.Ok(new
            {
                d.Course.Id, d.Course.Code, d.Course.Title, d.Course.Summary, d.Course.Description, Category = d.CategoryName, d.Course.Level, d.LessonCount, d.TotalMinutes,
                d.CanEnroll, d.PathLock, Enrollment = d.Enrollment is { } e ? new { e.Id, e.Status, e.ProgressPercent, e.DueAt, e.CompletedAt } : null,
                Sections = d.Sections,
            });
        });
        me.MapPost("/courses/{id:guid}/enroll", async (Guid id, Guid? intakeId, ICurrentUser u, EnrollmentService s, CancellationToken ct) =>
        {
            var e = await s.EnrollSelfAsync(u.RequireUserId(), id, intakeId, ct);
            return Results.Ok(new { e.Id, e.Status });
        });
        me.MapGet("/courses/{courseId:guid}/lessons/{lessonId:guid}", async (Guid courseId, Guid lessonId, ICurrentUser u, ProgressService s, CancellationToken ct) =>
        {
            var m = await s.OpenLessonAsync(u.RequireUserId(), courseId, lessonId, u.HasPermission(Permissions.CoursesManage), ct);
            var l = m.Lesson;
            return Results.Ok(new
            {
                l.Id, l.Title, l.Type, l.DurationMinutes, l.Body, l.MediaUrl, l.ExternalUrl, l.ExamId, l.SessionId, l.MinWatchPercent,
                FileUrl = l.FileKey is null ? null : $"/files/lesson/{l.Id}",
                PackageLaunchUrl = m.Package is { } p ? $"/content/{p.Id}/{p.LaunchPath}" : null,
                Progress = m.Progress is { } pr ? new { pr.Status, pr.ProgressPercent, pr.PositionSeconds } : null,
                m.PreviousLessonId, m.NextLessonId,
            });
        });
        me.MapPost("/lessons/{id:guid}/video-progress", async (Guid id, VideoProgressRequest r, ICurrentUser u, ProgressService s, CancellationToken ct) =>
            Results.Ok(new { percent = await s.RecordVideoAsync(u.RequireUserId(), id, r.Position, r.Duration, r.Watched, ct) }));
        me.MapPost("/lessons/{id:guid}/complete", async (Guid id, ICurrentUser u, ProgressService s, CancellationToken ct) =>
        {
            await s.MarkCompleteAsync(u.RequireUserId(), id, ct);
            return Results.NoContent();
        });
        me.MapPost("/lessons/{id:guid}/time", async (Guid id, TimeRequest r, ICurrentUser u, ProgressService s, CancellationToken ct) =>
        {
            await s.AddTimeAsync(u.RequireUserId(), id, r.Seconds, ct);
            return Results.NoContent();
        });

        // Thiết bị nhận push (FCM): app gọi khi đăng nhập/làm mới token, và gỡ khi đăng xuất
        me.MapPost("/me/devices", async (DeviceRequest r, ICurrentUser u, DeviceService s, CancellationToken ct) =>
        {
            if (!Enum.TryParse<Lms.Modules.Engagement.Domain.DevicePlatform>(r.Platform, true, out var platform)) return Results.Problem("Nền tảng phải là Android, Ios hoặc Web.", statusCode: 400);
            await s.RegisterAsync(u.RequireUserId(), r.Token, platform, r.Name, ct);
            return Results.NoContent();
        });
        me.MapDelete("/me/devices", async (string token, ICurrentUser u, DeviceService s, CancellationToken ct) =>
            await s.UnregisterAsync(u.RequireUserId(), token, ct) ? Results.NoContent() : Results.NotFound());
        // Gửi thử một thông báo tới các thiết bị của chính mình (kiểm tra cấu hình FCM)
        me.MapPost("/me/devices/test", async (ICurrentUser u, NotificationService n, Lms.SharedKernel.Abstractions.IPushQueue push, CancellationToken ct) =>
        {
            if (!push.Enabled) return Results.Problem("Máy chủ chưa cấu hình push (FCM).", statusCode: 400);
            await n.NotifyAsync(u.RequireUserId(), "Thông báo thử", "Nếu bạn thấy thông báo này trên điện thoại, push đã hoạt động.", "/Notifications", false, ct);
            return Results.Accepted();
        });
        // Tuỳ chọn nhận push theo loại thông báo (mặc định nhận tất cả)
        me.MapGet("/me/push-preferences", async (ICurrentUser u, Lms.Modules.Engagement.Application.PushPreferenceService s, CancellationToken ct) =>
        {
            var off = await s.OptedOutAsync(u.RequireUserId(), ct);
            return Lms.Modules.Engagement.Application.PushPreferenceService.Kinds.Select(k => new { kind = k.Code, group = k.Group, name = k.Name, enabled = !off.Contains(k.Code) });
        });
        me.MapPut("/me/push-preferences", async (PushPrefRequest r, ICurrentUser u, Lms.Modules.Engagement.Application.PushPreferenceService s, CancellationToken ct) =>
        {
            await s.SetEnabledAsync(u.RequireUserId(), r.EnabledKinds ?? [], ct);
            return Results.NoContent();
        });
        // Đề xuất đào tạo (mobile): xem/gửi/rút đề xuất của mình, xem và xử lý đề xuất chờ duyệt của cấp dưới
        me.MapGet("/me/training-requests", async (ICurrentUser u, TrainingRequestService s, CancellationToken ct) =>
            (await s.MineAsync(u.RequireUserId(), ct)).Select(x => new { x.Request.Id, x.Request.Title, x.CourseTitle, x.Request.Provider, x.Request.EstimatedCost, status = x.Request.Status.ToString(), x.Request.DecisionNote, x.Request.CreatedAt }));
        me.MapPost("/me/training-requests", async (TrainingRequestInput r, ICurrentUser u, TrainingRequestService s, CancellationToken ct) =>
            Results.Created("/api/v1/me/training-requests", new { (await s.SubmitAsync(u.RequireUserId(), r, ct)).Id }));
        me.MapDelete("/me/training-requests/{id:guid}", async (Guid id, ICurrentUser u, TrainingRequestService s, CancellationToken ct) =>
        { await s.CancelAsync(u.RequireUserId(), id, ct); return Results.NoContent(); });
        me.MapGet("/me/training-requests/pending", async (ICurrentUser u, TrainingRequestService s, CancellationToken ct) =>
            (await s.PendingForAsync(u.RequireUserId(), u.HasPermission(Permissions.TrainingManage), ct)).Select(x => new { x.Request.Id, x.Request.Title, employee = x.UserName, x.CourseTitle, x.Request.EstimatedCost, x.Request.Reason, x.Request.CreatedAt }));
        me.MapPost("/me/training-requests/{id:guid}/decision", async (Guid id, TrainingDecisionRequest r, ICurrentUser u, TrainingRequestService s, CancellationToken ct) =>
        { await s.DecideAsync(u.RequireUserId(), u.HasPermission(Permissions.TrainingManage), id, r.Approve, r.Note, r.PlanId, r.ApprovedCost, ct); return Results.NoContent(); });
        // Lớp học tập trung: đăng ký, danh sách chờ, điểm danh QR, đánh giá
        me.MapGet("/me/sessions/open", async (ICurrentUser u, SessionService s, CancellationToken ct) =>
            (await s.OpenSessionsAsync(u.RequireUserId(), ct)).Select(o => new { o.Session.Id, o.Session.Title, o.Session.StartAt, o.Session.DurationMinutes, o.Session.Location, o.Session.Capacity, freeSeats = o.Free, requireApproval = o.Session.RequireApproval, myStatus = o.MyStatus?.ToString(), waitlistPosition = o.WaitlistPosition }));
        me.MapPost("/me/sessions/{id:guid}/register", async (Guid id, ICurrentUser u, SessionService s, CancellationToken ct) =>
            Results.Ok(new { status = (await s.RegisterAsync(u.RequireUserId(), id, ct)).ToString() }));
        me.MapDelete("/me/sessions/{id:guid}/register", async (Guid id, ICurrentUser u, SessionService s, CancellationToken ct) =>
        { await s.UnregisterAsync(u.RequireUserId(), id, ct); return Results.NoContent(); });
        me.MapPost("/me/sessions/{id:guid}/checkin", async (Guid id, SessionCheckInRequest r, ICurrentUser u, SessionService s, CancellationToken ct) =>
        { await s.CheckInAsync(u.RequireUserId(), id, r.Code, ct); return Results.NoContent(); });
        me.MapPost("/me/sessions/{id:guid}/rating", async (Guid id, SessionRatingRequest r, ICurrentUser u, SessionService s, CancellationToken ct) =>
        { await s.RateAsync(u.RequireUserId(), id, r.Rating, r.InstructorRating, r.Feedback, ct); return Results.NoContent(); });
        me.MapGet("/me/recommendations", async (ICurrentUser u, RecommendationService s, CancellationToken ct) =>
            (await s.ForUserAsync(u.RequireUserId(), 12, ct)).Select(r => new { r.CourseId, r.Title, r.Summary, r.Score, Reasons = r.Reasons.Select(Loc.Text).ToList() }));
        me.MapGet("/notifications", async (ICurrentUser u, NotificationService s, CancellationToken ct) =>
            (await s.RecentAsync(u.RequireUserId(), 50, ct)).Select(n => new { n.Id, Title = Loc.Text(n.Title), Message = Loc.Text(n.Message), n.Link, n.IsRead, n.CreatedAt }));
        me.MapPost("/notifications/read", async (ReadRequest r, ICurrentUser u, NotificationService s, CancellationToken ct) =>
        {
            await s.MarkReadAsync(u.RequireUserId(), r.Id, ct);
            return Results.NoContent();
        });
        me.MapGet("/leaderboard", (GamificationService s, bool? month, Guid? departmentId, CancellationToken ct) => s.LeaderboardAsync(month ?? false, departmentId, 50, ct));
    }

    private static void MapExams(RouteGroupBuilder me)
    {
        me.MapGet("/exams/{id:guid}", async (Guid id, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            var i = await s.GetInfoAsync(u.RequireUserId(), id, ct);
            return Results.Ok(new
            {
                i.Exam.Id, i.Exam.Title, i.Exam.Description, i.Exam.TimeLimitMinutes, i.Exam.PassScorePercent, i.Exam.MaxAttempts, i.QuestionCount,
                i.AttemptsUsed, i.BestPercent, i.Passed, i.CanStart, i.Reason, i.InProgressAttemptId,
            });
        });
        me.MapPost("/exams/{id:guid}/attempts", async (Guid id, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            // Đề có giám sát chỉ làm được trên web (cần theo dõi tab/camera): API không truyền proctorConsent
            var a = await s.StartAsync(u.RequireUserId(), id, proctorConsent: false, ct: ct);
            return Results.Ok(new { a.Id, a.DeadlineAt });
        });
        me.MapGet("/attempts/{id:guid}", async (Guid id, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            var v = await s.GetTakeViewAsync(u.RequireUserId(), id, ct);
            return Results.Ok(new { v.Attempt.Id, v.ExamTitle, v.RemainingSeconds, v.Attempt.DeadlineAt, v.Questions });
        });
        me.MapPut("/attempts/{id:guid}/answers/{questionId:guid}", async (Guid id, Guid questionId, AnswerRequest r, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            await s.SaveAnswerAsync(u.RequireUserId(), id, questionId, r.Selected ?? [], r.Text, ct);
            return Results.NoContent();
        });
        // Giám sát khi thi: ghi nhận sự kiện (máy chủ đếm vi phạm, tự nộp khi vượt giới hạn) và nhận ảnh camera JPEG
        me.MapPost("/attempts/{id:guid}/events", async (Guid id, ProctorEventRequest r, ICurrentUser u, ProctoringService s, CancellationToken ct) =>
        {
            if (!Enum.IsDefined(typeof(Lms.Modules.Assessment.Domain.ProctorEventType), r.Type)) return Results.BadRequest();
            var st = await s.RecordEventAsync(u.RequireUserId(), id, (Lms.Modules.Assessment.Domain.ProctorEventType)r.Type, ct);
            return Results.Ok(new { violations = st.Violations, max = st.MaxViolations, autoSubmitted = st.AutoSubmitted });
        });
        me.MapPost("/attempts/{id:guid}/snapshot", async (Guid id, HttpRequest req, ICurrentUser u, ProctoringService s, CancellationToken ct) =>
            Results.Ok(new { saved = await s.AddSnapshotAsync(u.RequireUserId(), id, req.Body, req.ContentLength ?? 0, ct) }));
        me.MapPost("/attempts/{id:guid}/submit", async (Guid id, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            var a = await s.SubmitAsync(u.RequireUserId(), id, ct);
            return Results.Ok(new { a.Id, a.Status, Result = $"/Learn/ExamResult?id={a.Id}" });
        });
        me.MapGet("/attempts/{id:guid}/result", async (Guid id, ICurrentUser u, AttemptService s, CancellationToken ct) =>
        {
            var r = await s.GetResultAsync(u.RequireUserId(), id, u.HasPermission(Permissions.AssessmentsGrade), ct);
            return Results.Ok(new
            {
                r.Attempt.Id, r.Attempt.Status, Score = r.ShowScore ? r.Attempt.ScorePercent : (decimal?)null, Passed = r.ShowScore ? r.Attempt.Passed : (bool?)null,
                Questions = r.ShowDetails ? r.Questions : null,
            });
        });
    }

    private static void MapAdmin(RouteGroupBuilder me)
    {
        var admin = me.MapGroup("/admin");
        // Ảnh chèn trong trình soạn thảo: gửi thẳng nội dung file (octet-stream), trả URL để chèn vào HTML
        admin.MapPost("/editor-images", async (HttpRequest req, ICurrentUser user, IFileStorage storage, CancellationToken ct) =>
        {
            var url = await Lms.Modules.Learning.Application.EditorImageService.SaveAsync(req.Body, req.ContentLength ?? 0, user.TenantId!.Value, storage, ct);
            return Results.Ok(new { url });
        }).RequirePermission(Permissions.CoursesManage);
        // Tải file lớn theo từng phần (có thể nối tiếp khi mạng đứt): start → PUT từng phần đúng offset → complete gắn vào bài giảng
        var uploads = admin.MapGroup("/uploads").RequirePermission(Permissions.CoursesManage);
        uploads.MapPost("", async (UploadStartRequest r, ChunkedUploadService s, CancellationToken ct) =>
        {
            var u = await s.StartAsync(r.FileName, r.Size, ct, r.Purpose);
            return Results.Ok(new { uploadId = u.UploadId, chunkSize = u.ChunkSize });
        });
        uploads.MapGet("/{id:guid}", async (Guid id, ChunkedUploadService s, CancellationToken ct) =>
        {
            var p = await s.StatusAsync(id, ct);
            return Results.Ok(new { received = p.Received, size = p.Size });
        });
        uploads.MapPut("/{id:guid}", async (Guid id, long offset, HttpRequest req, ChunkedUploadService s, CancellationToken ct) =>
        {
            var p = await s.AppendAsync(id, offset, req.Body, req.ContentLength ?? 0, ct);
            return Results.Ok(new { received = p.Received, size = p.Size });
        });
        uploads.MapPost("/{id:guid}/complete", async (Guid id, UploadCompleteRequest r, ChunkedUploadService s, CancellationToken ct) =>
        {
            await s.CompleteAsync(id, r.CourseId, r.LessonId, ct);
            return Results.Ok(new { done = true });
        });
        // Gói SCORM/xAPI lớn: tải từng phần (purpose = "package") rồi nhập gói
        uploads.MapPost("/{id:guid}/package", async (Guid id, UploadPackageRequest r, ChunkedUploadService s, CancellationToken ct) =>
        {
            var packageId = await s.CompletePackageAsync(id, r.Title, ct);
            return Results.Ok(new { packageId });
        });
        uploads.MapDelete("/{id:guid}", async (Guid id, ChunkedUploadService s, CancellationToken ct) =>
        {
            await s.AbortAsync(id, ct);
            return Results.NoContent();
        });
        // Đồng bộ nhân sự từ HRM: body là CSV (cột như mẫu ở màn hình Nhập người dùng)
        admin.MapPost("/users/import", async (HttpRequest req, UserService users, Guid? defaultRoleId, CancellationToken ct) =>
        {
            using var reader = new StreamReader(req.Body);
            var csv = await reader.ReadToEndAsync(ct);
            return Results.Ok(await users.ImportAsync(csv, defaultRoleId, ct));
        }).RequirePermission(Permissions.UsersManage).Accepts<string>("text/csv");
        // Chứng chỉ cho hệ thống HRM: lọc theo mã nhân viên hoặc email, hoặc chỉ lấy chứng chỉ sắp/đã hết hạn trong N ngày tới
        admin.MapGet("/certificates", async (string? employeeCode, string? email, int? expiringInDays, bool? includeRevoked, Lms.Modules.Organization.Application.UserDirectory dir,
            DbContext db, IClock clock, CancellationToken ct) =>
        {
            var q = db.Set<Lms.Modules.Assessment.Domain.Certificate>().AsNoTracking().AsQueryable();
            if (includeRevoked != true) q = q.Where(c => !c.Revoked);
            if (expiringInDays is { } d) { var lim = clock.UtcNow.AddDays(Math.Clamp(d, 0, 3650)); q = q.Where(c => c.ExpiresAt != null && c.ExpiresAt <= lim); }
            if (!string.IsNullOrWhiteSpace(employeeCode) || !string.IsNullOrWhiteSpace(email))
            {
                var ids = await db.Set<Lms.Modules.Organization.Domain.User>().Where(u => (employeeCode != null && u.EmployeeCode == employeeCode) || (email != null && u.Email == email.ToLower())).Select(u => u.Id).ToListAsync(ct);
                q = q.Where(c => ids.Contains(c.UserId));
            }
            var rows = await q.OrderBy(c => c.ExpiresAt).ThenBy(c => c.IssuedAt).Take(1000).ToListAsync(ct);
            var users = await db.Set<Lms.Modules.Organization.Domain.User>().Where(u => rows.Select(r => r.UserId).Contains(u.Id)).Select(u => new { u.Id, u.EmployeeCode, u.Email }).ToListAsync(ct);
            return rows.Select(c => new { c.Code, c.Title, c.RecipientName, EmployeeCode = users.FirstOrDefault(u => u.Id == c.UserId)?.EmployeeCode, Email = users.FirstOrDefault(u => u.Id == c.UserId)?.Email, c.IssuedAt, c.ExpiresAt, c.Revoked });
        }).RequirePermission(Permissions.ReportsView);
        admin.MapGet("/reports/compliance", async (ComplianceReportService reports, ReportExports exports, Guid? assignmentId, Guid? departmentId, Guid? groupId, string? format, bool? refresh) =>
        {
            // Lưu tạm 2 phút, gộp yêu cầu trùng (nhiều người cùng mở chỉ tính một lần); refresh=true để tính lại ngay
            var r = (await reports.BuildCachedAsync(new ComplianceFilter(assignmentId, departmentId, GroupId: groupId), refresh == true)).Value;
            if (format == "csv") return Results.File(ComplianceReportService.ToCsv(r, exports.Zone), "text/csv", exports.FileName("tuan-thu-dao-tao", "csv"));
            if (format == "xlsx") return Results.File(exports.ComplianceXlsx(r), ReportExports.XlsxMime, exports.FileName("tuan-thu-dao-tao", "xlsx"));
            return Results.Ok(new { r.Totals, r.ByDepartment, r.ByAssignment, Rows = r.Rows.Select(x => new { x.AssignmentTitle, x.Target }) });
        }).RequirePermission(Permissions.ReportsView);
    }

    private static void MapScormXapi(WebApplication app, RouteGroupBuilder me)
    {
        me.MapGet("/scorm/{lessonId:guid}/runtime", (Guid lessonId, ICurrentUser u, ScormRuntimeService s, CancellationToken ct) =>
            s.GetDataAsync(u.RequireUserId(), lessonId, ct));
        me.MapPost("/scorm/{lessonId:guid}/runtime", async (Guid lessonId, Dictionary<string, string> data, ICurrentUser u, ScormRuntimeService s, CancellationToken ct) =>
        {
            var o = await s.SaveAsync(u.RequireUserId(), lessonId, data, ct);
            return Results.Ok(new { o.Completed, o.Passed, o.Score });
        });

        // xAPI LRS tối giản (gói xAPI chạy trong iframe cùng origin, xác thực bằng cookie phiên học)
        var x = app.MapGroup("/xapi").RequireAuthorization().WithTags("xAPI");
        x.MapGet("/about", () => Results.Ok(new { version = new[] { "1.0.3" } })).AllowAnonymous();
        x.MapDocuments(); // State, Activity Profile, Agent Profile
        // cmi5: AU gọi fetch (POST) một lần để lấy token xác thực LRS. LRS vẫn xác thực bằng cookie phiên học (AU chạy cùng origin); token chỉ dùng một lần
        x.MapPost("/cmi5/fetch", async (string? token, ICurrentUser u, Cmi5TokenService tokens, CancellationToken ct) =>
            await tokens.RedeemAsync(token, u.RequireUserId(), ct) is { } auth
                ? Results.Json(new Dictionary<string, string> { ["auth-token"] = auth })
                : Results.Json(new Dictionary<string, string> { ["error-code"] = "1", ["error-text"] = "fetch URL đã được dùng hoặc hết hạn." }));
        x.MapPost("/statements", async (HttpContext http, ICurrentUser u, XapiService s, CancellationToken ct) =>
        {
            var body = await JsonSerializer.DeserializeAsync<JsonElement>(http.Request.Body, cancellationToken: ct);
            http.Response.Headers["X-Experience-API-Version"] = "1.0.3";
            return Results.Ok(await s.StoreAsync(u.UserId, body, null, ct));
        });
        x.MapPut("/statements", async (HttpContext http, Guid statementId, ICurrentUser u, XapiService s, CancellationToken ct) =>
        {
            var body = await JsonSerializer.DeserializeAsync<JsonElement>(http.Request.Body, cancellationToken: ct);
            await s.StoreAsync(u.UserId, body, statementId, ct);
            http.Response.Headers["X-Experience-API-Version"] = "1.0.3";
            return Results.NoContent();
        });
        x.MapGet("/statements", async (HttpContext http, ICurrentUser u, XapiService s, CancellationToken ct) =>
        {
            var q = http.Request.Query;
            http.Response.Headers["X-Experience-API-Version"] = "1.0.3";
            // Một statement theo id (còn hiệu lực) hoặc statement đã vô hiệu (voidedStatementId); chỉ của chính người học
            if (Guid.TryParse(q["statementId"], out var id) || Guid.TryParse(q["voidedStatementId"], out id))
                return await s.GetAsync(id, voided: q.ContainsKey("voidedStatementId"), ct) is { } st && st.UserId == u.UserId ? Results.Text(XapiOutput.Render(st), "application/json") : Results.NotFound();
            if ((q.ContainsKey("statementId") || q.ContainsKey("voidedStatementId"))) return Results.BadRequest("statementId không hợp lệ.");
            DateTime? Time(string key) => q.TryGetValue(key, out var t) && DateTime.TryParse(t, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
            if (q.ContainsKey("since") && Time("since") is null || q.ContainsKey("until") && Time("until") is null) return Results.BadRequest("since/until phải là thời điểm ISO 8601.");
            Guid? reg = Guid.TryParse(q["registration"], out var rg) ? rg : null;
            if (q.ContainsKey("registration") && reg is null) return Results.BadRequest("registration không hợp lệ.");
            string? agentKey = null;
            if (q.ContainsKey("agent") && (agentKey = XapiIndex.AgentKeyFromJson(q["agent"])) is null) return Results.BadRequest("agent phải là JSON Agent/Group có định danh (mbox, mbox_sha1sum, openid hoặc account).");
            var format = q.TryGetValue("format", out var fmt) ? fmt.ToString() : "exact";
            if (!XapiFormat.All.Contains(format)) return Results.BadRequest("format phải là ids, exact hoặc canonical.");
            bool Flag(string key) => string.Equals(q[key], "true", StringComparison.OrdinalIgnoreCase);
            var filter = new StatementFilter(q["activity"], q["verb"], reg, Time("since"), Time("until"), Flag("ascending"),
                int.TryParse(q["limit"], out var lim) ? lim : 50, q["cursor"], agentKey, Flag("related_activities"), Flag("related_agents"));
            var languages = http.Request.Headers.AcceptLanguage.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(l => l.Split(';')[0]).Where(l => l.Length > 0 && l != "*").ToList();
            var (list, next) = await s.QueryAsync(u.UserId, filter, ct);
            string more = "";
            if (next is not null)
            {
                var keep = q.Where(kv => kv.Key != "cursor").Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}").Append($"cursor={next}");
                more = "/xapi/statements?" + string.Join("&", keep);
            }
            return Results.Text("{\"statements\":[" + string.Join(",", list.Select(st => XapiFormat.Apply(XapiOutput.Render(st), format, languages))) + "],\"more\":" + JsonSerializer.Serialize(more) + "}", "application/json");
        });
    }
}

/// <summary>Request API dùng cookie (từ trang web) mà thay đổi dữ liệu → bắt buộc header X-CSRF-TOKEN. Request dùng Bearer không cần.</summary>
public sealed class CookieCsrfFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var unsafeMethod = !HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && !HttpMethods.IsOptions(http.Request.Method);
        var bearer = http.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        if (unsafeMethod && !bearer && http.Request.Cookies.ContainsKey("lms.auth"))
        {
            if (!await antiforgery.IsRequestValidAsync(http)) return Results.Problem("Thiếu hoặc sai mã chống giả mạo (X-CSRF-TOKEN).", statusCode: 400);
        }
        return await next(context);
    }
}
