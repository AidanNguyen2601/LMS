# Trạng thái tính năng & lộ trình

Ký hiệu: ✅ hoàn chỉnh trong bản nền tảng · 🟡 có khung, chạy được ở mức cơ bản, cần hoàn thiện/kiểm thử với hệ thống thật · ⬜ chưa làm

> Bản nền tảng được kiểm tra biên dịch với stub EF Core/Npgsql (môi trường tạo không tải được NuGet) và 56 unit test logic đều đạt. **Chưa chạy với PostgreSQL thật** — việc đầu tiên là build/chạy thật và sửa lỗi phát sinh (xem CLAUDE.md).

## Khoá học & bài giảng
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Danh mục, khoá học, chương, bài (7 loại), sắp xếp, nhân bản, xuất bản | ✅ | |
| Video tải lên / link, đo % xem, chống tua | ✅ | YouTube/Vimeo nhúng không đo được % |
| Tài liệu PDF xem trực tiếp, Office tải về | ✅ | Xem trực tiếp Office: cần dịch vụ chuyển đổi (⬜) |
| Lộ trình học, tiến độ, chứng chỉ lộ trình | ✅ | Lộ trình tuần tự hiện chỉ gợi ý, chưa khoá cứng (⬜) |
| Trình soạn thảo rich text (WYSIWYG) | ⬜ | Hiện là văn bản thuần giữ xuống dòng; cần thư viện + HtmlSanitizer |
| Upload file lớn có tiến trình, chuyển mã video HLS | ⬜ | |

## Thi & đánh giá
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| 5 loại câu hỏi, ngân hàng, nhập CSV | ✅ | |
| Đề cố định + ngẫu nhiên, đảo câu/đáp án, thời gian, lượt, khung giờ | ✅ | |
| Tự lưu, tự nộp hết giờ (client + server), chấm tự động, chấm tự luận | ✅ | Chưa gửi thông báo khi chấm xong tự luận (⬜ nhỏ) |
| Chứng chỉ PDF tiếng Việt, tra cứu công khai, thu hồi (service) | ✅ | Màn hình thu hồi chứng chỉ ⬜; mã QR ⬜ |
| Chống gian lận nâng cao (khoá tab, camera) | ⬜ | |

## Quản lý đào tạo doanh nghiệp
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Phòng ban (cây), chức danh, quản lý trực tiếp, nhập CSV, API đồng bộ HRM | ✅ | |
| Giao đào tạo theo đối tượng, hạn, tự giao nhân viên mới | ✅ | |
| Nhắc hạn / quá hạn / báo quản lý, chống trùng | ✅ | Mẫu email đơn giản; mẫu theo doanh nghiệp ⬜ |
| Đào tạo lại định kỳ, gia hạn, miễn | ✅ | Đào tạo lại cho lộ trình ⬜ |
| Báo cáo tuân thủ, nhóm, thống kê khoá, xuất CSV | ✅ | Xuất Excel/PDF ⬜; báo cáo lịch sử theo kỳ ⬜ |
| Kế hoạch & ngân sách đào tạo, đánh giá sau đào tạo (Kirkpatrick) | ⬜ | |

## Nền tảng & tích hợp
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Multi-tenant (dữ liệu tách biệt, thương hiệu, tên miền, giới hạn user) | ✅ | Logo upload ⬜ |
| Phân quyền theo tính năng, vai trò tuỳ chỉnh, audit log | ✅ | |
| Đăng nhập mật khẩu, khoá tài khoản, rate limit, đổi/đặt lại mật khẩu | ✅ | Quên mật khẩu qua email ⬜; 2FA ⬜ |
| SSO Microsoft Entra ID / Google (OIDC) | 🟡 | Cần đăng ký app và thử thật; SAML ⬜; SCIM ⬜ |
| SCORM 1.2 / 2004 runtime | 🟡 | Đủ completion/score/suspend_data; sequencing SCORM 2004 ⬜ |
| xAPI | 🟡 | LRS tối giản (statements); State/Profile API ⬜, cmi5 ⬜ |
| Zoom / Teams tạo phòng tự động | 🟡 | Code theo tài liệu API, cần thử với tài khoản thật; tự lấy điểm danh từ báo cáo Zoom/Teams ⬜ |
| Gamification: điểm, huy hiệu, bảng xếp hạng | ✅ | |
| REST API v1 cho mobile | ✅ | Push notification (FCM/APNs) ⬜ |
| Đa ngôn ngữ giao diện (EN) | ⬜ | Hiện tiếng Việt cố định; chuyển sang resx |

## Kỹ thuật
| Việc | Ưu tiên |
|---|---|
| Build với package thật, tạo migration `Initial` | Cao — làm ngay |
| Test tích hợp với PostgreSQL thật (Testcontainers) cho service chính | Cao |
| Outbox cho sự kiện (đảm bảo xử lý khi app lỗi giữa chừng) | Trung bình |
| Khoá phân tán cho job nền khi chạy nhiều instance (`pg_advisory_lock`) | Trung bình (khi scale) |
| Concurrency token (`xmin`) cho bảng hay sửa đồng thời | Trung bình |
| Lưu file S3/Azure Blob + CDN | Khi đưa lên cloud |
| Serilog + OpenTelemetry, dashboard giám sát | Trung bình |
| CI GitHub Actions: build, test, build image | Trung bình |
| Sao lưu PostgreSQL định kỳ (pg_dump) | Cao khi có dữ liệu thật |
| HTTPS + reverse proxy (Caddy/Nginx) khi đưa ra Internet | Cao khi triển khai |
