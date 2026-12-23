namespace Lms.SharedKernel.Security;

/// <summary>Một loại email hệ thống có thể tuỳ biến mẫu. Placeholders: biến riêng của loại này (ngoài các biến chung).</summary>
public sealed record EmailKind(string Code, string Group, string Name, IReadOnlyList<(string Key, string Description)> Placeholders);

/// <summary>
/// Danh mục email hệ thống doanh nghiệp được sửa mẫu (Cấu hình → Mẫu email). Mẫu lưu ở TenantSettings:
/// email.{code}.subject / email.{code}.body; để trống = dùng nội dung mặc định ({{TieuDe}} / {{NoiDung}}).
/// </summary>
public static class EmailKinds
{
    public const string General = "general";
    public const string TrainingAssigned = "training.assigned";
    public const string TrainingDueSoon = "training.due_soon";
    public const string TrainingOverdue = "training.overdue";
    public const string TrainingManagerOverdue = "training.manager_overdue";
    public const string TrainingRetraining = "training.retraining";
    public const string SessionUpcoming = "session.upcoming";
    public const string CertificateIssued = "certificate.issued";
    public const string CertificateRevoked = "certificate.revoked";
    public const string TrainingRequestSubmitted = "training.request_submitted";
    public const string TrainingRequestDecided = "training.request_decided";
    public const string CertificateExpiring = "certificate.expiring";
    public const string CertificateManagerExpiring = "certificate.manager_expiring";
    public const string ExamGraded = "exam.graded";
    public const string PasswordReset = "account.password_reset";

    public const string LayoutGreeting = "email.layout.greeting";
    public const string LayoutFooter = "email.layout.footer";
    public static string SubjectKey(string code) => $"email.{code}.subject";
    public static string BodyKey(string code) => $"email.{code}.body";
    /// <summary>Khoá bản tiếng Anh của một mẫu (gửi cho người chọn ngôn ngữ English); trống = dịch bản tiếng Việt mặc định theo từ điển.</summary>
    public static string En(string key) => key + ".en";

    /// <summary>Biến dùng được ở mọi mẫu.</summary>
    public static readonly IReadOnlyList<(string Key, string Description)> Common =
    [
        ("HoTen", "Họ tên người nhận"),
        ("DoanhNghiep", "Tên doanh nghiệp"),
        ("TieuDe", "Tiêu đề mặc định của hệ thống"),
        ("NoiDung", "Nội dung mặc định của hệ thống"),
        ("DuongDan", "Đường dẫn mở trên hệ thống (nút bấm vẫn được thêm tự động)"),
    ];

    public static readonly IReadOnlyList<EmailKind> All =
    [
        new(TrainingAssigned, "Đào tạo", "Được giao đào tạo mới", [("DotGiao", "Tên đợt giao"), ("BatBuoc", "\"bắt buộc\" hoặc \"tự chọn\""), ("Han", "Hạn hoàn thành (dd/MM/yyyy, trống nếu không có)")]),
        new(TrainingDueSoon, "Đào tạo", "Nhắc sắp đến hạn", [("DotGiao", "Tên đợt giao"), ("Han", "Hạn hoàn thành")]),
        new(TrainingOverdue, "Đào tạo", "Nhắc đã quá hạn", [("DotGiao", "Tên đợt giao"), ("Han", "Hạn hoàn thành")]),
        new(TrainingManagerOverdue, "Đào tạo", "Báo quản lý: nhân viên quá hạn", [("NhanVien", "Họ tên nhân viên quá hạn"), ("DotGiao", "Tên đợt giao"), ("Han", "Hạn hoàn thành")]),
        new(TrainingRetraining, "Đào tạo", "Đến kỳ đào tạo lại", [("DotGiao", "Tên đợt giao"), ("Han", "Hạn của chu kỳ mới")]),
        new(SessionUpcoming, "Đào tạo", "Lớp trực tuyến sắp diễn ra", [("LopHoc", "Tên lớp"), ("ThoiGian", "Giờ bắt đầu (HH:mm dd/MM/yyyy)")]),
        new(CertificateIssued, "Chứng chỉ & thi", "Nhận chứng chỉ mới", [("ChungChi", "Tên chứng chỉ"), ("MaChungChi", "Mã chứng chỉ")]),
        new(CertificateRevoked, "Chứng chỉ & thi", "Chứng chỉ bị thu hồi", [("ChungChi", "Tên chứng chỉ"), ("MaChungChi", "Mã chứng chỉ"), ("LyDo", "Lý do thu hồi")]),
        new(TrainingRequestSubmitted, "Đào tạo", "Có đề xuất đào tạo chờ duyệt", [("NhanVien", "Họ tên người đề xuất"), ("DeXuat", "Tên chương trình đề xuất"), ("ChiPhi", "Chi phí dự kiến")]),
        new(TrainingRequestDecided, "Đào tạo", "Đề xuất đào tạo đã được xử lý", [("DeXuat", "Tên chương trình đề xuất"), ("KetQua", "\"được duyệt\" hoặc \"bị từ chối\""), ("GhiChu", "Ghi chú của người duyệt")]),
        new(CertificateExpiring, "Chứng chỉ & thi", "Chứng chỉ sắp hết hạn / đã hết hạn", [("ChungChi", "Tên chứng chỉ"), ("MaChungChi", "Mã chứng chỉ"), ("Han", "Ngày hết hạn (dd/MM/yyyy)")]),
        new(CertificateManagerExpiring, "Chứng chỉ & thi", "Báo quản lý: chứng chỉ của nhân viên sắp hết hạn", [("NhanVien", "Họ tên nhân viên"), ("ChungChi", "Tên chứng chỉ"), ("Han", "Ngày hết hạn (dd/MM/yyyy)")]),
        new(ExamGraded, "Chứng chỉ & thi", "Bài thi tự luận đã chấm", [("BaiThi", "Tên đề thi"), ("KetQua", "Điểm và Đạt/Chưa đạt (trống nếu đề thi ẩn kết quả)")]),
        new(PasswordReset, "Tài khoản", "Đặt lại mật khẩu", [("Email", "Email đăng nhập"), ("ThoiHan", "Thời hạn của link (phút)")]),
    ];

    public static EmailKind? Find(string? code) => All.FirstOrDefault(k => k.Code == code);
}
