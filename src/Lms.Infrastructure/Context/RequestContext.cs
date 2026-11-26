using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;

namespace Lms.Infrastructure.Context;

/// <summary>
/// Ngữ cảnh của một request (hoặc một lượt job nền): tenant + người dùng + quyền.
/// Web điền vào ở middleware sau khi xác thực; job nền chỉ đặt tenant.
/// </summary>
public sealed class RequestContext : ITenantContext, ICurrentUser
{
    private HashSet<string> _permissions = [];

    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? Email { get; private set; }
    public string? FullName { get; private set; }
    public bool IsPlatformAdmin { get; private set; }
    public bool IsAuthenticated => UserId is not null;
    public IReadOnlySet<string> Permissions => _permissions;

    public bool HasPermission(string permission) => _permissions.Contains(permission);

    public void SetTenant(Guid? tenantId) => TenantId = tenantId;

    public void SetUser(UserSecurityContext ctx)
    {
        TenantId = ctx.TenantId;
        UserId = ctx.UserId;
        Email = ctx.Email;
        FullName = ctx.FullName;
        IsPlatformAdmin = ctx.IsPlatformAdmin;
        _permissions = [.. ctx.Permissions];
    }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed class AppUrls(Microsoft.Extensions.Configuration.IConfiguration config) : IAppUrls
{
    public string BaseUrl { get; } = (config["App:BaseUrl"] ?? "http://127.0.0.1:8090").TrimEnd('/');
    public string Absolute(string relativePath) => BaseUrl + "/" + relativePath.TrimStart('/');
}
