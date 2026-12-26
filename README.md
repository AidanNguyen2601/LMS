# LMS Doanh nghiệp

Hệ thống đào tạo trực tuyến cho doanh nghiệp: khoá học, lộ trình, thi trắc nghiệm/tự luận, chứng chỉ PDF, giao đào tạo bắt buộc theo phòng ban có nhắc hạn, báo cáo tuân thủ, SSO, SCORM/xAPI, lớp học Zoom/Teams, điểm thưởng & huy hiệu. Một hệ thống phục vụ nhiều doanh nghiệp (multi-tenant).

**Công nghệ:** .NET 10 (LTS) · ASP.NET Core Razor Pages + REST API · EF Core 10 · PostgreSQL 17 · Docker Compose · Bootstrap 5.

---

## 1. Chạy nhanh bằng Docker

Yêu cầu: Docker Desktop (Windows: bản AMD64 cho máy Intel/AMD).

```bash
cp .env.example .env          # Windows PowerShell: copy .env.example .env  → mở .env đổi mật khẩu
docker compose up --build -d  # lần đầu mất vài phút tải image và build
```

| Địa chỉ | Dùng để |
|---|---|
| http://127.0.0.1:8090 | Ứng dụng LMS |
| http://127.0.0.1:8025 | Mailpit — xem mọi email hệ thống gửi (môi trường phát triển) |
| http://127.0.0.1:8090/openapi/v1.json | Tài liệu REST API (OpenAPI) |
| http://127.0.0.1:8090/health | Kiểm tra sức khoẻ (database) |
| 127.0.0.1:5432 | PostgreSQL (user `lms`, mật khẩu trong `.env`) |

### Tài khoản demo (tạo tự động khi database trống)

| Mã doanh nghiệp | Email | Mật khẩu | Vai trò |
|---|---|---|---|
| `demo` | admin@demo.vn | `Demo@2026` | Quản trị hệ thống |
| `demo` | hr@demo.vn | `Demo@2026` | Quản lý đào tạo |
| `demo` | giangvien@demo.vn | `Demo@2026` | Giảng viên |
| `demo` | truongphong.it@demo.vn | `Demo@2026` | Quản lý phòng ban (có nhân viên cấp dưới) |
| `demo` | an@demo.vn, binh@demo.vn, … | `Demo@2026` | Học viên |
| `system` | admin@lms.local | theo `.env` | Quản trị nền tảng (tạo doanh nghiệp mới) |

Dữ liệu demo gồm 3 khoá học, ngân hàng câu hỏi, đề thi, lộ trình hội nhập, 2 đợt giao đào tạo (toàn công ty + phòng Công nghệ), 1 lớp trực tuyến, huy hiệu mẫu, 2 lượt thi mẫu (An đạt, Bình trượt). Tắt bằng `SEED_DEMO_DATA=false` trước lần chạy đầu. Database đã tạo từ phiên bản cũ: mỗi lần khởi động, app tự bổ sung các mẫu mới còn thiếu cho doanh nghiệp `demo` (không đụng dữ liệu đã có; `SEED_DEMO_DATA=false` cũng tắt việc này).

## 2. Phát triển với VS Code + Claude Code

1. Cài **.NET 10 SDK** (x64) và Git for Windows.
2. Giải nén vào thư mục dự án, tạo repo Git mới (GitHub Desktop hoặc `git init`), commit lần đầu. File `.env` đã nằm trong `.gitignore`.
3. Mở thư mục bằng VS Code, cài extension gợi ý (C# Dev Kit, Docker, Claude Code).
4. Mở Claude Code và yêu cầu: *"Đọc CLAUDE.md, làm mục 'Việc cần làm đầu tiên'"* — build với package thật, tạo migration `Initial`, chạy test.

Chạy không cần Docker cho web (vẫn dùng PostgreSQL trong Docker): `docker compose up -d db mail` rồi `dotnet run --project src/Lms.Web`.

## 3. Tính năng

### Khoá học & bài giảng
- Danh mục, khoá học (mã, cấp độ, thời lượng, ảnh bìa, công khai/chỉ người được giao, tự đăng ký, học tuần tự)
- Chương → bài giảng 7 loại: **Video** (tải lên MP4 hoặc link mp4/YouTube/Vimeo, đo % đã xem, chống tua), **Tài liệu** (PDF xem trực tiếp, Word/PPT tải về), **Bài đọc**, **SCORM 1.2/2004/xAPI**, **Bài thi**, **Lớp trực tuyến**, **Liên kết ngoài**
- Sắp xếp, nhân bản khoá học, xuất bản có kiểm tra thiếu nội dung, lưu trữ
- **Xem trực tiếp Word/PowerPoint/Excel**: tài liệu Office tải lên tự chuyển sang PDF (LibreOffice, chạy nền, file ≤ 100 MB) để xem ngay trên trình duyệt; chưa xong/lỗi thì học viên tải file gốc. Tắt bằng `OFFICE_PREVIEW_ENABLED=false`
- **Tải file lớn theo từng phần** (video/tài liệu đến 2 GB): thanh tiến trình, tốc độ, thời gian còn lại, tự thử lại và nối tiếp khi mạng đứt
- **Video HLS**: video tải lên tự chuyển sang HLS (ffmpeg, chạy nền) với nhiều mức chất lượng 1080p/720p/480p tuỳ video gốc — trình phát tự chọn mức theo tốc độ mạng; đổi danh sách mức bằng biến `Video__Renditions` (VD `720,480`; một số = một mức, nhẹ CPU); chưa xong hoặc lỗi thì phát file gốc. Trạng thái và nút *Chuyển mã lại* ở trang sửa bài giảng. Tắt bằng `VIDEO_HLS_ENABLED=false`
- **Lộ trình học** (chuỗi khoá học, có thể **khoá cứng tuần tự**), tiến độ khoá/lộ trình tự tính, bảng điểm (transcript), học viên xem thử bài "Xem thử"
- **Trình soạn thảo định dạng** cho bài đọc và mô tả khoá học (đậm, tiêu đề, danh sách, liên kết...), HTML được lọc an toàn phía máy chủ

### Thi & đánh giá
- Ngân hàng câu hỏi: một đáp án, nhiều đáp án, đúng/sai, điền khuyết, tự luận; độ khó; nhập từ CSV
- Đề thi: câu cố định + **lấy ngẫu nhiên** theo ngân hàng/độ khó, đảo câu/đáp án, giới hạn thời gian & số lượt, khung giờ mở/đóng, điểm đạt, điểm từng phần
- Làm bài: tự lưu từng câu, đồng hồ, **tự nộp khi hết giờ** (cả phía server), chấm tự động, **chấm tự luận** bởi giảng viên
- **Giám sát khi thi** (bật theo từng đề): ghi nhận chuyển tab/rời cửa sổ, thoát toàn màn hình, sao chép/dán; chặn sao chép/dán/chuột phải; **tự nộp** khi vượt số lần vi phạm; **chụp ảnh camera** mỗi 60 giây. Học viên phải đồng ý trước khi thi; ảnh tự xoá sau 90 ngày (`PROCTOR_RETENTION_DAYS`); giám khảo xem nhật ký + ảnh ở *Đề thi → Kết quả thi → biểu tượng khiên*. Đề giám sát chỉ làm được trên trình duyệt web
- **Chứng chỉ PDF** tiếng Việt (có hạn hiệu lực), **mã QR** + mã tra cứu công khai tại `/Verify`; màn hình *Chứng chỉ đã cấp* để **thu hồi/khôi phục** (có lý do, báo người nhận)
- Học viên nhận thông báo + email khi bài tự luận được chấm xong

### Quản lý đào tạo doanh nghiệp
- Phòng ban (cây), chức danh, quản lý trực tiếp; **nhập nhân sự từ CSV** (đồng bộ HRM, cũng có API)
- **Nhóm người dùng** (*Hệ thống → Nhóm người dùng*, quyền Quản lý người dùng): nhóm tự do như "Nhân viên mới Q1", một người thuộc nhiều nhóm; tạo tay hoặc đồng bộ từ SCIM; **nhóm động** tự cập nhật thành viên theo điều kiện (phòng ban, chức danh, vào làm trong N ngày — VD "Nhân viên mới 90 ngày") ở mỗi lượt job nền, nên đợt giao theo nhóm tự giao cho người mới; chọn làm đối tượng giao đào tạo. Báo cáo tuân thủ, tuân thủ theo kỳ, báo cáo tự dựng (và API `/reports/compliance?groupId=`) lọc được theo nhóm.
- **Giao đào tạo bắt buộc** cho toàn công ty / phòng ban (gồm phòng con) / chức danh / nhóm người dùng / cá nhân; hạn theo ngày cố định hoặc N ngày sau khi giao; **tự giao cho nhân viên mới**
- **Nhắc hạn tự động** (VD 7-3-1 ngày trước hạn), nhắc quá hạn định kỳ, **báo quản lý trực tiếp**; chống gửi trùng
- **Đào tạo lại định kỳ** cho khoá học và lộ trình (VD an toàn lao động 12 tháng), gia hạn, miễn đào tạo có lý do
- **Báo cáo tuân thủ** theo phòng ban/đợt giao (biểu đồ), **tuân thủ theo kỳ** (tháng/quý, xu hướng), báo cáo nhóm cho quản lý, thống kê khoá học — **xuất Excel (.xlsx), PDF, CSV**
- **Báo cáo tự dựng** (*Báo cáo → Báo cáo tự dựng*): nguồn đào tạo được giao, ghi danh, kết quả thi, chứng chỉ, chi phí đào tạo; chọn cột, lọc, gộp nhóm, lưu lại; tải CSV hoặc nhận CSV qua email hằng tuần/tháng. **Báo cáo định kỳ** cũng gửi kèm CSV. Phạm vi dữ liệu theo quyền của người nhận tại lúc gửi
- **Kế hoạch & ngân sách đào tạo năm** (*Quản lý đào tạo → Kế hoạch & ngân sách*): hạng mục theo tháng, dự toán, quy trình Nháp → Gửi duyệt → Duyệt/Từ chối → Đóng, ghi chi phí thực tế theo loại, so sánh dự toán–thực chi theo quý, cảnh báo vượt, chi phí/học viên hoàn thành (gắn đợt giao), xuất Excel/PDF
- **Đánh giá sau đào tạo (Kirkpatrick)** (*Quản lý đào tạo → Đánh giá sau đào tạo*): mẫu phiếu (tạo sẵn mẫu chuẩn), bật theo khoá học — học viên nhận phiếu cấp 1 khi hoàn thành, quản lý trực tiếp nhận phiếu cấp 3 sau N ngày; báo cáo 4 cấp (điểm TB, phân bố, góp ý ẩn danh, điểm thi trước/sau, chỉ số kết quả % đạt), xuất Excel. Học viên/quản lý trả lời ở *Học tập → Phiếu đánh giá*
- **Mẫu email theo doanh nghiệp** (*Hệ thống → Mẫu email*): sửa tiêu đề/nội dung từng loại email, lời chào, chân thư; gửi thử; mỗi mẫu có thêm **bản tiếng Anh** (gửi cho người chọn English, để trống = dùng bản tiếng Việt) và nút *Gửi thử bản tiếng Anh*

### Nền tảng & tích hợp
- **Multi-tenant**: mỗi doanh nghiệp dữ liệu riêng, thương hiệu (màu, **logo**), múi giờ, tên miền riêng; trang quản trị nền tảng tạo doanh nghiệp; trang *Theo dõi hệ thống* (quản trị nền tảng) xem nhịp chạy job nền, sự kiện lỗi, outbox kẹt, webhook, email/job lỗi và hàng đợi chuyển đổi file của mọi doanh nghiệp
- **Thư viện khoá mẫu** (*Khoá học → Khoá mẫu*): đặt khoá làm mẫu, tạo khoá mới (Nháp) từ mẫu. Quản trị nền tảng (mã `system`) đặt khoá mẫu → menu *Chia sẻ cho mọi doanh nghiệp*: mọi doanh nghiệp thấy ở mục "Khoá mẫu dùng chung" và tạo bản sao riêng (file, gói SCORM/xAPI/cmi5, ảnh nội dung được sao chép, đề thi kèm ngân hàng câu hỏi).
- **Bảo mật tài khoản**: quên mật khẩu qua email (link 30 phút, dùng một lần), **xác thực 2 lớp** bằng Google/Microsoft Authenticator + 10 mã dự phòng (*Tài khoản → Xác thực 2 lớp*; quản trị tắt giúp khi nhân viên mất điện thoại)
- **Phân quyền** theo tính năng (16 quyền, gồm *Lập kế hoạch đào tạo* và *Duyệt kế hoạch*), 5 vai trò mẫu, vai trò tuỳ chỉnh
- **SSO** Microsoft Entra ID (Azure AD) & Google (OpenID Connect), giới hạn theo tên miền email, tự tạo tài khoản
- **Kế hoạch đào tạo — phân bổ và nhập chi phí** (*Kế hoạch & ngân sách → chi tiết*): chia ngân sách cho các phòng ban con (khi kế hoạch còn sửa được), ghi chi phí theo phòng ban đã phân bổ và xem còn lại/vượt. Nhập nhiều khoản chi từ file CSV UTF-8 hoặc Excel (.xlsx) theo mẫu tải ngay trên trang; chỉ nhập khi mọi dòng hợp lệ
- **ROI đào tạo (Kirkpatrick cấp 5)** (*Đánh giá sau đào tạo → khoá học*): nhập giá trị quy đổi (đ) cho mỗi đơn vị cải thiện của chỉ số kết quả; hệ thống tính lợi ích, lợi ích ròng, ROI % và BCR so với chi phí thực tế ghi trong Kế hoạch & ngân sách (hạng mục thuộc khoá đó). Chưa có chi phí gắn khoá thì chưa tính ROI
- **Phiên đăng nhập** (*Tài khoản → Xác thực 2 lớp → Thiết bị đang đăng nhập*): xem thiết bị, IP, lần hoạt động gần nhất; đăng xuất từng thiết bị hoặc mọi thiết bị khác (có hiệu lực trong ≤ 30 giây). Quản trị: nút *Đăng xuất mọi phiên* ở trang sửa người dùng. *Cấu hình → Tự đăng xuất khi không hoạt động (phút)*: phiên web tự kết thúc sau N phút không dùng (xem video, thi, SCORM vẫn tính là hoạt động). Ứng dụng di động đăng nhập riêng (token), không nằm trong danh sách.
- **Bắt buộc 2FA** (*Cấu hình → Bắt buộc xác thực 2 lớp*): chọn không bắt buộc / mọi người dùng / chỉ vai trò chọn. Người dùng mật khẩu chưa bật 2FA bị chuyển tới trang cài đặt 2FA (API trả 403) cho tới khi bật; SSO không áp dụng. Có hiệu lực ngay; quản trị cấu hình vẫn vào được trang Cấu hình để chỉnh lại
- **SCIM 2.0** (*Cấu hình → Đồng bộ nhân sự SCIM*): Entra ID/Okta/HRM tự tạo, cập nhật, ngưng hoạt động nhân viên (khớp phòng ban/chức danh theo tên hoặc mã, quản lý, mã nhân viên). Token riêng từng doanh nghiệp (lưu băm, thu hồi được); ngưng hoạt động không xoá lịch sử. **Groups**: bật "Provision groups" ở IdP thì mỗi nhóm được gán cho ứng dụng thành một **nhóm người dùng** (menu *Hệ thống → Nhóm người dùng*, nguồn "SCIM", chỉ sửa ở IdP); một người thuộc được nhiều nhóm, phòng ban vẫn lấy từ thuộc tính department. Xoá nhóm ở IdP = ngưng dùng nhóm (giữ dữ liệu)
- **SSO SAML 2.0** (*Cấu hình → Đăng nhập một lần qua SAML*): nhập Entity ID, SSO URL và chứng chỉ ký của IdP; khai vào IdP các giá trị SP hiển thị (Entity ID `{APP_BASE_URL}/Saml2`, ACS `{APP_BASE_URL}/Saml2/Acs`). Nhân viên chọn *Đăng nhập bằng SSO doanh nghiệp (SAML)* sau khi nhập mã doanh nghiệp; email phải thuộc tên miền SSO. IdP chỉ ký SHA-1 (cũ): đặt `SSO_SAML_MIN_SIGNING_ALGORITHM=sha1` (không khuyến nghị). **Đăng xuất đơn (SLO)**: điền *Single Logout URL của IdP* và khai vào IdP `{APP_BASE_URL}/Saml2/Logout` — đăng xuất LMS sẽ đăng xuất luôn ở IdP và ngược lại (lệnh đăng xuất hai chiều đều phải có chữ ký). **AuthnRequest có chữ ký**: tích ô tương ứng nếu IdP yêu cầu. Chứng chỉ ký của LMS tự sinh lần đầu (lưu mã hoá trong thư mục dữ liệu) và có trong metadata `{APP_BASE_URL}/Saml2` — nhập metadata này vào IdP; muốn dùng chứng chỉ riêng: biến `Sso__Saml__SpCertificatePath` (file .pfx) + `Sso__Saml__SpCertificatePassword`
- **SCORM 1.2/2004** runtime + **xAPI** (LRS: statements, State, Activity Profile, Agent Profile — gói xAPI lưu được tiến độ/tuỳ chọn giữa các lần học); truy vấn statement lọc theo agent/related_activities/related_agents, format ids/canonical; **cmi5**: tải gói có cmi5.xml (gói nhiều AU, có block: mỗi AU thành một gói; nút *Thêm vào khoá học* ở trang Gói SCORM/xAPI tạo một chương với mỗi AU là một bài theo đúng thứ tự), bài tự hoàn thành theo moveOn của từng AU
- **Zoom / Microsoft Teams**: tạo phòng họp tự động, mời học viên, **tự lấy điểm danh từ báo cáo tham dự** (khớp theo email, đủ % thời lượng — mặc định 50% — thì được tính hoàn thành bài; chạy tự động ~15 phút sau khi lớp kết thúc, hoặc bấm *Lấy điểm danh* ở trang lớp học), điểm danh tay vẫn dùng được
- **Gamification**: điểm theo bài/khoá/thi/lộ trình (cấu hình được), huy hiệu, bảng xếp hạng
- **Giao diện tiếng Anh**: nút VI/EN ở thanh trên (nhớ bằng cookie); phủ mọi trang học viên, quản lý, quản trị, thông báo sau thao tác, hộp xác nhận và chữ do JavaScript tạo. Lựa chọn được lưu làm **ngôn ngữ ưa thích** của người dùng (đăng nhập máy khác tự áp; SCIM gửi `preferredLanguage` cũng được nhận): email, thông báo đẩy, chứng chỉ PDF gửi cho người đó theo ngôn ngữ này; Excel/CSV/PDF báo cáo theo ngôn ngữ người tải. Mẫu email doanh nghiệp tự soạn giữ nguyên như đã viết
- Thông báo trong ứng dụng + email + **push điện thoại** (FCM); nhật ký thao tác (audit log); REST API `/api/v1` cho app mobile

Trạng thái chi tiết từng phần (đã hoàn chỉnh / khung sẵn / chưa làm): xem `docs/ROADMAP.md`.

## 4. Cấu hình tích hợp

Tất cả cấu hình qua file `.env` (Docker) hoặc `appsettings.json` / User Secrets (chạy trực tiếp). Sau khi sửa `.env`: `docker compose up -d`.

**Email thật (Gmail):** `SMTP_HOST=smtp.gmail.com`, `SMTP_PORT=587`, `SMTP_USER`, `SMTP_PASSWORD` (App Password 16 ký tự), `SMTP_SSL=true`.

**SSO Microsoft Entra ID:** Azure Portal → App registrations → New (Accounts in any organizational directory) → Redirect URI (Web) `{APP_BASE_URL}/signin-microsoft` → tạo Client secret → điền `SSO_MICROSOFT_CLIENT_ID/SECRET`. Trong LMS: *Cấu hình* → khai báo tên miền email (VD `congty.vn`), bật tự tạo tài khoản nếu muốn.

**SSO Google:** Google Cloud Console → OAuth client ID (Web) → Redirect URI `{APP_BASE_URL}/signin-google` → điền `SSO_GOOGLE_CLIENT_ID/SECRET`.
n**SCIM (Entra ID):** Enterprise applications → New application → Provisioning → Automatic: *Tenant URL* = `{APP_BASE_URL}/scim/v2`, *Secret Token* = token tạo ở *Cấu hình → Đồng bộ nhân sự SCIM*. Mapping thuộc tính: userPrincipalName → userName, mail → emails[type eq "work"].value, displayName, jobTitle → title, department/employeeId/manager (extension enterprise). **Tắt "Provision Microsoft Entra ID Groups"** (chưa hỗ trợ Groups). Chưa thử với Entra thật.

> SSO yêu cầu `APP_BASE_URL` là địa chỉ thật người dùng truy cập (HTTPS khi đưa lên Internet).
> Thử SSO không cần tài khoản thật: chạy một IdP giả (ví dụ `ghcr.io/navikt/mock-oauth2-server`) trong cùng mạng Docker, đặt `SSO_MICROSOFT_CLIENT_ID`, `SSO_MICROSOFT_AUTHORITY=http://<tên-container>:8080/default`, `SSO_REQUIRE_HTTPS_METADATA=false` (**chỉ để thử**, không dùng khi chạy thật).

**Push điện thoại (Firebase Cloud Messaging):** Firebase Console → Project settings → Service accounts → *Generate new private key* → dán nguyên nội dung JSON (một dòng) vào `FCM_SERVICE_ACCOUNT_JSON` trong `.env`. App mobile gọi `POST /api/v1/me/devices` {"token","platform":"Android|Ios|Web","name"} sau khi đăng nhập và mỗi khi FCM đổi token, `DELETE /api/v1/me/devices?token=` khi đăng xuất; `POST /api/v1/me/devices/test` gửi thử. iOS: tải khoá APNs lên Firebase (Project settings → Cloud Messaging). Tin gửi nền, kèm `data.link` là đường dẫn tương đối (VD `/Learn/Course?id=...`) để app mở đúng màn hình. Mỗi người có thể tắt push theo loại thông báo (Tài khoản → "Thông báo đẩy trên điện thoại", hoặc `GET/PUT /api/v1/me/push-preferences` {"enabledKinds":[...]}); chuông và email không đổi.

**Zoom:** marketplace.zoom.us → Server-to-Server OAuth app, scope `meeting:write:meeting:admin` (hoặc `meeting:write:admin`) → điền `ZOOM_ACCOUNT_ID/CLIENT_ID/CLIENT_SECRET`.
  Muốn **tự lấy điểm danh**: thêm scope `report:read:admin` (granular: `report:read:list_meeting_participants:admin`) — báo cáo tham dự cần tài khoản Zoom Pro trở lên; học viên phải đăng nhập Zoom bằng email trùng email trong LMS.

**Microsoft Teams:** App registration có quyền ứng dụng `OnlineMeetings.ReadWrite.All` (admin consent) + PowerShell `New-CsApplicationAccessPolicy` cấp cho tài khoản tổ chức họp → điền `TEAMS_*` (`TEAMS_ORGANIZER_USER_ID` = Object ID hoặc UPN).
  Muốn **tự lấy điểm danh**: thêm quyền ứng dụng `OnlineMeetingArtifact.Read.All` (admin consent). Teams chỉ có báo cáo khi buổi họp bật "Báo cáo tham dự" (mặc định bật).
**Webhook:** Mặc định không gửi tới địa chỉ mạng nội bộ (10.x, 172.16–31.x, 192.168.x, 127.0.0.1, tên dịch vụ Docker...) để chống SSRF — kiểm tra IP thật sau khi phân giải tên miền. ERP nhận webhook nằm trong mạng LAN (triển khai tại chỗ): đặt `WEBHOOK_ALLOW_PRIVATE_NETWORK=true` trong `.env`. Hệ thống → Webhook → thêm địa chỉ nhận (URL), chọn sự kiện (không chọn = tất cả: `user.created`, `course.completed`, `path.completed`, `exam.passed`, `certificate.issued`). Mỗi lần gửi POST JSON `{id,type,tenantId,occurredAt,data}` kèm header `X-Lms-Event`, `X-Lms-Delivery`, `X-Lms-Timestamp`, `X-Lms-Signature: sha256=HMAC_SHA256(khoá, timestamp + "." + nội dung)`. Bên nhận trả 2xx là thành công; lỗi thì thử lại sau 1 phút, 5 phút, 30 phút, 2 giờ, 12 giờ (tối đa 6 lần) rồi đánh dấu thất bại; sau 20 lần thất bại liên tiếp địa chỉ tự tắt. Khoá ký chỉ hiện một lần khi tạo hoặc đổi. Không chấp nhận địa chỉ metadata đám mây (169.254.x.x).

## 5. REST API (app mobile, tích hợp)

```http
POST /api/v1/auth/token        {"tenant":"demo","email":"an@demo.vn","password":"Demo@2026","code":"123456"}   (code: chỉ khi bật 2FA; thiếu → 401 twoFactorRequired)
→ {"tokenType":"Bearer","accessToken":"...","expiresIn":3600,"refreshToken":"..."}
POST /api/v1/auth/refresh      {"refreshToken":"..."}
GET  /api/v1/me | /me/courses | /me/paths | /me/transcript | /me/certificates | /me/sessions
GET  /api/v1/catalog?q=&categoryId=&page=      GET /api/v1/courses/{id}      POST /api/v1/courses/{id}/enroll
GET  /api/v1/courses/{courseId}/lessons/{lessonId}
POST /api/v1/lessons/{id}/video-progress | /complete | /time
GET  /api/v1/exams/{id}        POST /api/v1/exams/{id}/attempts
GET  /api/v1/attempts/{id}     PUT /api/v1/attempts/{id}/answers/{questionId}     POST /api/v1/attempts/{id}/submit
GET  /api/v1/notifications     POST /api/v1/notifications/read     GET /api/v1/leaderboard
POST /api/v1/me/devices {"token","platform","name"}   DELETE /api/v1/me/devices?token=   POST /api/v1/me/devices/test   (push FCM)
POST /api/v1/admin/users/import         (text/csv, quyền users.manage)
GET  /api/v1/admin/reports/compliance?format=csv|xlsx   (quyền reports.view)
GET  /api/v1/admin/certificates?employeeCode=&email=&expiringInDays=60&includeRevoked=false   (quyền reports.view; chứng chỉ theo nhân viên hoặc sắp/đã hết hạn, cho HRM)
GET/POST /api/v1/me/training-requests   DELETE /me/training-requests/{id}   GET /me/training-requests/pending   POST /me/training-requests/{id}/decision {"approve","note","planId","approvedCost"}
GET /api/v1/me/sessions/open   POST|DELETE /me/sessions/{id}/register   POST /me/sessions/{id}/checkin {"code"}   POST /me/sessions/{id}/rating {"rating","instructorRating","feedback"}
```
Ngôn ngữ (app mobile): gửi `Accept-Language: en` (hoặc `vi`, mặc định tiếng Việt) → thông báo lỗi, danh sách thông báo, lý do gợi ý khoá học trả theo ngôn ngữ đó; `GET /me` trả thêm `language`. `PUT /api/v1/me/language {"language":"en"}` lưu ngôn ngữ ưa thích (email, push, chứng chỉ PDF).

Gửi `Authorization: Bearer <accessToken>`. Chi tiết: `/openapi/v1.json`, `docs/ARCHITECTURE.md`.

> Nội dung bài đọc (`body`) và mô tả khoá học (`description`) là **HTML đã lọc an toàn** (soạn bằng trình soạn thảo); dữ liệu cũ dạng văn bản thuần vẫn có thể xuất hiện — app hiển thị bằng WebView/HTML renderer, coi chuỗi không có thẻ HTML là văn bản thuần. `GET /courses/{id}` có thêm `pathLock` (lý do khoá theo lộ trình tuần tự, null = được học).

## 6. Kiểm thử thủ công (sau khi build thật)

1. `admin@demo.vn`: Khoá học → mở AT-01 → xem chương/bài; tạo khoá mới, thêm bài video/tài liệu, xuất bản.
2. Giao đào tạo → mở "An toàn thông tin bắt buộc 2026" → thấy danh sách nhân viên, trạng thái.
3. Đăng nhập `an@demo.vn` → Tổng quan thấy khoá được giao + hạn → học bài đọc, xem video ≥ 80% → làm bài thi → đạt → khoá hoàn thành → Học tập của tôi/Chứng chỉ → tải PDF → mở link Tra cứu.
4. Mailpit (8025): thấy email "Bạn được giao đào tạo mới", "Bạn đã nhận chứng chỉ mới".
5. `truongphong.it@demo.vn` → Báo cáo → Nhân viên của tôi.
6. `admin@demo.vn` → Báo cáo tuân thủ → lọc phòng ban → Xuất CSV.
7. Tải một gói SCORM mẫu (VD từ scorm.com/scorm-explained/technical-scorm/golf-examples) → Gói SCORM/xAPI → tạo bài loại SCORM → học viên học hết → bài tự hoàn thành.
8. `admin@lms.local` (mã `system`) → Doanh nghiệp (nền tảng) → tạo doanh nghiệp mới → đăng nhập bằng mã mới, dữ liệu trống và tách biệt.
9. Đăng nhập → *Quên mật khẩu?* → nhập email → Mailpit có link đặt lại (30 phút, dùng một lần).
10. `hr@demo.vn` → *Tài khoản → Xác thực 2 lớp* → quét QR bằng Authenticator → lưu mã dự phòng → đăng xuất, đăng nhập lại phải nhập mã. `admin@demo.vn` → Người dùng → *Tắt 2FA* nếu mất điện thoại.
11. `admin@demo.vn` → *Cấu hình* (tải logo) · *Mẫu email* (sửa + gửi thử) · *Chứng chỉ đã cấp* (thu hồi → mở `/Verify`) · *Tuân thủ theo kỳ* → Xuất Excel/PDF.
12. `hr@demo.vn` → *Kế hoạch & ngân sách* → lập kế hoạch, thêm hạng mục (gắn đợt giao), *Gửi duyệt* → `admin@demo.vn` duyệt → `hr` ghi chi phí → xem biểu đồ theo quý, xuất PDF.
13. `admin@demo.vn` → *Đánh giá sau đào tạo* → *Tạo mẫu phiếu chuẩn* → mở một khoá học → chọn phiếu cấp 1/cấp 3 → học viên hoàn thành khoá sẽ thấy *Đánh giá khoá học* (trang khoá học, *Phiếu đánh giá*) → xem báo cáo 4 cấp.
14. `admin@demo.vn` → *Đề thi* → sửa đề → bật *Giám sát khi thi* (toàn màn hình, camera, tự nộp sau 2 lần) → học viên vào thi: tick đồng ý, bấm *Vào làm bài* (cấp quyền camera) → thử chuyển tab → xem *Kết quả thi → biểu tượng khiên*.
15. `admin@demo.vn` → Khoá học → bài *Video* → tải một file MP4 lớn (thanh tiến trình, thử ngắt mạng giữa chừng) → trạng thái HLS chuyển *Chờ → Đang chuyển mã → Đã chuyển HLS* → học viên mở bài, video phát bằng HLS.
16. `admin@demo.vn` → bài *Tài liệu* → tải một file .docx/.pptx/.xlsx → trạng thái *Chờ → Đang chuyển đổi → Sẵn sàng (PDF)* → học viên mở bài thấy tài liệu hiển thị ngay.
17. `admin@demo.vn` → *Lớp học trực tuyến* → mở lớp Zoom/Teams đã kết thúc → *Lấy điểm danh* (cần cấu hình Zoom/Teams thật) → xem số có mặt/chưa đủ/không khớp email.

### Kiểm thử giao diện tự động (Playwright)

Bộ kịch bản ở `tests/e2e/specs` chạy bằng trình duyệt thật trên ứng dụng đang chạy (docker compose, dữ liệu demo): đăng nhập/sai mật khẩu/đăng xuất; đi qua mọi trang liên kết được với vai trò quản trị, học viên, trưởng phòng (không trang nào lỗi máy chủ); học viên học và hoàn thành bài; tạo/xoá nhóm; tải báo cáo tuân thủ CSV/Excel; xuất dữ liệu chạy nền rồi tải về; đổi VI ↔ EN; quản trị nền tảng (khi có `PLATFORM_ADMIN_PASSWORD`). CI (GitHub Actions, job `e2e`) tự chạy sau unit/integration test, lỗi thì lưu ảnh chụp + trace (artifact `playwright-report`).

```bash
sh scripts/e2e.sh                          # chạy tất cả (cần Docker, app đang chạy)
sh scripts/e2e.sh specs/auth.spec.js       # chạy một file
PLATFORM_ADMIN_PASSWORD='...' sh scripts/e2e.sh   # thêm kịch bản quản trị nền tảng
```

Kịch bản chạy trên dữ liệu demo của máy (có thể đánh dấu hoàn thành vài bài, tạo lần xuất dữ liệu). Báo cáo HTML: `tests/e2e/playwright-report/index.html`. Thêm kịch bản mới: tạo file `tests/e2e/specs/*.spec.js`, đăng nhập bằng `login(page, email)` trong `tests/e2e/helpers.js` (dùng lại phiên vì đăng nhập bị giới hạn 10 lần/phút mỗi IP).


### Quét lỗ hổng bảo mật (CI)

Job `security` chạy mỗi lần đẩy code và **mỗi thứ Hai** (lỗ hổng mới công bố kể cả khi không sửa code), báo lỗi khi có lỗ hổng mức cao/nghiêm trọng: gói NuGet (`dotnet list package --vulnerable`), gói npm của kiểm thử giao diện (`npm audit`), thư viện JS chép sẵn trong `wwwroot/lib` (Retire.js), bí mật lộ trong mã nguồn và image Docker (Trivy). Dependabot (`.github/dependabot.yml`) tự mở pull request nâng phiên bản NuGet, npm, image Docker, GitHub Actions mỗi tuần — CI chạy đủ test trên PR trước khi gộp. Thư viện JS trong `wwwroot/lib` chép tay nên Dependabot không nâng được: khi Retire.js báo lỗi, tải bản mới thay vào thư mục đó.

### Khả năng truy cập (WCAG 2.1 AA)

Kịch bản `tests/e2e/specs/a11y.spec.js` quét bằng axe các trang chính (đăng nhập, học viên, quản trị, báo cáo) và báo lỗi khi có vi phạm mức nặng/nghiêm trọng. Quy ước khi viết trang mới: màu chữ dùng biến `--lms-muted` (chữ phụ) thay vì xám nhạt tự chọn; nhãn `<label class="form-label">` đặt ngay trước ô nhập (đoạn JS trong `site.js` tự gắn nhãn, đặt tên cho hộp lọc không nhãn theo lựa chọn đầu tiên, nút chỉ có biểu tượng theo biểu tượng — biểu tượng mới thì thêm vào `ICON_NAMES`, hoặc ghi `title="..."` trên nút); link dùng màu chủ đạo doanh nghiệp. Màu chủ đạo doanh nghiệp tự chọn quá nhạt có thể làm link khó đọc — nên chọn màu đậm.


## 7. Đưa lên Internet (HTTPS)

Service `proxy` (Caddy) đứng trước ứng dụng, **tự xin và gia hạn chứng chỉ Let's Encrypt**, chuyển HTTP → HTTPS, bật HSTS, nén. Chỉ chạy khi bật profile `proxy`, nên môi trường phát triển không bị ảnh hưởng.

1. Máy chủ có IP công khai, mở cổng **80 và 443**; trỏ DNS (bản ghi A) của tên miền, VD `lms.congty.vn`, về IP máy chủ.
2. Trong `.env`:
   ```
   LMS_DOMAIN=lms.congty.vn
   ACME_EMAIL=it@congty.vn            # Let's Encrypt gửi cảnh báo hết hạn chứng chỉ
   APP_BASE_URL=https://lms.congty.vn # link trong email, SSO, mã QR chứng chỉ
   ASPNETCORE_ENVIRONMENT=Production
   ```
   Doanh nghiệp có tên miền riêng (khai báo ở *Doanh nghiệp (nền tảng)*): thêm vào `LMS_DOMAIN`, cách nhau dấu phẩy: `LMS_DOMAIN=lms.congty.vn, hoc.khachhang.vn`.
3. `docker compose --profile proxy up -d` → mở `https://lms.congty.vn`. Xem nhật ký: `docker compose logs proxy`.

Cổng 8090 của ứng dụng vẫn chỉ mở trên `127.0.0.1` (không truy cập được từ ngoài); mọi truy cập đi qua Caddy. SSO: đổi Redirect URI ở Microsoft/Google sang `https://<tên miền>/signin-microsoft` (`/signin-google`). Cấu hình Caddy: `deploy/Caddyfile`.

## 8. Sao lưu & khôi phục

Service `backup` trong docker-compose tự chạy `pg_dump` khi khởi động và sau đó **mỗi 24 giờ**, lưu vào thư mục `backups/` của dự án (đã nằm trong `.gitignore`), tự xoá bản cũ hơn 14 ngày. Xem nhật ký: `docker compose logs backup`.

**Tự kiểm tra khôi phục**: sau lần sao lưu đầu tiên và sau đó mỗi 7 ngày, container khôi phục bản vừa tạo vào database tạm `lms_verify` (cùng máy chủ PostgreSQL, cần dung lượng trống ~ bằng database), so số dòng các bảng chính (doanh nghiệp, người dùng, khoá học, ghi danh, tiến độ, lượt thi, chứng chỉ, nhật ký) với database thật rồi xoá database tạm. Kết quả sao lưu và kiểm tra hiện ở *Theo dõi hệ thống* (quản trị nền tảng); sao lưu lỗi, ngừng quá 2 chu kỳ, hoặc khôi phục thử thất bại → chuông + email cho quản trị nền tảng và email vận hành (`ALERT_EMAIL`), tối đa 6 giờ một lần.

**Xuất dữ liệu một doanh nghiệp** (khác sao lưu toàn hệ thống): quản trị doanh nghiệp vào *Hệ thống → Xuất dữ liệu* (quyền cấu hình hệ thống) bấm *Tạo file xuất dữ liệu*; job nền tạo file (lưu ở `exports/` trong kho file, ngoài thư mục của doanh nghiệp), báo chuông + email khi xong, tải trong 24 giờ rồi file tự xoá. File zip gồm mỗi bảng một file CSV (người dùng, khoá học, ghi danh, tiến độ, kết quả thi, chứng chỉ, đợt giao, nhật ký kiểm toán...), README.txt giải thích cách đọc; tuỳ chọn kèm mọi file đã tải lên. Quản trị nền tảng xuất được từng doanh nghiệp ở trang *Doanh nghiệp* (nút tải, chỉ CSV). Không xuất mật khẩu băm, mã bí mật 2 lớp, khoá ký webhook, mã SCIM. Mỗi lần xuất ghi nhật ký kiểm toán (hành động "Xuất dữ liệu").

**Thời hạn lưu nhật ký thao tác** (*Cấu hình → Lưu nhật ký thao tác (năm)*, mặc định 5 năm, `0` = giữ vĩnh viễn): mỗi ngày job nền nén các dòng nhật ký cũ hơn hạn thành file `.csv.gz` (thư mục `audit-archive` của doanh nghiệp trong kho file — có trong file xuất dữ liệu kèm file) rồi mới xoá khỏi database. Tải file ở cuối trang *Nhật ký thao tác*.

**Ẩn danh hoá nhân viên nghỉ việc** (Nghị định 13/2023): ở trang sửa người dùng đã *Ngưng hoạt động* bấm *Ẩn danh hoá* (quyền quản lý người dùng), hoặc bật tự động ở *Cấu hình → Tự ẩn danh hoá nhân viên nghỉ việc sau (tháng)* (job nền chạy, tính từ lúc ngưng hoạt động). Hệ thống thay họ tên ("Người dùng đã ẩn danh …"), email; xoá điện thoại, mã nhân viên, liên kết SSO/SCIM, mật khẩu, 2FA, ghi chú bài học, thông báo, email chờ gửi, thiết bị nhận thông báo, ảnh giám sát thi; thay tên trên chứng chỉ, hồ sơ giảng viên nội bộ và statement xAPI; xoá chi tiết thay đổi trong nhật ký kiểm toán của tài khoản. Giữ phòng ban, chức danh, ghi danh, tiến độ, lượt thi, điểm, chứng chỉ (mã tra cứu vẫn hợp lệ) để báo cáo. Không hoàn tác, tài khoản không sửa/kích hoạt lại được. Tên cũ trong thông báo của người khác (VD quản lý được báo "… chưa hoàn thành") được thay bằng tên ẩn danh, email đã gửi có nhắc tên/email cũ bị xoá, tên học viên trong dữ liệu gói SCORM bị xoá, chi tiết nhật ký kiểm toán của bản ghi khác có chứa tên/email cũ bị xoá (chỉ tìm tên/email từ 6 ký tự).

**Chuyển một doanh nghiệp sang máy chủ khác** (lệnh vận hành, chạy trong container `web`, cần quyền superuser PostgreSQL ở máy đích — tài khoản `lms` mặc định của docker-compose có quyền này):

```bash
# Máy cũ: xuất (thêm --files để kèm file bài giảng)
docker compose exec web dotnet Lms.Web.dll tenant-export <mã-doanh-nghiệp> /data/files/xuat.zip --files
# Chép file sang máy mới (VD docker compose cp / scp), rồi nhập; đặt mật khẩu cho một quản trị (không ghi log):
docker compose exec -e LMS_IMPORT_ADMIN_EMAIL=admin@congty.vn -e LMS_IMPORT_ADMIN_PASSWORD='mật-khẩu-tạm-dài' web dotnet Lms.Web.dll tenant-import /data/files/xuat.zip
```

Nhập giữ nguyên Id, một giao dịch (lỗi thì không nhập gì), từ chối nếu máy đích đã có doanh nghiệp cùng mã/Id. File xuất không chứa mật khẩu: quản trị đặt ở trên phải đổi mật khẩu khi đăng nhập, người khác dùng SSO hoặc "Quên mật khẩu"; 2FA tắt, khoá ký webhook sinh lại, token SCIM cần tạo lại; email/webhook đang chờ của máy cũ không gửi lại. Đo thử: 10.000 người dùng, 165.000 dòng — xuất 4 giây, nhập 9 giây. Xoá file zip sau khi nhập xong (chứa dữ liệu cá nhân).

| Biến trong `.env` | Mặc định | Ý nghĩa |
|---|---|---|
| `BACKUP_INTERVAL_HOURS` | 24 | Chu kỳ sao lưu (giờ) |
| `BACKUP_KEEP_DAYS` | 14 | Giữ bản sao lưu trong bao nhiêu ngày |
| `BACKUP_FILES` | false | `true` = nén thêm file bài giảng (video, tài liệu, SCORM) thành `files-*.tar.gz` — có thể rất lớn |
| `BACKUP_VERIFY_DAYS` | 7 | Kiểm tra khôi phục bản sao lưu mỗi N ngày (`0` = tắt) |
| `BACKUP_DIR` | ./backups | Thư mục lưu trên máy (nên trỏ sang ổ khác / thư mục đồng bộ OneDrive, NAS) |

**Sao lưu ngay** (ngoài lịch): `docker compose restart backup`.

**Khôi phục** (ghi đè dữ liệu hiện tại — chỉ làm khi chắc chắn, nên sao lưu bản hiện tại trước):

```bash
docker compose stop web backup
docker cp backups/lms-20261211-124937.dump lms-db:/tmp/restore.dump      # chạy được cả PowerShell lẫn bash
docker exec lms-db pg_restore -U lms -d lms --clean --if-exists --no-owner /tmp/restore.dump
docker exec lms-db rm /tmp/restore.dump
docker compose up -d
```

Thử bản sao lưu có dùng được không (không ảnh hưởng dữ liệu thật): `docker exec lms-db createdb -U lms lms_test` → `docker cp` như trên → `docker exec lms-db pg_restore -U lms -d lms_test --no-owner /tmp/restore.dump` → kiểm tra → `docker exec lms-db dropdb -U lms lms_test`.

> Bản sao lưu chứa dữ liệu nhân sự: lưu ở nơi an toàn, không đưa lên Git/kho công khai. Nên chép định kỳ ra máy/ổ khác (quy tắc 3-2-1).
### Thêm/sửa bản dịch tiếng Anh

Từ điển ở `src/Lms.Web/Resources/SharedResource.en.resx`: **khoá = câu tiếng Việt gốc, giá trị = tiếng Anh**. Khi chọn English, HTML trang được dịch nếu một đoạn chữ khớp *nguyên văn* một khoá (dữ liệu người dùng như tên khoá học không bao giờ bị dịch). Câu xen chữ tĩnh và số/ngày dùng chỗ trống: `Hạn: {0}` → `Due: {0}` (`{0}` chỉ khớp số/ngày; `{s0}` khớp chữ bất kỳ, chỉ dùng khi phần chữ tĩnh đủ riêng biệt). Khoá chỉ khác hoa/thường chữ đầu dùng chung một mục. Mã C# có thể gọi `Loc.T("câu tiếng Việt")`.

- **Câu hỏi xác nhận** (xoá, huỷ...): viết `data-confirm="Xoá ...?"` trên `<form>` hoặc nút gửi — không viết `onsubmit="return confirm('...')"` (chữ trong JS không được dịch; test sẽ báo).
- **Thông báo/email mới** (`NotifyAsync`): câu có dữ liệu xen kẽ cần mục mẫu trong resx, VD `Lớp "{s0}" đã bị huỷ.` → `Session "{s0}" has been cancelled.` — chuông, push và email tiếng Anh dùng chung mục này.
- **Chữ do JavaScript tạo**: gọi `lms.t('câu tiếng Việt', thamSố...)` (chỗ trống `{0}`, `{1}`), thêm câu vào `src/Lms.Web/Infrastructure/JsStrings.cs` và resx. Test `JsStringsTests` báo câu còn thiếu.


### Tài khoản quản trị nền tảng để thử (chỉ môi trường Development)

Không cần mật khẩu thật trong `.env`: tạo tài khoản thử `qa-platform@lms.local` (mã doanh nghiệp `system`), mật khẩu do bạn đặt qua biến môi trường (không ghi log):

```bash
docker compose exec -e LMS_TEST_ADMIN_PASSWORD='mật-khẩu-ít-nhất-12-ký-tự' web dotnet Lms.Web.dll test-admin create
docker compose exec web dotnet Lms.Web.dll test-admin remove   # thử xong: ngưng hoạt động, đổi mật khẩu ngẫu nhiên
```

Lệnh từ chối chạy khi `ASPNETCORE_ENVIRONMENT` khác `Development`.

### Dữ liệu kiểm thử tải (chỉ môi trường Development)

Tạo doanh nghiệp `loadtest` (10.000 người dùng, 50 phòng ban, 10 khoá học, 100.000 lượt ghi danh, một đợt giao cho cả 10.000 người, một đề thi 2.000 lượt làm) để thử trang báo cáo/quản trị với dữ liệu lớn. Mật khẩu chung cho mọi tài khoản đặt qua biến môi trường; tài khoản quản trị `admin@loadtest.vn`:

```bash
docker compose exec -e LMS_TEST_ADMIN_PASSWORD='mật-khẩu-ít-nhất-12-ký-tự' web dotnet Lms.Web.dll load-data create   # ~10 giây
docker compose exec web dotnet Lms.Web.dll load-data remove   # xoá toàn bộ dữ liệu doanh nghiệp loadtest
```

Kết quả đo (máy phát triển): đa số trang < 30 ms; tổng quan ~0,3–0,5 giây; báo cáo tuân thủ ~0,3 giây, Excel 0,4 giây, PDF ~0,9 giây. Doanh nghiệp trên 300 người: ô chọn người ở đợt giao và nhóm chuyển sang nhập danh sách email; trang chi tiết đợt giao, lượt làm bài thi, thành viên nhóm có tìm kiếm và chia trang 100 dòng. Job nền ghi log thời gian từng bước (cảnh báo khi > 5 giây). Email thông báo đi qua **hàng đợi** (bảng `engagement.email_messages`): job nền và thao tác người dùng chỉ ghi email vào hàng đợi, worker gửi song song `SMTP_PARALLELISM` email (mặc định 4), lỗi thì tự gửi lại sau 1, 5, 15, 60, 180 phút; hết 6 lần thì hiện ở trang *Sự kiện lỗi* để gửi lại bằng tay (VD sau khi sửa cấu hình SMTP). Máy chủ email không kết nối được: sau 3 lần lỗi tạm ngừng gửi 2 phút; mỗi email chờ tối đa `Email__TimeoutSeconds` (mặc định 15 giây). Email quên mật khẩu và gửi thử mẫu vẫn gửi ngay.

**Kiểm thử tải đồng thời (k6)** — giả lập nhiều người cùng lúc qua API (`tests/load`): `exam-rush` (300 người cùng vào thi: đăng nhập, bắt đầu, trả lời 10 câu, nộp, xem kết quả) và `browse` (200 người cùng mở khoá học, học bài). Cách chạy ở đầu `scripts/loadtest.sh` (cần `load-data create` và tạm đặt `LOGIN_RATE_LIMIT_PER_MINUTE` cao vì mọi người dùng ảo cùng một IP; xong nhớ trả về mặc định 10). Phát hiện và đã sửa: pool kết nối mặc định 100 = đúng giới hạn của PostgreSQL nên khi đông người bị "too many clients" (95% request 4,8 giây, 0,2% lỗi) → giới hạn pool 50 (`DB_MAX_POOL_SIZE`), cùng máy đo được 95% request 0,6–1,5 giây, lỗi 0,03–0,1%; bỏ ghi nhật ký từng câu trả lời và lần đăng nhập cuối (trước: ~57.000 dòng nhật ký mỗi 10 phút thi); lỗi nghiệp vụ không còn bị ghi log như lỗi máy chủ. Số đo trên máy phát triển dùng chung chỉ để so sánh — đo lại trên máy chủ thật trước khi tổ chức kỳ thi lớn. Kịch bản `reports` (30 cán bộ cùng mở báo cáo tuân thủ toàn doanh nghiệp 10.000 người): trước 95% request 43 giây → báo cáo tuân thủ và bảng điều khiển **lưu tạm 2 phút, gộp yêu cầu trùng** (nhiều người cùng mở chỉ tính một lần), còn 0,1 giây; trang hiện "Số liệu lúc …" và nút *Làm mới* (API: `?refresh=true`). Job nền (báo cáo định kỳ, tự dựng) vẫn tính số mới.

### Log và giám sát

- Mặc định web ghi log ra console (`docker compose logs web`), mỗi request một dòng kèm thời gian xử lý. Không ghi query string, email hay nội dung request.
- Log JSON cho hệ thống thu log: đặt `LOG_FORMAT=json` trong `.env`.
- Xem log, trace, metric trên giao diện: đặt `OTEL_ENDPOINT=http://monitor:18889` trong `.env` rồi `docker compose --profile monitor up -d`, mở http://127.0.0.1:18888. Bảng này không có mật khẩu nên chỉ mở cho chính máy chủ (127.0.0.1); không đưa ra mạng ngoài.
- Dùng hệ thống giám sát khác (Grafana, Datadog...): trỏ `OTEL_ENDPOINT` tới địa chỉ OTLP (gRPC) của hệ thống đó.
- **Cảnh báo tự động**: người có quyền *Cấu hình hệ thống* nhận *Cảnh báo hệ thống* (chuông + email, tối đa 3 giờ một lần) khi có sự kiện hết lượt chạy lại, sự kiện kẹt quá 1 giờ, webhook tự tắt, gửi email lỗi hoặc job nền lỗi. Chi tiết ở *Hệ thống → Sự kiện lỗi*. Muốn đội vận hành nhận thêm qua email: đặt `ALERT_EMAIL=...` trong `.env`. Khi SMTP hỏng thì email cảnh báo cũng không đi được, chỉ còn chuông.

## 9. Xử lý sự cố

| Hiện tượng | Cách xử lý |
|---|---|
| Image Docker quá nặng | Image gồm ffmpeg (video HLS) + LibreOffice (xem trực tiếp Office) nên khoảng 1,5 GB. Muốn nhẹ hơn: đặt `INSTALL_FFMPEG=false` và/hoặc `INSTALL_LIBREOFFICE=false` trong `.env` rồi `docker compose build --no-cache web`; ứng dụng tự nhận biết và tắt tính năng tương ứng |
| Tài liệu Office báo lỗi chuyển đổi | Mở bài giảng → *Chuyển đổi lại*. File có mật khẩu/hỏng không chuyển được (vẫn tải về được). Lưu ý: tài liệu Office do người có quyền Khoá học tải lên được mở bằng LibreOffice trong container web (macro không chạy); chỉ cấp quyền tải tài liệu cho người tin cậy |
| `lms-web` tự tắt | `docker compose logs web --tail 80` |
| Báo thiếu `POSTGRES_PASSWORD` | Chưa tạo file `.env` từ `.env.example` |
| Cổng 8090 đã dùng | Trong `.env` đặt `WEB_PORT=8091` và `APP_BASE_URL=http://127.0.0.1:8091`, rồi `docker compose up -d` |
| Cổng 5432 đã dùng | Đổi phần trước dấu `:` của dịch vụ `db` trong `docker-compose.yml` (VD `127.0.0.1:5433:5432`) |
| Không đăng nhập được, báo sai mã doanh nghiệp | Nhập `demo` (chữ thường) |
| Chứng chỉ PDF lỗi font | Docker đã cài DejaVu; chạy Windows không Docker dùng Arial; hoặc cấu hình `Certificates:FontRegular/FontBold` |
| Sau khi thêm migration báo bảng đã tồn tại | Database cũ tạo bằng EnsureCreated → xoá volume `lms_pgdata` một lần (mất dữ liệu demo) |

## 10. Tài liệu

- `CLAUDE.md` — quy tắc cho Claude Code
- `docs/ARCHITECTURE.md` — kiến trúc, module, luồng sự kiện, bảo mật, multi-tenant
- `docs/ROADMAP.md` — trạng thái tính năng và việc tiếp theo
- `docs/HISTORY.md` — lịch sử xây dựng
