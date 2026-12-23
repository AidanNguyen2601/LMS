using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Organization.Persistence;

internal static class Schema { public const string Name = "org"; }

internal sealed class TenantConfig : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("tenants", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Hostname).HasMaxLength(200);
        b.Property(x => x.TimeZoneId).HasMaxLength(64);
        b.Property(x => x.PrimaryColor).HasMaxLength(20);
        b.Property(x => x.SsoEmailDomains).HasMaxLength(500);
        b.Ignore(x => x.EmailDomains);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Hostname).IsUnique();
    }
}

internal sealed class UserConfig : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("users", Schema.Name);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.NormalizedEmail).HasMaxLength(256);
        b.Property(x => x.FullName).HasMaxLength(200);
        b.Property(x => x.EmployeeCode).HasMaxLength(50);
        b.Property(x => x.Phone).HasMaxLength(30);
        b.Property(x => x.PasswordHash).HasMaxLength(500);
        b.Property(x => x.ExternalProvider).HasMaxLength(50);
        b.Property(x => x.ExternalSubject).HasMaxLength(200);
        b.Property(x => x.PreferredLanguage).HasMaxLength(10);
        b.Property(x => x.ScimExternalId).HasMaxLength(200);
        b.Property(x => x.SecurityStamp).HasMaxLength(64);
        b.Property(x => x.TwoFactorSecret).HasMaxLength(1000);
        b.Property(x => x.TwoFactorRecoveryCodes).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.NormalizedEmail }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.EmployeeCode });
        b.HasIndex(x => new { x.ExternalProvider, x.ExternalSubject });
        b.HasIndex(x => new { x.TenantId, x.ScimExternalId });
        b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.JobTitle).WithMany().HasForeignKey(x => x.JobTitleId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RoleConfig : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b)
    {
        b.ToTable("roles", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        b.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class RolePermissionConfig : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b)
    {
        b.ToTable("role_permissions", Schema.Name);
        b.HasKey(x => new { x.RoleId, x.Permission });
        b.Property(x => x.Permission).HasMaxLength(100);
    }
}

internal sealed class UserRoleConfig : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> b)
    {
        b.ToTable("user_roles", Schema.Name);
        b.HasKey(x => new { x.UserId, x.RoleId });
        b.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DepartmentConfig : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> b)
    {
        b.ToTable("departments", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }
}

internal sealed class UserGroupConfig : IEntityTypeConfiguration<UserGroup>
{
    public void Configure(EntityTypeBuilder<UserGroup> b)
    {
        b.ToTable("user_groups", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Name });
    }
}

internal sealed class UserGroupMemberConfig : IEntityTypeConfiguration<UserGroupMember>
{
    public void Configure(EntityTypeBuilder<UserGroupMember> b)
    {
        b.ToTable("user_group_members", Schema.Name);
        b.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasOne<UserGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class JobHeartbeatConfig : IEntityTypeConfiguration<JobHeartbeatRecord>
{
    public void Configure(EntityTypeBuilder<JobHeartbeatRecord> b)
    {
        b.ToTable("job_heartbeats", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Machine).HasMaxLength(200);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.Name, x.Machine }).IsUnique();
    }
}

internal sealed class JobTitleConfig : IEntityTypeConfiguration<JobTitle>
{
    public void Configure(EntityTypeBuilder<JobTitle> b)
    {
        b.ToTable("job_titles", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }
}

internal sealed class TenantSettingConfig : IEntityTypeConfiguration<TenantSetting>
{
    public void Configure(EntityTypeBuilder<TenantSetting> b)
    {
        b.ToTable("tenant_settings", Schema.Name);
        b.Property(x => x.Key).HasMaxLength(100);
        b.Property(x => x.Value).HasMaxLength(2000);
        b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
    }
}

internal sealed class WebhookEndpointConfig : IEntityTypeConfiguration<WebhookEndpoint>
{
    public void Configure(EntityTypeBuilder<WebhookEndpoint> b)
    {
        b.ToTable("webhook_endpoints", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Url).HasMaxLength(500);
        b.Property(x => x.Secret).HasMaxLength(100);
        b.Property(x => x.Events).HasMaxLength(500);
        b.Property(x => x.DisabledReason).HasMaxLength(300);
    }
}

internal sealed class WebhookDeliveryConfig : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> b)
    {
        b.ToTable("webhook_deliveries", Schema.Name);
        b.Property(x => x.EventType).HasMaxLength(60);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.Status, x.NextAttemptAt });
        b.HasIndex(x => new { x.TenantId, x.EndpointId, x.CreatedAt });
    }
}

internal sealed class SystemIncidentConfig : IEntityTypeConfiguration<SystemIncident>
{
    public void Configure(EntityTypeBuilder<SystemIncident> b)
    {
        b.ToTable("system_incidents", Schema.Name);
        b.Property(x => x.Kind).HasMaxLength(50);
        b.Property(x => x.Message).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.LastSeenAt });
    }
}

internal sealed class FailedEventConfig : IEntityTypeConfiguration<FailedEvent>
{
    public void Configure(EntityTypeBuilder<FailedEvent> b)
    {
        b.ToTable("failed_events", Schema.Name);
        b.Property(x => x.EventType).HasMaxLength(100);
        b.Property(x => x.Handler).HasMaxLength(300);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Status, x.NextAttemptAt });
    }
}

internal sealed class OutboxMessageConfig : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("outbox_messages", Schema.Name);
        b.Property(x => x.EventType).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}

internal sealed class DataExportConfig : IEntityTypeConfiguration<DataExport>
{
    public void Configure(EntityTypeBuilder<DataExport> b)
    {
        b.ToTable("data_exports", Schema.Name);
        b.Property(x => x.FileKey).HasMaxLength(500);
        b.Property(x => x.Error).HasMaxLength(1000);
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}

internal sealed class BackupCheckConfig : IEntityTypeConfiguration<BackupCheck>
{
    public void Configure(EntityTypeBuilder<BackupCheck> b)
    {
        b.ToTable("backup_checks", Schema.Name);
        b.Property(x => x.Kind).HasMaxLength(20);
        b.Property(x => x.File).HasMaxLength(300);
        b.Property(x => x.Message).HasMaxLength(2000);
        b.HasIndex(x => new { x.Kind, x.CreatedAt });
    }
}

internal sealed class UserSessionConfig : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> b)
    {
        b.ToTable("user_sessions", Schema.Name);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.Property(x => x.UserAgent).HasMaxLength(400);
        b.Property(x => x.RevokedReason).HasMaxLength(20);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.LastSeenAt });
    }
}
