using Lms.Modules.Training.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Training.Persistence;

internal static class Schema { public const string Name = "training"; }

internal sealed class AssignmentConfig : IEntityTypeConfiguration<TrainingAssignment>
{
    public void Configure(EntityTypeBuilder<TrainingAssignment> b)
    {
        b.ToTable("assignments", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.ReminderDaysBefore).HasMaxLength(100);
        b.HasMany(x => x.Audiences).WithOne().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AudienceConfig : IEntityTypeConfiguration<AssignmentAudience>
{
    public void Configure(EntityTypeBuilder<AssignmentAudience> b) => b.ToTable("assignment_audiences", Schema.Name);
}

internal sealed class TargetConfig : IEntityTypeConfiguration<AssignmentTarget>
{
    public void Configure(EntityTypeBuilder<AssignmentTarget> b)
    {
        b.ToTable("assignment_targets", Schema.Name);
        b.Property(x => x.ExemptReason).HasMaxLength(500);
        b.HasIndex(x => new { x.AssignmentId, x.UserId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Status, x.DueAt });
        b.HasOne<TrainingAssignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ReminderLogConfig : IEntityTypeConfiguration<ReminderLog>
{
    public void Configure(EntityTypeBuilder<ReminderLog> b)
    {
        b.ToTable("reminder_logs", Schema.Name);
        b.Property(x => x.DedupKey).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.DedupKey }).IsUnique();
    }
}

internal sealed class SessionConfig : IEntityTypeConfiguration<VirtualSession>
{
    public void Configure(EntityTypeBuilder<VirtualSession> b)
    {
        b.ToTable("virtual_sessions", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.JoinUrl).HasMaxLength(2000);
        b.Property(x => x.HostUrl).HasMaxLength(2000);
        b.Property(x => x.ExternalId).HasMaxLength(200);
        b.Property(x => x.Location).HasMaxLength(300);
        b.HasIndex(x => new { x.TenantId, x.StartAt });
        b.HasMany(x => x.Attendees).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AttendeeConfig : IEntityTypeConfiguration<SessionAttendee>
{
    public void Configure(EntityTypeBuilder<SessionAttendee> b)
    {
        b.ToTable("session_attendees", Schema.Name);
        b.HasIndex(x => new { x.SessionId, x.UserId }).IsUnique();
    }
}
