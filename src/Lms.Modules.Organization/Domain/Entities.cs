using Lms.SharedKernel.Domain;

namespace Lms.Modules.Organization.Domain;

/// <summary>Một doanh nghiệp dùng hệ thống. Không phải ITenantEntity (chính nó là tenant).</summary>
public sealed class Tenant : Entity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>Tên miền riêng, VD: hoc.congty.vn → tự chọn tenant khi đăng nhập.</summary>
    public string? Hostname { get; set; }
    public string TimeZoneId { get; set; } = "Asia/Ho_Chi_Minh";
    public string PrimaryColor { get; set; } = "#0f6cbd";
    public string? LogoKey { get; set; }
    public bool AllowPasswordLogin { get; set; } = true;
    /// <summary>Tự tạo tài khoản khi nhân viên đăng nhập SSO lần đầu.</summary>
    public bool SsoAutoProvision { get; set; }
    /// <summary>Tên miền email được phép SSO, cách nhau dấu phẩy: "congty.vn,congty.com".</summary>
    public string? SsoEmailDomains { get; set; }
    public int? MaxUsers { get; set; }
    /// <summary>Tenant hệ thống chứa tài khoản quản trị nền tảng.</summary>
    public bool IsPlatform { get; set; }

    public IEnumerable<string> EmailDomains =>
        (SsoEmailDomains ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim().ToLowerInvariant());
}

public enum UserStatus { Active = 1, Inactive = 2 }

public sealed class User : TenantEntity
{
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? EmployeeCode { get; set; }
    public string? Phone { get; set; }
    public string? PasswordHash { get; set; }
    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public Guid? JobTitleId { get; set; }
    public JobTitle? JobTitle { get; set; }
    /// <summary>Quản lý trực tiếp (nhận email khi nhân viên quá hạn đào tạo).</summary>
    public Guid? ManagerId { get; set; }
    public DateOnly? HireDate { get; set; }
    private UserStatus _status = UserStatus.Active;
    /// <summary>Trạng thái; chuyển sang Ngưng hoạt động thì ghi DeactivatedAt (mốc tính tự ẩn danh hoá). EF đọc/ghi qua trường _status.</summary>
    public UserStatus Status
    {
        get => _status;
        set
        {
            if (_status != value) DeactivatedAt = value == UserStatus.Inactive ? DateTime.UtcNow : null;
            _status = value;
        }
    }
    /// <summary>Thời điểm chuyển sang Ngưng hoạt động (null với tài khoản ngưng trước khi có cột này: dùng UpdatedAt).</summary>
    public DateTime? DeactivatedAt { get; set; }
    /// <summary>Thời điểm ẩn danh hoá: họ tên, email, điện thoại, mã nhân viên... đã bị thay; tài khoản không sửa/kích hoạt lại được.</summary>
    public DateTime? AnonymizedAt { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public bool MustChangePassword { get; set; }
    [AuditIgnore] public DateTime? LastLoginAt { get; set; }
    public int AccessFailedCount { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public string? ExternalProvider { get; set; }
    public string? ExternalSubject { get; set; }
    /// <summary>externalId do IdP gửi qua SCIM (khoá của IdP để đối chiếu); không dùng đăng nhập.</summary>
    public string? ScimExternalId { get; set; }
    /// <summary>Ngôn ngữ ưa thích ("vi"/"en"; null = tiếng Việt): giao diện khi đăng nhập trên máy mới, email, thông báo đẩy, chứng chỉ PDF.</summary>
    public string? PreferredLanguage { get; set; }
    /// <summary>Xác thực 2 lớp (TOTP) đã bật.</summary>
    public bool TwoFactorEnabled { get; set; }
    /// <summary>Khoá TOTP (Base32) đã mã hoá bằng ISecretProtector. Có giá trị khi đang cài đặt hoặc đã bật.</summary>
    public string? TwoFactorSecret { get; set; }
    /// <summary>Băm SHA-256 các mã dự phòng chưa dùng, cách nhau dấu ;</summary>
    public string? TwoFactorRecoveryCodes { get; set; }
    /// <summary>Bước TOTP đã dùng gần nhất (chống dùng lại cùng mã).</summary>
    public long? TwoFactorLastStep { get; set; }
    /// <summary>Đổi khi đổi mật khẩu/khoá/đổi quyền → các phiên đăng nhập cũ bị đăng xuất.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public List<UserRole> Roles { get; set; } = [];

    public void RotateSecurityStamp() => SecurityStamp = Guid.NewGuid().ToString("N");
}

public sealed class Role : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
}

public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public string Permission { get; set; } = "";
}

public sealed class UserRole
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

public sealed class Department : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? ParentId { get; set; }
    public Guid? ManagerId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public enum UserGroupSource { Manual = 0, Scim = 1, Dynamic = 2 }

/// <summary>Nhóm người dùng tự do (không phải phòng ban): một người thuộc được nhiều nhóm. Dùng làm đối tượng giao đào tạo; đồng bộ được từ SCIM Groups.</summary>
public sealed class UserGroup : TenantEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public UserGroupSource Source { get; set; }
    /// <summary>Ngưng dùng (VD IdP xoá nhóm): không còn là đối tượng giao đào tạo, giữ dữ liệu.</summary>
    public bool IsActive { get; set; } = true;
    // Nhóm động: thành viên = người dùng đang hoạt động thoả MỌI điều kiện đã đặt (điều kiện để trống = không xét)
    public Guid? RuleDepartmentId { get; set; }
    public bool RuleIncludeSubDepartments { get; set; } = true;
    public Guid? RuleJobTitleId { get; set; }
    /// <summary>Vào làm trong N ngày gần đây (theo HireDate).</summary>
    public int? RuleHiredWithinDays { get; set; }
    public DateTime? RefreshedAt { get; set; }
}

public sealed class UserGroupMember : TenantEntity
{
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
}

/// <summary>Nhịp chạy job nền của từng máy chủ (không thuộc doanh nghiệp nào) — trang Theo dõi hệ thống đọc để thấy mọi máy chủ.</summary>
[NotAudited]
public sealed class JobHeartbeatRecord : Entity
{
    public string Name { get; set; } = "";
    public string Machine { get; set; } = "";
    public DateTime? LastStartedAt { get; set; }
    public DateTime? LastFinishedAt { get; set; }
    public long? LastDurationMs { get; set; }
    public int Runs { get; set; }
    public string? LastError { get; set; }
    public DateTime? LastErrorAt { get; set; }
}

/// <summary>
/// Kết quả sao lưu / kiểm tra khôi phục do container backup ghi (scripts/backup.sh, qua psql). Không thuộc doanh nghiệp nào.
/// Kind: "backup" (pg_dump) hoặc "verify" (khôi phục thử vào database tạm, so số dòng).
/// </summary>
[NotAudited]
public sealed class BackupCheck : Entity
{
    public string Kind { get; set; } = "";
    public bool Ok { get; set; }
    public string? File { get; set; }
    public long SizeBytes { get; set; }
    public long DurationMs { get; set; }
    /// <summary>Chu kỳ sao lưu đang cấu hình (giờ) — để biết sao lưu đã ngừng.</summary>
    public int IntervalHours { get; set; }
    /// <summary>Số ngày giữa hai lần kiểm tra khôi phục (0 = tắt).</summary>
    public int VerifyDays { get; set; }
    public string? Message { get; set; }
}

/// <summary>Một lần đăng nhập web (cookie mang mã phiên): xem thiết bị đang đăng nhập, đăng xuất từ xa, tự đăng xuất khi không hoạt động.</summary>
[NotAudited]
public sealed class UserSession : TenantEntity
{
    public Guid UserId { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    /// <summary>Lý do kết thúc: logout, remote (đăng xuất từ xa), admin, idle (không hoạt động).</summary>
    public string? RevokedReason { get; set; }
}

public sealed class JobTitle : TenantEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class TenantSetting : TenantEntity
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}

// ---------- Webhook gửi sự kiện sang hệ thống khác (HRM/ERP/BI) ----------

[NotAudited]
/// <summary>Địa chỉ nhận webhook của doanh nghiệp. Mỗi lần gửi được ký HMAC-SHA256 bằng Secret.</summary>
public sealed class WebhookEndpoint : TenantEntity
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Khoá ký (chỉ hiển thị một lần khi tạo/đổi).</summary>
    public string Secret { get; set; } = "";
    /// <summary>Danh sách mã sự kiện cách nhau dấu phẩy; "*" = tất cả.</summary>
    public string Events { get; set; } = "*";
    public bool IsActive { get; set; } = true;
    public int ConsecutiveFailures { get; set; }
    public string? DisabledReason { get; set; }
}

public enum WebhookDeliveryStatus { Pending = 0, Delivered = 1, Failed = 2 }

[NotAudited]
/// <summary>Một lần gửi sự kiện tới một địa chỉ; có hàng đợi thử lại theo lịch lùi dần.</summary>
public sealed class WebhookDelivery : TenantEntity
{
    public Guid EndpointId { get; set; }
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public WebhookDeliveryStatus Status { get; set; } = WebhookDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
}

public enum FailedEventStatus { Pending = 0, Dead = 1 }

/// <summary>Sự kiện mà một handler xử lý lỗi, chờ job nền chạy lại (chạy lại thành công thì xoá dòng).</summary>
[NotAudited]
public sealed class FailedEvent : TenantEntity
{
    public string EventType { get; set; } = "";
    public string Handler { get; set; } = "";
    public string Payload { get; set; } = "";
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public FailedEventStatus Status { get; set; } = FailedEventStatus.Pending;
}

/// <summary>Sự cố hệ thống (gửi email lỗi, job nền lỗi); cùng loại trong 15 phút gộp một dòng. Job cảnh báo đọc để báo quản trị.</summary>
[NotAudited]
public sealed class SystemIncident : TenantEntity
{
    public string Kind { get; set; } = "";
    public string Message { get; set; } = "";
    public int Count { get; set; } = 1;
    public DateTime LastSeenAt { get; set; }
}

public enum DataExportStatus { Pending = 0, Running = 1, Ready = 2, Failed = 3, Expired = 4 }

/// <summary>Yêu cầu xuất toàn bộ dữ liệu doanh nghiệp: job nền tạo file zip, người yêu cầu tải trong 24 giờ rồi file tự xoá (dòng giữ lại làm lịch sử).</summary>
[NotAudited]
public sealed class DataExport : TenantEntity
{
    public Guid RequestedBy { get; set; }
    public bool IncludeFiles { get; set; }
    public DataExportStatus Status { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    /// <summary>Khoá file trong kho (exports/&lt;doanh nghiệp&gt;/&lt;id&gt;.zip — ngoài thư mục file của doanh nghiệp để lần xuất sau không chứa file xuất cũ).</summary>
    public string? FileKey { get; set; }
    public long SizeBytes { get; set; }
    public int Tables { get; set; }
    public int Files { get; set; }
    public int Downloads { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Outbox: sự kiện được ghi cùng giao dịch với dữ liệu nghiệp vụ, xoá sau khi phát xong. Dòng còn lại lâu nghĩa là ứng dụng đã dừng giữa chừng
/// → job nền phát lại (ít nhất một lần).
/// </summary>
[NotAudited]
public sealed class OutboxMessage : TenantEntity
{
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
}
