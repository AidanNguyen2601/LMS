using Lms.Modules.Engagement.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Engagement.Persistence;

internal static class Schema { public const string Name = "engagement"; }

internal sealed class PointConfig : IEntityTypeConfiguration<PointTransaction>
{
    public void Configure(EntityTypeBuilder<PointTransaction> b)
    {
        b.ToTable("point_transactions", Schema.Name);
        b.Property(x => x.Note).HasMaxLength(300);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.Reason, x.RefId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}

internal sealed class BadgeConfig : IEntityTypeConfiguration<Badge>
{
    public void Configure(EntityTypeBuilder<Badge> b)
    {
        b.ToTable("badges", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(100);
        b.Property(x => x.Icon).HasMaxLength(50);
        b.Property(x => x.Color).HasMaxLength(20);
    }
}

internal sealed class UserBadgeConfig : IEntityTypeConfiguration<UserBadge>
{
    public void Configure(EntityTypeBuilder<UserBadge> b)
    {
        b.ToTable("user_badges", Schema.Name);
        b.HasIndex(x => new { x.UserId, x.BadgeId }).IsUnique();
        b.HasOne<Badge>().WithMany().HasForeignKey(x => x.BadgeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NotificationConfig : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Message).HasMaxLength(2000);
        b.Property(x => x.Link).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.IsRead });
    }
}

internal sealed class DeviceTokenConfig : IEntityTypeConfiguration<DeviceToken>
{
    public void Configure(EntityTypeBuilder<DeviceToken> b)
    {
        b.ToTable("device_tokens", Schema.Name);
        b.Property(x => x.Token).HasMaxLength(500);
        b.Property(x => x.DeviceName).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Token }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.UserId });
    }
}

internal sealed class PushOptOutConfig : IEntityTypeConfiguration<PushOptOut>
{
    public void Configure(EntityTypeBuilder<PushOptOut> b)
    {
        b.ToTable("push_opt_outs", Schema.Name);
        b.Property(x => x.Kind).HasMaxLength(60);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.Kind }).IsUnique();
    }
}
