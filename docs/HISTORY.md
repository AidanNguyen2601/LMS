# Lịch sử xây dựng

Mục đích: người (hoặc Claude ở tài khoản khác) đọc file này cùng `CLAUDE.md`, `README.md`, `docs/ARCHITECTURE.md` là làm tiếp được, không cần lịch sử chat.

## Bối cảnh

- Chủ dự án: PM mảng HRM/ERP/CRM/E-Office, hướng tới Senior PM đa domain; không chuyên code, làm việc qua VS Code + Claude Code + Git.
- Mục tiêu: sản phẩm LMS thật cho doanh nghiệp (kiến trúc chuẩn, test, bảo mật, tài liệu).
- Yêu cầu ban đầu (26/11/2026): ASP.NET Core mới nhất + PostgreSQL; modular monolith + Web API + giao diện Razor; MVP gồm 4 nhóm: Khoá học & bài giảng, Thi & đánh giá, Quản lý đào tạo doanh nghiệp, Nền tảng & tích hợp (multi-tenant, phân quyền, SSO, SCORM/xAPI, Zoom/Teams, gamification).

## Các phiên bản

| Bản | Ngày | Nội dung |
|---|---|---|
| 0.1 nền tảng | 26/11/2026 | .NET 10 + PostgreSQL 17, 5 module, ~45 trang Razor, REST API v1, xAPI, job nền, chứng chỉ PDF tự vẽ, Docker Compose (db, mailpit, web), dữ liệu demo, 56 unit test. Kiểm tra biên dịch bằng stub (không có NuGet), chưa chạy với database thật. |
| 0.3 giai đoạn 3 | 11–12/12/2026 | Kế hoạch & ngân sách đào tạo (migration `TrainingPlans`, 2 quyền mới cấp tự động cho vai trò mẫu); đánh giá sau đào tạo Kirkpatrick (migration `Evaluations`); chống gian lận khi thi (migration `ExamProctoring`); upload file lớn chia nhỏ + chuyển video HLS bằng ffmpeg (migration `HlsVideo`, image Docker thêm ffmpeg ~+570 MB); xem trực tiếp Word/PowerPoint/Excel bằng LibreOffice (migration `OfficePreview`, image ~1,5 GB, tắt được bằng build-arg); tự điểm danh từ báo cáo Zoom/Teams (migration `SessionAttendanceImport`). |
| 0.4 giai đoạn 4 (đang làm) | 12/12/2026 | SCIM 2.0 đồng bộ nhân sự; xAPI Document API (migration `XapiDocuments`); push FCM cho mobile (migration `DeviceTokens`); giao diện tiếng Anh (resx + dịch HTML lúc xuất); SSO SAML 2.0 (Sustainsys.Saml2, cấu hình IdP theo doanh nghiệp); thử SSO OIDC đầu cuối với IdP giả, sửa: sự kiện UserCreated trong lần đăng nhập SSO đầu không tự giao đào tạo (bus đặt tenant theo sự kiện). |
| 0.2 giai đoạn 1+2 | 11/12/2026 | Quên mật khẩu qua email; sao lưu pg_dump (service `backup`); test tích hợp Testcontainers; logo doanh nghiệp; thu hồi chứng chỉ + mã QR; thông báo chấm tự luận; HTTPS qua Caddy (`--profile proxy`); xuất Excel/PDF; tuân thủ theo kỳ; mẫu email theo doanh nghiệp; khoá cứng lộ trình tuần tự (migration `PathOnlyEnrollment`); đào tạo lại cho lộ trình; trình soạn thảo + lọc HTML; 2FA TOTP (migration `TwoFactor`). Build/test chạy trong container `dotnet/sdk:10.0` (máy dev chưa có SDK 10). |

## Việc tiếp theo

Xem `docs/ROADMAP.md` (giai đoạn 3: kế hoạch/ngân sách đào tạo, Kirkpatrick, điểm danh Zoom/Teams, upload lớn + HLS, chống gian lận...).
