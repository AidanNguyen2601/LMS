# CLAUDE.md — LMS Doanh nghiệp (EnterpriseLms)

Hướng dẫn cho Claude Code khi làm việc trong repo này. Đọc hết trước khi sửa code; đọc thêm `docs/ARCHITECTURE.md` khi thêm tính năng lớn.

## Dự án là gì

Hệ thống đào tạo trực tuyến (LMS) cho doanh nghiệp, đa doanh nghiệp (multi-tenant). Chủ dự án là PM mảng HRM/ERP, hiểu nghiệp vụ, không chuyên code: **giải thích ngắn gọn bằng tiếng Việt, nói rõ sửa file nào và vì sao.**

- .NET 10 (LTS), ASP.NET Core Razor Pages + Minimal API, EF Core 10 + PostgreSQL 17 (Npgsql)
- Modular monolith: 5 module nghiệp vụ + SharedKernel + Infrastructure + Web
- Giao diện, thông báo lỗi, comment: **tiếng Việt có dấu**. Tên class/biến/bảng: tiếng Anh.
- Chạy bằng Docker Compose: `db` (PostgreSQL), `mail` (Mailpit), `web` → http://127.0.0.1:8090

## Lệnh thường dùng

```bash
docker compose up --build -d            # build + chạy
docker compose logs web --tail 80       # xem lỗi
dotnet build                            # kiểm tra biên dịch (cần .NET 10 SDK)
dotnet test tests/Lms.UnitTests        # unit test logic thuần (nhanh, không cần Docker)
dotnet test tests/Lms.IntegrationTests # test tích hợp PostgreSQL thật (Testcontainers, cần Docker đang chạy)
dotnet run --project src/Lms.Web        # chạy không Docker (cần PostgreSQL ở 127.0.0.1:5432)
```

**Tuyệt đối không chạy** `docker compose down -v` (xoá database và file bài giảng) trừ khi chủ dự án yêu cầu rõ ràng.

## Việc cần làm đầu tiên (nền tảng mới bàn giao) — ĐÃ XONG 26/11/2026

Đã build với package thật (EF Core 10.0.15, Npgsql 10.0.4), 56 test đạt, đã có migration `Initial`, đã smoke test các luồng chính. Giữ lại các bước dưới để tham khảo:
1. `dotnet build` → sửa lỗi nếu có (thường là khác biệt nhỏ API EF Core/Npgsql/OpenIdConnect). Chạy `dotnet test`.
2. Tạo migration đầu tiên **trước khi có dữ liệu thật**:
   ```bash
   dotnet tool install --global dotnet-ef
   dotnet ef migrations add Initial -p src/Lms.Infrastructure -s src/Lms.Web -o Persistence/Migrations
   ```
   Có migration thì app tự `Migrate()`; chưa có thì `EnsureCreated()` (xem `DbInitializer`). Nếu database đã tạo bằng EnsureCreated, phải xoá volume `pgdata` một lần (hỏi chủ dự án trước).
3. `docker compose up --build -d`, đăng nhập mã doanh nghiệp `demo`, `admin@demo.vn` / `Demo@2026`, đi qua các luồng chính (xem README mục Kiểm thử thủ công).

## Cấu trúc

```
src/
  Lms.SharedKernel/          Entity gốc, ITenantEntity, ICurrentUser, IEventBus + sự kiện, Permissions, Csv, TextUtil
  Lms.Modules.Organization/  Tenant, User, Role, Department, JobTitle, TenantSetting, AuthService, UserService...
  Lms.Modules.Learning/      Course, Section, Lesson, LearningPath, Enrollment, Progress, SCORM/xAPI (Packages/)
  Lms.Modules.Assessment/    QuestionBank, Question, Exam, Attempt, GradingEngine, Certificate
  Lms.Modules.Training/      TrainingAssignment (giao bắt buộc), ReminderPlanner, ComplianceReport, VirtualSession (Zoom/Teams)
  Lms.Modules.Engagement/    Điểm thưởng, huy hiệu, bảng xếp hạng, Notification (chuông + email)
  Lms.Infrastructure/        LmsDbContext, DbInitializer/DemoSeeder, EventBus, SMTP, lưu file, PDF chứng chỉ, Zoom/Teams, job nền
  Lms.Web/                   Program.cs, Infrastructure/ (auth, quyền, middleware), Pages/ (Razor), Api/ (REST v1, xAPI, file)
tests/Lms.UnitTests/         Test logic thuần
tests/Lms.IntegrationTests/  Test service với PostgreSQL thật (LmsFixture: migration + dữ liệu demo, mỗi lớp test dùng chung)
```

Mỗi module: `Domain/` (entity), `Application/` (service, logic thuần, handler sự kiện), `Persistence/` (cấu hình EF, schema riêng), `XxxModule.cs` (đăng ký DI).

## Quy tắc bắt buộc

### Ranh giới module
- Phụ thuộc một chiều: Organization ← Learning ← Assessment; Training → Learning, Organization; Engagement → Organization. **Không tạo tham chiếu vòng.**
- Module cần phản ứng việc ở module khác → **dùng sự kiện** (`SharedKernel/Events`): phát bằng `IEventBus.PublishAsync`, xử lý bằng class `IEventHandler<T>` đăng ký trong `XxxModule.cs`.
- Service truy cập dữ liệu qua `DbContext` (inject `DbContext`, dùng `db.Set<T>()`), không inject `LmsDbContext` trong module.

### Đa doanh nghiệp (multi-tenant) — quan trọng nhất về bảo mật
- Entity thuộc doanh nghiệp kế thừa `TenantEntity`. `LmsDbContext` tự lọc theo tenant hiện tại và tự gán `TenantId` khi thêm.
- `IgnoreQueryFilters()` chỉ dùng khi bắt buộc (đăng nhập, tra cứu chứng chỉ công khai, quản trị nền tảng) và **phải tự lọc theo TenantId**.
- Job nền: tạo scope, gọi `RequestContext.SetTenant(id)` trước khi dùng service.
- Bảng con không có TenantId (`UserRole`, `RolePermission`) chỉ truy cập qua bảng cha đã lọc.

### Database
- Sửa entity → sửa cấu hình trong `Persistence/Configurations.cs` của module → tạo migration: `dotnet ef migrations add <TenMoTa> -p src/Lms.Infrastructure -s src/Lms.Web -o Persistence/Migrations`.
- Đặt tên bảng snake_case số nhiều, mỗi module một schema (`org`, `learning`, `assessment`, `training`, `engagement`, `audit`).
- Id do ứng dụng sinh (`Guid.CreateVersion7()`), đã cấu hình `ValueGeneratedNever` — không đổi.
- Thời gian lưu **UTC** (`DateTime` Kind = Utc, Npgsql bắt buộc). Đổi giờ hiển thị/nhập bằng `TenantTime` (Web).
- Không xoá/đổi tên cột đang có dữ liệu mà không hỏi. Khoá ngoại tới danh mục/dữ liệu lịch sử dùng `DeleteBehavior.Restrict`.
- Dữ liệu lịch sử đào tạo (CourseCompletion, Certificate, ExamAttempt) **không xoá**.

### Phân quyền
- Quyền theo tính năng trong `SharedKernel/Security/Permissions.cs`. Trang quản trị: `[HasPermission(Permissions.X)]` trên PageModel; API: `.RequirePermission(Permissions.X)`.
- Quyền mới: thêm hằng số + mục trong `Permissions.All`, cấp cho vai trò mẫu trong `DefaultRoles`, thêm menu ở `Web/Infrastructure/NavMenu.cs`. Doanh nghiệp đã tồn tại: viết migration dữ liệu hoặc hướng dẫn admin gán quyền.
- Kiểm tra quyền theo dữ liệu (học viên chỉ xem bài thi của mình, quản lý chỉ xem nhân viên cấp dưới) đặt trong service.

### Service và lỗi
- Lỗi nghiệp vụ: ném `ValidationException` / `NotFoundException` / `ForbiddenException` (thông báo tiếng Việt). Web tự hiển thị; API trả ProblemDetails.
- Logic tính toán (chấm điểm, tiến độ, nhắc hạn, đối tượng giao...) viết thành class tĩnh thuần C# và **viết unit test**.
- Luồng nghiệp vụ chạm database (phân tách tenant, đăng nhập, giao đào tạo, chứng chỉ...) → thêm test vào `tests/Lms.IntegrationTests` (dùng `f.Scope(tenantId)` như một request).
- Truy vấn EF: tránh hàm C# không dịch được sang SQL; báo cáo phức tạp → lấy dữ liệu rồi tính trong bộ nhớ, hoặc viết view/SQL riêng.

### Razor Pages
- Chuỗi giao diện tiếng Việt mới ở trang học viên/khung → thêm bản dịch vào `src/Lms.Web/Resources/SharedResource.en.resx` (khoá = câu tiếng Việt, xem README "Thêm/sửa bản dịch"). Câu có dữ liệu xen kẽ dùng mẫu `{0}` (số/ngày) hoặc `{s0}` (chữ).
- PageModel kế thừa `LmsPageModel`; dùng `RunAsync` (lỗi hiện trên form) hoặc `RunAndRedirectAsync` (thông báo flash).
- Form sửa chống ghi đè: entity có `b.Property<uint>("Version").IsRowVersion()`; OnGet gọi `LoadFormVersionAsync<T>(id)`, form có `<input type="hidden" name="FormVersion" value="@Model.FormVersion" />`, OnPost gọi `ExpectFormVersion<T>(id)` trước service (xem `ConcurrencyExpectations`).
- POST luôn có antiforgery (mặc định Razor Pages). JS gọi API dùng `lms.api(...)` (tự gửi header `X-CSRF-TOKEN`).
- Lỗi nghiệp vụ mới (`ValidationException`...): thêm câu vào resx (test `ErrorMessageTranslationTests` kiểm tra chuỗi cố định; câu có dữ liệu dùng mẫu `{s0}`/`{0}`).
- Thông báo mới (`NotifyAsync`) → thêm mẫu resx (`{s0}` cho chữ, `{0}` cho số/ngày) để chuông/email/push tiếng Anh dịch được. File xuất báo cáo: truyền `Loc.Lookup` (Csv.Write, XlsxWorkbook, `PdfReport.Translate`); file mẫu nhập liệu thì không.
- Hỏi xác nhận: `data-confirm="..."` trên form/nút (không dùng `onsubmit="return confirm(...)"`). Chữ tiếng Việt trong JS: `lms.t('...')` + thêm vào `Web/Infrastructure/JsStrings.cs` và resx.
- Trang dùng `RunAsync` phải có `<div asp-validation-summary="All" ...>` (lỗi nghiệp vụ nằm ở ModelState "").
- `<option selected="@(bool)">` hoạt động vì OptionTagHelper đã tắt trong `_ViewImports.cshtml`.
- Checkbox bool trong model có giá trị mặc định `true`: đặt `<input type="hidden" value="false">` **sau** checkbox (hoặc dùng `asp-for`).
- Màu dùng biến CSS (`--lms-accent`) trong `wwwroot/css/site.css`; không viết màu cứng mới.

### API cho mobile
- Thêm endpoint trong `Web/Api/ApiEndpoints.cs` dưới `/api/v1`. Không đổi hợp đồng API đã phát hành; thay đổi lớn → `/api/v2`.
- Trả DTO/anonymous object, không trả entity có navigation lớn.

### Bảo mật và bí mật
- Không đọc, in, commit `.env`. Không ghi mật khẩu, client secret, API key vào code hoặc log.
- File tải lên: kiểm tra phần mở rộng/kích thước; đường dẫn file luôn qua `IFileStorage.GetPhysicalPath` (chống path traversal); gói zip qua `SafeZip`.
- Không thêm thư viện JS/CSS từ CDN (CSP chỉ cho phép `self`); vendor vào `wwwroot/lib`.

## Cách làm việc

1. Yêu cầu lớn: nêu kế hoạch ngắn (module, file sẽ sửa, có cần migration không) trước khi sửa.
2. Sau khi sửa: `dotnet build`, `dotnet test`, rồi `docker compose up --build -d` và `docker compose logs web --tail 50`.
3. Mỗi thay đổi hoàn chỉnh = một commit, message tiếng Việt: `Thêm …` / `Sửa …` / `Nâng cấp …`.
4. Cập nhật `README.md` (cách dùng) và `docs/ROADMAP.md` (trạng thái tính năng) khi thêm/hoàn thiện tính năng.
