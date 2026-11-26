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

## Việc tiếp theo

Xem `docs/ROADMAP.md` — bắt đầu bằng mục "Việc cần làm đầu tiên" trong `CLAUDE.md`.
