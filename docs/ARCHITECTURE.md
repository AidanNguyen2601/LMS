# Kiến trúc

## Tổng quan

Modular monolith: một ứng dụng triển khai, chia thành module nghiệp vụ có ranh giới rõ (project riêng, schema database riêng, giao tiếp qua sự kiện). Khi cần tách microservice, mỗi module đã có sẵn ranh giới dữ liệu và hợp đồng sự kiện.

```
                ┌───────────────────────────── Lms.Web ─────────────────────────────┐
  Trình duyệt ─▶│ Razor Pages (UI)   REST /api/v1 (mobile)   /xapi   /content /files │
  App mobile  ─▶│ Auth: Cookie | Bearer token | OIDC (Microsoft, Google)            │
                │ UserContextMiddleware → RequestContext (tenant, user, quyền)       │
                └───────────────┬──────────────────────────────────────────────────┘
                                │ gọi service
   ┌────────────┬───────────────┼───────────────┬──────────────┬──────────────┐
   │Organization│   Learning    │  Assessment   │   Training   │  Engagement  │
   │ tenant,user│ course,lesson │ question,exam │ assignment,  │ points,badge │
   │ role, dept │ path,progress │ attempt,cert  │ reminder,    │ notification │
   │            │ SCORM/xAPI    │               │ report,session│             │
   └─────┬──────┴──────┬────────┴──────┬────────┴──────┬───────┴──────┬───────┘
         │             └──── IEventBus (in-process) ───┘              │
   ┌─────▼────────────────────── Lms.Infrastructure ─────────────────▼───────┐
   │ LmsDbContext (PostgreSQL, query filter tenant, audit)  SMTP  FileStorage │
   │ PDF chứng chỉ   Zoom/Teams   BackgroundWorker   DbInitializer/DemoSeeder │
   └──────────────────────────────────────────────────────────────────────────┘
```

## Module và phụ thuộc

| Module | Schema | Nội dung | Phụ thuộc |
|---|---|---|---|
| SharedKernel | — | Entity gốc, ITenantEntity, ICurrentUser, IEventBus + sự kiện, Permissions, Csv | EF Core |
| Organization | `org` | Tenant, User, Role, Department, JobTitle, TenantSetting; xác thực, nhập nhân sự | SharedKernel |
| Learning | `learning` | Category, Course, Section, Lesson, LearningPath, Enrollment, LessonProgress, CourseCompletion, ContentPackage, ScormRuntime, XapiStatement | Organization |
| Assessment | `assessment` | QuestionBank, Question, Exam, ExamAttempt, AttemptQuestion, Certificate | Learning, Organization |
| Training | `training` | TrainingAssignment, AssignmentTarget, ReminderLog, VirtualSession, SessionAttendee | Learning, Organization |
| Engagement | `engagement` | PointTransaction, Badge, UserBadge, Notification | Organization |
| Infrastructure | `audit` | LmsDbContext, AuditLog, triển khai interface hạ tầng | tất cả module |

## Luồng sự kiện chính

| Sự kiện | Phát từ | Ai xử lý |
|---|---|---|
| `UserCreated` | Tạo/nhập/SSO người dùng | Training: tự giao các đợt đào tạo tự động |
| `LessonCompleted` | Learning.ProgressService | Engagement: cộng điểm |
| `CourseCompleted` | Learning.ProgressService | Assessment: cấp chứng chỉ · Training: đánh dấu hoàn thành đợt giao, tạo phiếu đánh giá Kirkpatrick · Learning: cập nhật lộ trình · Engagement: điểm, huy hiệu, thông báo |
| `LearningPathCompleted` | Learning.LearningPathService | Assessment: chứng chỉ lộ trình · Training · Engagement |
| `ExamPassed` | Assessment.AttemptService | Learning: hoàn thành bài loại Bài thi · Engagement: điểm |
| `SessionAttended` | Training.SessionService (điểm danh) | Learning: hoàn thành bài loại Lớp trực tuyến |

Bus chạy trong tiến trình, cùng scope/DbContext; lỗi handler được log và không chặn handler khác. Nơi phát gọi `events.Stage(e)` trước SaveChanges rồi `PublishAsync(e)` sau đó (outbox `org.outbox_messages`): app sập giữa chừng thì job nền phát lại. Handler lỗi được lưu vào `org.failed_events` và chạy lại. Phát ít nhất một lần nên handler phải chịu được chạy lại.

## Hoàn thành khoá học

- Khoá hoàn thành khi **mọi bài bắt buộc** hoàn thành (khoá không có bài bắt buộc → mọi bài).
- Cách một bài hoàn thành: Bài đọc/Tài liệu/Liên kết → học viên bấm Hoàn thành; Video → xem ≥ `MinWatchPercent` (vị trí xa nhất chỉ tăng theo thời gian thực, chống tua); SCORM → `lesson_status` completed/passed (1.2) hoặc `completion_status=completed`/`success_status=passed` (2004); xAPI → statement verb completed/passed với `registration` = Id bài; Bài thi → đạt; Lớp trực tuyến → được điểm danh.
- Hoàn thành ghi `CourseCompletion` (bảng điểm, có `ExpiresAt` theo hiệu lực chứng chỉ) — nguồn cho báo cáo tuân thủ, chứng chỉ, đào tạo lại.

## Giao đào tạo & tuân thủ

- `TrainingAssignment` + `AssignmentAudience` (toàn công ty / phòng ban gồm con / chức danh / cá nhân) → `SyncAsync` tính đối tượng (`AudienceResolver`), ghi danh khoá/lộ trình kèm hạn, tạo `AssignmentTarget` (một dòng/người/đợt).
- Job nền mỗi `Jobs:IntervalSeconds`: đồng bộ đợt tự động (mỗi giờ), mở chu kỳ đào tạo lại (`RecurrencePolicy`, trước hạn 30 ngày), gửi nhắc (`ReminderPlanner` + `ReminderLog.DedupKey` duy nhất chống trùng), nhắc lớp trước 24h, tự nộp bài thi quá giờ.
- Trạng thái tuân thủ (`ComplianceCalculator`): Hoàn thành đúng hạn / trễ hạn / Đang học / Chưa học / Quá hạn / Miễn. Tỷ lệ = hoàn thành ÷ (tổng − miễn).

## Multi-tenant & bảo mật

- Mọi bảng nghiệp vụ có `TenantId`; `LmsDbContext` áp global query filter `TenantId == tenant hiện tại` và tự gán khi thêm. Request chưa đăng nhập → tenant rỗng → không đọc được dữ liệu nghiệp vụ.
- Tenant xác định: sau đăng nhập lấy từ claim `tid`; màn hình đăng nhập theo tên miền riêng (`Tenant.Hostname`) hoặc mã doanh nghiệp.
- Xác thực: cookie (web, HttpOnly, SameSite=Lax), bearer token ASP.NET Core (mobile, 1 giờ + refresh 14 ngày), OIDC. `SecurityStamp` đổi khi đổi mật khẩu/quyền/trạng thái → phiên cũ bị đăng xuất (kiểm tra mỗi request, cache 2 phút).
- Mật khẩu: PBKDF2 (ASP.NET Core Identity hasher), chính sách độ mạnh, khoá 15 phút sau 5 lần sai, rate limit đăng nhập 10 lần/phút/IP.
- Phân quyền theo tính năng (policy `perm:<mã>`), kiểm tra quyền theo dữ liệu trong service.
- CSRF: antiforgery cho form; API dùng cookie phải gửi `X-CSRF-TOKEN`.
- Header bảo mật (CSP, X-Frame-Options SAMEORIGIN, nosniff), HSTS ngoài môi trường dev.
- File: phát qua endpoint có kiểm tra quyền (`/files/lesson/{id}`, `/content/{packageId}/…`), chống path traversal, giải nén zip an toàn (zip-slip, giới hạn 1 GB).
- Audit log tự động cho thêm/sửa/xoá (ẩn trường nhạy cảm), xem ở *Nhật ký thao tác*.
- Bí mật chỉ qua biến môi trường/`.env`; cổng chỉ mở trên `127.0.0.1`.

## Xử lý nền (hàng đợi)

- `LmsBackgroundWorker` (mỗi `Jobs:IntervalSeconds`, theo từng doanh nghiệp): đồng bộ giao đào tạo, nhắc hạn, đào tạo lại, nộp bài quá giờ, nhắc đánh giá cấp 3, **tự điểm danh lớp Zoom/Teams đã kết thúc**, xoá ảnh camera thi quá hạn, dọn file tải lên dở.
- `VideoTranscodeWorker` và `DocumentPreviewWorker` (hosted service riêng, mỗi lần một việc): lấy bài có trạng thái `Pending` ở mọi doanh nghiệp (truy vấn liên tenant có chủ đích rồi đặt tenant theo bài), chạy ffmpeg (video → HLS) hoặc LibreOffice (Word/PowerPoint/Excel → PDF), ghi `Ready/Failed`. Khởi động lại thì việc dở được xếp hàng lại; file bị thay giữa chừng thì bỏ kết quả. Thiếu ffmpeg/LibreOffice → tự tắt, ứng dụng phát/cho tải file gốc.

## Lưu trữ

- PostgreSQL: dữ liệu nghiệp vụ (JSON CMI SCORM, xAPI statement dạng `jsonb`).
- File: `IFileStorage` → `LocalFileStorage` (volume `/data/files`, khoá `{tenantId}/{loại}/{guid}_{tên}`). Thay bằng S3/Azure Blob bằng cách viết class mới (gói SCORM cần phát qua endpoint hoặc CDN có ký URL).

## Quyết định thiết kế

- **Razor Pages** thay vì SPA: ít công nghệ, SEO/khả năng truy cập tốt, phù hợp đội nhỏ; API v1 riêng cho mobile.
- **Một DbContext, nhiều schema**: giao dịch đơn giản, báo cáo liên module dễ; ranh giới module giữ bằng project reference một chiều + sự kiện.
- **Tự viết PDF** (Infrastructure/Pdf) thay vì thư viện thương mại: không phụ thuộc giấy phép, đủ cho chứng chỉ; báo cáo PDF phức tạp có thể dùng QuestPDF (lưu ý giấy phép thương mại).
- **Id Guid v7** do ứng dụng sinh: an toàn khi lộ URL, sắp xếp theo thời gian, index tốt.
- **Bearer token của ASP.NET Core** (không JWT): không cần thư viện ngoài; nếu cần chia sẻ token giữa nhiều dịch vụ → chuyển sang JWT/OpenIddict.
