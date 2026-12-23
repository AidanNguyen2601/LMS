# Trạng thái tính năng & lộ trình

Ký hiệu: ✅ hoàn chỉnh · 🟡 có khung, chạy được ở mức cơ bản, cần hoàn thiện/kiểm thử với hệ thống thật · ⬜ chưa làm

> Đã build với package thật, chạy với PostgreSQL 17 thật (26/11/2026). Giai đoạn 1 + 2 hoàn thành 11/12/2026: 111 unit test + 12 test tích hợp (Testcontainers) đạt.

## Khoá học & bài giảng
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Danh mục, khoá học, chương, bài (7 loại), sắp xếp, nhân bản, xuất bản | ✅ | |
| Video tải lên / link, đo % xem, chống tua | ✅ | YouTube/Vimeo nhúng không đo được % |
| Tài liệu PDF xem trực tiếp; Word/PowerPoint/Excel xem trực tiếp (chuyển PDF bằng LibreOffice, hàng đợi nền) | ✅ | Đã thử 3 định dạng có tiếng Việt; file lớn >100 MB chỉ tải về; xem Excel nhiều cột có thể bị chia trang |
| Lộ trình học, tiến độ, chứng chỉ lộ trình | ✅ | Lộ trình tuần tự khoá cứng (khoá chỉ ghi danh qua lộ trình; khoá được giao trực tiếp không bị khoá) |
| Trình soạn thảo rich text (WYSIWYG) | ✅ | Bài đọc + mô tả khoá học; lọc HTML phía máy chủ (HtmlSanitizer). Chèn ảnh (tải lên ≤5 MB, kiểm tra nội dung, lưu theo doanh nghiệp) và bảng (Tab chuyển ô) ✅; tự thu nhỏ ảnh PNG/JPEG >1600 px hoặc >1 MB trước khi tải lên (trình duyệt); tự xoá ảnh không còn nội dung nào dùng sau 7 ngày (job nền) |
| Upload file lớn theo từng phần (có tiến trình, thử lại, nối tiếp) và chuyển video sang HLS (ffmpeg, hàng đợi nền, phát bằng hls.js, tự quay về file gốc khi chưa xong/lỗi) | ✅ | Nhiều mức chất lượng (ABR) ✅: playlist chính + 1080p/720p/480p theo kích thước gốc (không phóng to, dò bằng ffprobe; `Video:Renditions` để đổi, VD "720" = một mức), đã thử chuyển mã thật; tốn CPU và dung lượng gấp ~2 lần một mức; chưa thử phát hls.js trên trình duyệt thật; gói SCORM/xAPI (.zip, tối đa 1 GB) cũng tải từng phần ✅ (trang *Gói SCORM / xAPI*) |

## Thi & đánh giá
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| 5 loại câu hỏi, ngân hàng, nhập CSV | ✅ | |
| Đề cố định + ngẫu nhiên, đảo câu/đáp án, thời gian, lượt, khung giờ | ✅ | |
| Tự lưu, tự nộp hết giờ (client + server), chấm tự động, chấm tự luận | ✅ | Thông báo + email khi chấm xong tự luận |
| Chứng chỉ PDF tiếng Việt, tra cứu công khai, thu hồi/khôi phục, mã QR | ✅ | Màn hình *Chứng chỉ đã cấp*; PDF chứng chỉ thu hồi có dấu "ĐÃ THU HỒI"; nhắc chứng chỉ sắp hết hạn (30 ngày, 7 ngày, đã hết hạn) cho người nhận và quản lý, lọc "sắp hết hạn" ở màn hình quản trị, API `GET /api/v1/admin/certificates` cho HRM |
| Chống gian lận khi thi: ghi nhận rời tab/cửa sổ, thoát toàn màn hình, sao chép/dán; tự nộp khi vượt số lần vi phạm; ảnh camera định kỳ; nhật ký cho giám khảo | ✅ | Chỉ răn đe + bằng chứng (không ngăn tuyệt đối); chưa thử trên trình duyệt thật cho toàn màn hình/camera; nhận diện khuôn mặt ⬜ |

## Quản lý đào tạo doanh nghiệp
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Phòng ban (cây), chức danh, quản lý trực tiếp, nhập CSV, API đồng bộ HRM | ✅ | |
| Giao đào tạo theo đối tượng, hạn, tự giao nhân viên mới | ✅ | Hạn tự tính (N ngày sau ngày giao) và hạn đào tạo lại là 23:59 theo giờ doanh nghiệp |
| Nhắc hạn / quá hạn / báo quản lý, chống trùng | ✅ | Mẫu email theo doanh nghiệp (*Mẫu email*), gửi thử |
| Đào tạo lại định kỳ, gia hạn, miễn | ✅ | Áp dụng cả khoá học và lộ trình (chứng chỉ lộ trình mới mỗi chu kỳ) |
| Báo cáo tuân thủ, nhóm, thống kê khoá; xuất CSV/Excel/PDF; tuân thủ theo kỳ (tháng/quý) | ✅ | Theo kỳ tính lại từ dữ liệu giao; đào tạo lại chỉ chu kỳ hiện tại |
| Kế hoạch & ngân sách đào tạo năm (duyệt, dự toán, chi phí thực tế, theo quý/loại, chi phí/học viên, xuất Excel/PDF) | ✅ | Phân bổ ngân sách theo phòng ban con ✅ (khoá cùng ngân sách; chi phí gắn phòng ban, theo dõi còn lại/vượt); nhập chi phí từ CSV/Excel ✅ (tất cả hoặc không, báo lỗi theo dòng, ≤2.000 dòng); xuất Excel/PDF có phân bổ và cột phòng ban |
| Đề xuất đào tạo (nhân viên gửi, quản lý trực tiếp/bộ phận đào tạo duyệt; duyệt xong ghi danh khoá nội bộ và ghi chi phí vào kế hoạch/phòng ban) | ✅ | Trang *Đề xuất đào tạo* + API `/api/v1/me/training-requests` |
| Đánh giá sau đào tạo (Kirkpatrick 4 cấp: phiếu học viên, điểm thi trước/sau, quản lý đánh giá áp dụng sau N ngày, chỉ số kết quả) | ✅ | Nhắc lại phiếu chưa trả lời ✅ (sau 3 ngày, lặp 3 ngày, tối đa 2 lần); ROI (cấp 5) ✅ (lợi ích quy đổi từ chỉ số cấp 4 so với chi phí thực tế trong kế hoạch đào tạo; phụ thuộc giá trị quy đổi do người dùng nhập) |

## Nền tảng & tích hợp
| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Multi-tenant (dữ liệu tách biệt, thương hiệu, logo, tên miền, giới hạn user) | ✅ | |
| Phân quyền theo tính năng, vai trò tuỳ chỉnh, audit log | ✅ | |
| Đăng nhập mật khẩu, khoá tài khoản, rate limit, đổi/đặt lại mật khẩu, quên mật khẩu qua email, 2FA (TOTP + mã dự phòng) | ✅ | Bắt buộc 2FA theo doanh nghiệp/vai trò (*Cấu hình → Bắt buộc 2FA*; không áp cho SSO) ✅ |
| SSO Microsoft Entra ID / Google (OIDC) | 🟡 | Luồng authorization code đã thử đầu cuối với máy chủ OIDC giả chuẩn (đăng nhập, liên kết theo `oid`, tự tạo tài khoản, tên miền, tài khoản khoá); **chưa thử với Microsoft/Google thật** |
| SSO SAML 2.0 (Okta, ADFS, Keycloak...) | 🟡 | Mỗi doanh nghiệp khai IdP ở *Cấu hình → SAML* (Entity ID, SSO URL, chứng chỉ); đã thử đầu cuối với IdP SimpleSAMLphp (đăng nhập, tự tạo tài khoản, từ chối phản hồi bị sửa). Phản hồi sai chữ ký/hết hạn quay về trang đăng nhập với thông báo thân thiện (chi tiết trong log). Mặc định từ chối chữ ký SHA-1; chưa thử với Okta/ADFS thật. Đăng xuất đơn (SLO) hai chiều + AuthnRequest có chữ ký ✅ (chứng chỉ ký SP tự sinh, mã hoá bằng DataProtection, công bố trong metadata; đã thử đầu cuối với SimpleSAMLphp: ký/kiểm chữ ký, LMS → IdP, IdP → LMS, từ chối lệnh đăng xuất không ký) |
| SCIM 2.0 đồng bộ nhân sự (Users: tạo, sửa, PATCH, ngưng hoạt động, lọc; Groups = nhóm người dùng) | ✅ | Đã thử qua HTTP; chưa thử với Entra/Okta thật; externalId lưu và lọc được (`externalId eq`); `preferredLanguage` → ngôn ngữ ưa thích. Groups ✅: nhóm = **nhóm người dùng tự do** (một người thuộc nhiều nhóm; phòng ban vẫn theo thuộc tính department của người dùng), PATCH kiểu Entra/Okta, xoá nhóm = ngưng dùng; nhóm dùng làm đối tượng giao đào tạo; báo cáo tuân thủ/theo kỳ/tự dựng lọc theo nhóm ✅; nhóm động theo điều kiện (phòng ban, chức danh, vào làm trong N ngày) ✅ |
| SCORM 1.2 / 2004 runtime | 🟡 | Đủ completion/score/suspend_data; sequencing SCORM 2004 ⬜ |
| xAPI | 🟡 | LRS: statements + **State / Activity Profile / Agent Profile API** (ETag, If-Match, gộp JSON; đã thử qua HTTP); truy vấn statements (lọc activity/verb/registration/since/until, ascending, limit, phân trang `more`), vô hiệu hoá (voided / voidedStatementId), 409 khi gửi lại cùng id khác nội dung — đã thử qua HTTP; lọc theo agent, related_activities, related_agents và format=ids/exact/canonical ✅; **cmi5** ✅ (LMS.LaunchData, fetch token dùng một lần, statement launched/satisfied do LMS ghi, hoàn thành theo moveOn; đã thử đầu cuối với AU JavaScript). Gói nhiều AU/block ✅: mỗi AU một gói dùng chung thư mục, tạo nhanh một chương mỗi AU một bài, sao chép khoá mẫu chép thư mục một lần; chưa hỗ trợ AU ở máy chủ ngoài, điều kiện hoàn thành theo block (block được coi là chương: hoàn thành khi xong các bài) |
| Lớp học tập trung (ILT): học viên tự đăng ký, sức chứa, danh sách chờ tự lấp chỗ, quản lý duyệt đăng ký, điểm danh QR đổi mỗi phút, đánh giá lớp và giảng viên | ✅ | Tab *Lớp mở đăng ký* ở *Lớp học*; màn hình QR ở trang sửa lớp; API `/api/v1/me/sessions/...` |
| Giảng viên và đối tác đào tạo (hồ sơ nội bộ/bên ngoài, đơn giá giờ giảng, chống trùng lịch, giờ dạy, chi phí, điểm đánh giá, ghi chi phí giảng vào kế hoạch ngân sách) | ✅ | Trang *Giảng viên*; chọn hồ sơ khi tạo lớp |
| Khung năng lực (năng lực cấp 1–5, ma trận theo chức danh, quản lý đánh giá, khoảng cách, gợi ý khoá học nâng cấp) | ✅ | *Khung năng lực*, *Ma trận năng lực*, *Năng lực của tôi*, *Năng lực nhân viên*; cấp hiện tại = cao nhất giữa đánh giá và khoá đã hoàn thành |
| Kế hoạch phát triển cá nhân (IDP: mục tiêu theo năm, thêm từ khoảng cách năng lực, quản lý duyệt, tiến độ tự cập nhật theo khoá học) | ✅ | Trang *Kế hoạch phát triển*. |
| Kế hoạch kế nhiệm (vị trí then chốt, ứng viên, mức sẵn sàng, độ phủ, % phù hợp năng lực, gợi ý ứng viên) | ✅ | Trang *Kế nhiệm* (`/Admin/Succession`, quyền `TrainingManage`); đo phù hợp theo ma trận năng lực của chức danh vị trí; vị trí quan trọng cao cần ≥2 ứng viên và 1 người sẵn sàng ngay; nút *Lập mục tiêu* thêm mục tiêu phát triển từ khoảng cách năng lực vào kế hoạch phát triển của ứng viên |
| Khảo sát độc lập và đo mức độ gắn kết (ẩn danh thật sự, theo phòng ban, chỉ số gắn kết 0–100, che nhóm dưới 5 người, tự đóng, xuất CSV) | ✅ | *Khảo sát & gắn kết* (cần quyền quản lý đào tạo) và *Khảo sát* của học viên |
| Gợi ý khoá học theo luật (khoảng cách năng lực, đồng nghiệp cùng chức danh, cùng chủ đề đã học) | ✅ | Trang *Gợi ý cho bạn*, API `GET /api/v1/me/recommendations`; chưa dùng AI/học máy |
| Bảng điều khiển đào tạo cho lãnh đạo (tuân thủ, quá hạn, dự báo nguy cơ quá hạn, xu hướng 12 tháng, so sánh phòng ban) | ✅ | Trang *Báo cáo → Bảng điều khiển* (`/Reports/Dashboard`, quyền `ReportsView`); nguy cơ = hạn ≤3 ngày tiến độ <90% hoặc hạn ≤14 ngày tiến độ <50% |
| Báo cáo tuân thủ gửi định kỳ qua chuông + email (hằng tuần/tháng; toàn doanh nghiệp hoặc nhân viên cấp dưới) | ✅ | Trang *Báo cáo định kỳ* (`/Reports/Subscriptions`); job nền gửi đúng một lần mỗi kỳ (thứ Hai / ngày 1); email kèm CSV; kiểm tra lại quyền người nhận lúc gửi |
| Báo cáo tự dựng (chọn cột, lọc phòng ban/trạng thái/số ngày, gộp nhóm; xem, tải CSV, gửi email định kỳ) | ✅ | Trang *Báo cáo tự dựng* (`/Reports/Custom`); năm nguồn: đào tạo được giao, ghi danh khoá học, kết quả thi, chứng chỉ, chi phí đào tạo (chi phí chỉ cho người có quyền xem báo cáo toàn doanh nghiệp); chỉ chủ báo cáo xem |
| Đợt khai giảng (cohort) cho khoá học: ngày mở/đóng đăng ký, sĩ số, hạn hoàn thành chung | ✅ | Trang *Khoá học → Đợt khai giảng*; khoá có đợt thì tự đăng ký phải qua đợt đang mở (API `POST /me/courses/{id}/enroll?intakeId=`); giao bắt buộc/ghi danh quản trị không bị ảnh hưởng |
| Hỏi đáp theo khoá học (câu hỏi, trả lời, chọn câu đúng, kiểm duyệt) và ghi chú/đánh dấu bài học | ✅ | Trang *Hỏi đáp* (`/Learn/Discussion?courseId=`) chỉ cho học viên đã ghi danh, người có quyền quản lý khoá kiểm duyệt; chủ khoá nhận thông báo câu hỏi mới; *Ghi chú của tôi* (`/Learn/Notes`), ghi chú riêng từng người |
| Thư viện khoá mẫu: đặt khoá làm mẫu, tạo khoá mới (Nháp) từ mẫu | ✅ | Trang *Khoá mẫu* (`/Admin/Courses/Templates`); khoá mẫu ẩn khỏi danh mục/gợi ý và không đăng ký được; khoá mẫu dùng chung giữa doanh nghiệp ✅ (quản trị nền tảng đặt khoá ở doanh nghiệp "system" làm mẫu → *Chia sẻ cho mọi doanh nghiệp*; doanh nghiệp tạo bản sao riêng gồm file, gói SCORM/xAPI/cmi5, ảnh nội dung, đề thi + ngân hàng câu hỏi (module Đánh giá sao chép qua sự kiện SharedCourseCopied)); sửa lỗi xoá khoá bản sao làm mất file dùng chung |
| Zoom / Teams tạo phòng tự động | 🟡 | Code theo tài liệu API, cần thử với tài khoản thật; tự lấy điểm danh từ báo cáo Zoom/Teams ✅ (code theo tài liệu API + test với JSON mẫu; chưa thử tài khoản thật) |
| Gamification: điểm, huy hiệu, bảng xếp hạng | ✅ | |
| Webhook gửi sự kiện ra ngoài (người dùng mới, hoàn thành khoá/lộ trình, đạt thi, cấp chứng chỉ; ký HMAC-SHA256, thử lại 6 lần lùi dần, tự tắt khi lỗi liên tiếp) | ✅ | Chặn địa chỉ mạng nội bộ lúc kết nối (chống SSRF, `WEBHOOK_ALLOW_PRIVATE_NETWORK` để mở cho ERP trong LAN); *Webhook* trong menu Hệ thống; đã gửi thật qua HTTP tới chính ứng dụng; chưa thử với ERP thật |
| REST API v1 cho mobile | ✅ | Đăng ký thiết bị `/me/devices` + push qua FCM (Android, iOS qua FCM, web) |
| Push notification mobile (FCM HTTP v1: JWT service account, hàng đợi nền, tự xoá token hết hiệu lực) | 🟡 | Đã thử đường HTTP với máy chủ FCM giả; chưa gửi thật qua Firebase (cần service account); APNs trực tiếp ⬜; tắt push theo loại thông báo ✅ (trang Tài khoản + `GET/PUT /api/v1/me/push-preferences`) |
| Đa ngôn ngữ giao diện (EN) | 🟡 | Nút VI/EN (cookie), từ điển resx ~1.580 mục, dịch HTML lúc xuất (khớp nguyên văn + mẫu `{0}`/`{s0}`, gộp khoảng trắng): mọi trang học viên, quản lý và quản trị (đã quét 190 trang ở chế độ EN, phần còn lại là dữ liệu người dùng), thông báo flash sau thao tác, câu xác nhận (`data-confirm`), thông báo lỗi nghiệp vụ (~320 câu, test `ErrorMessageTranslationTests` báo câu thiếu), chữ do JS tạo (`lms.t`, danh sách ở `JsStrings.cs`: thanh soạn thảo, làm bài thi, tải file, biểu đồ). **Ngôn ngữ ưa thích từng người** (`users.PreferredLanguage`: lưu khi bấm VI/EN, tự áp khi đăng nhập trên máy khác, nhận từ SCIM `preferredLanguage`): email, thông báo đẩy, CSV gửi kèm, chứng chỉ PDF theo ngôn ngữ người nhận; chuông dịch lúc hiển thị; Excel/CSV/PDF báo cáo theo ngôn ngữ người tải (file mẫu nhập liệu giữ tiếng Việt). API mobile theo `Accept-Language` (lỗi, thông báo, lý do gợi ý) + `PUT /api/v1/me/language` ✅. Chưa dịch: mẫu email doanh nghiệp tự viết, nội dung khoá học (dữ liệu người dùng) |

## Kỹ thuật
| Việc | Ưu tiên |
|---|---|
| ~~Build với package thật, tạo migration `Initial`~~ | ✅ 26/11/2026 |
| ~~Test tích hợp với PostgreSQL thật (Testcontainers)~~ | ✅ `tests/Lms.IntegrationTests` — bổ sung dần cho luồng mới |
| Outbox cho sự kiện | ✅ Sự kiện ghi cùng giao dịch với dữ liệu (`org.outbox_messages`); app tắt giữa chừng thì job nền phát lại sau 5 phút; handler lỗi lưu `org.failed_events`, chạy lại tối đa 6 lần, trang *Sự kiện lỗi*. Phát theo kiểu ít nhất một lần nên handler có thể chạy lặp |
| ~~Khoá phân tán cho job nền khi chạy nhiều instance~~ | ✅ `IDistributedLock` (`pg_advisory_lock`): job nền, webhook, chuyển mã video, xem trước tài liệu; chặn vượt sĩ số. Nhịp job nền lưu database theo từng máy chủ (trang Theo dõi hệ thống thấy đủ; máy đã bị thay khi build lại container hoặc im lặng quá 1 ngày tự ẩn, dòng quá 30 ngày tự xoá) và mã fetch cmi5 lưu database (băm, dùng một lần) — không cần sticky session lớp/đợt khi đăng ký đồng thời |
| Concurrency token (`xmin`) | ✅ Kế hoạch đào tạo, đề xuất, kế hoạch phát triển, khoá học, đợt khai giảng, lớp học, khảo sát, vị trí kế nhiệm, đợt giao, đề thi, lộ trình. Form sửa khoá học, vị trí kế nhiệm, đợt giao, đề thi, lộ trình, lớp học, khảo sát, đợt khai giảng báo khi người khác đã lưu trước. Không áp cho người dùng (bản ghi đổi mỗi lần đăng nhập) |
| Lưu file S3/Azure Blob + CDN | Khi đưa lên cloud |
| ~~Serilog + OpenTelemetry, dashboard giám sát~~ | ✅ Log có cấu trúc, xuất OTLP; dashboard Aspire (`--profile monitor`). Cảnh báo tự động cho quản trị doanh nghiệp (chuông + email, tối đa 3 giờ/lần) và email đội vận hành (`ALERT_EMAIL`); Trang *Theo dõi hệ thống* (quản trị nền tảng, `/Platform/Monitor`): nhịp chạy job nền (báo khi đứng quá 3 chu kỳ), sự kiện lỗi, outbox kẹt, webhook, email/job lỗi 24h, hàng đợi chuyển đổi file theo từng doanh nghiệp. chưa có cảnh báo khi cả ứng dụng ngừng chạy (cần công cụ theo dõi bên ngoài gọi `/health`) |
| ~~CI GitHub Actions: build, test, build image~~ | ✅ `.github/workflows/ci.yml` (chạy khi push `main` và pull request) |
| Kiểm thử tải với dữ liệu lớn | ✅ Lệnh `load-data create/remove` (10.000 người, 100.000 ghi danh; README). Đã sửa: chi tiết đợt giao (14,6 MB → 164 KB, tìm kiếm + chia trang), lượt làm bài thi, ô chọn người khi > 300 người (nhập email), danh sách thành viên nhóm, cập nhật nhóm động (so sánh bằng HashSet), nhắc hạn job nền (không theo dõi bản ghi chỉ đọc: 108 → 32 giây cho 2.600 lần nhắc), ngắt tạm khi máy chủ email lỗi, log thời gian từng bước job nền. Hàng đợi email ✅ (`engagement.email_messages`): thông báo ghi email cùng giao dịch, worker gửi song song (`SMTP_PARALLELISM`, mặc định 4, khoá phân tán), gửi lại sau 1/5/15/60/180 phút, hết 6 lần → trang *Sự kiện lỗi* (gửi lại từng email/tất cả); trang Theo dõi hệ thống hiện số email chờ/kẹt quá 15 phút; 2.657 email gửi trong ~1 phút, bước nhắc hạn 141 → 28 giây (soạn email dùng lại mẫu trong cùng lượt chạy) |
| Xuất toàn bộ dữ liệu doanh nghiệp (zip) | ✅ Trang *Xuất dữ liệu* (quản trị doanh nghiệp) và nút tải ở trang *Doanh nghiệp* (quản trị nền tảng): mỗi bảng một CSV (danh sách bảng đọc từ database nên bảng mới tự có), đọc nhất quán trong một giao dịch, bỏ cột/thiết lập bí mật, tuỳ chọn kèm file đã tải lên, ghi nhật ký kiểm toán. Chưa có: nhập lại dữ liệu từ file xuất, xuất nền cho doanh nghiệp có nhiều GB file (hiện tạo file tạm ngay khi bấm) |
| ~~Sao lưu PostgreSQL định kỳ (pg_dump)~~ | ✅ service `backup` (README mục 8) |
| ~~HTTPS + reverse proxy~~ | ✅ Caddy, `--profile proxy` (README mục 7) |
