using Lms.Modules.Organization.Domain;

namespace Lms.Modules.Organization.Application;

public sealed record UserListItem(Guid Id, string FullName, string Email, string? EmployeeCode, string? Department, string? JobTitle,
    UserStatus Status, DateTime? LastLoginAt, string Roles);

public sealed class UserInput
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? EmployeeCode { get; set; }
    public string? Phone { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? JobTitleId { get; set; }
    public Guid? ManagerId { get; set; }
    public DateOnly? HireDate { get; set; }
    public UserStatus Status { get; set; } = UserStatus.Active;
    public List<Guid> RoleIds { get; set; } = [];
    /// <summary>Chỉ dùng khi tạo mới; để trống thì hệ thống sinh mật khẩu tạm.</summary>
    public string? Password { get; set; }
}

public sealed record UserImportResult(int Created, int Updated, IReadOnlyList<string> Errors);

public sealed record LookupItem(Guid Id, string Name);

/// <summary>Thông tin tối thiểu về nhân sự cho các module khác (tên, phòng ban, quản lý).</summary>
public sealed record UserOrgInfo(Guid Id, string FullName, string Email, Guid? DepartmentId, Guid? JobTitleId, Guid? ManagerId,
    DateOnly? HireDate, bool IsActive, string? DepartmentName, string? EmployeeCode, string? Language = null);

public sealed record UserSecurityContext(Guid UserId, Guid TenantId, string Email, string FullName, bool IsActive, bool IsPlatformAdmin,
    string SecurityStamp, IReadOnlySet<string> Permissions, bool TenantActive, bool TwoFactorRequired = false);

public sealed record DepartmentNode(Guid Id, string Code, string Name, Guid? ParentId, int Depth, int UserCount, bool IsActive, string? ManagerName);
