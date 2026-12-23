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

internal sealed class SurveyConfig : IEntityTypeConfiguration<Survey>
{
    public void Configure(EntityTypeBuilder<Survey> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("surveys", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Audience).WithOne().HasForeignKey(x => x.SurveyId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SurveyAudienceConfig : IEntityTypeConfiguration<SurveyAudience>
{
    public void Configure(EntityTypeBuilder<SurveyAudience> b) => b.ToTable("survey_audiences", Schema.Name);
}

internal sealed class SurveyQuestionConfig : IEntityTypeConfiguration<SurveyQuestion>
{
    public void Configure(EntityTypeBuilder<SurveyQuestion> b)
    {
        b.ToTable("survey_questions", Schema.Name);
        b.Property(x => x.Text).HasMaxLength(500);
        b.Property(x => x.Options).HasMaxLength(1000);
    }
}

internal sealed class SurveyParticipationConfig : IEntityTypeConfiguration<SurveyParticipation>
{
    public void Configure(EntityTypeBuilder<SurveyParticipation> b)
    {
        b.ToTable("survey_participations", Schema.Name);
        b.HasIndex(x => new { x.SurveyId, x.UserId }).IsUnique();
    }
}

internal sealed class SurveyResponseConfig : IEntityTypeConfiguration<SurveyResponse>
{
    public void Configure(EntityTypeBuilder<SurveyResponse> b)
    {
        b.ToTable("survey_responses", Schema.Name);
        b.HasIndex(x => x.SurveyId);
        b.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.ResponseId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SurveyAnswerConfig : IEntityTypeConfiguration<SurveyAnswer>
{
    public void Configure(EntityTypeBuilder<SurveyAnswer> b)
    {
        b.ToTable("survey_answers", Schema.Name);
        b.Property(x => x.Text).HasMaxLength(2000);
        b.Property(x => x.Choice).HasMaxLength(300);
    }
}

internal sealed class EmailMessageConfig : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> b)
    {
        b.ToTable("email_messages", Schema.Name);
        b.Property(x => x.To).HasMaxLength(320);
        b.Property(x => x.Subject).HasMaxLength(500);
        b.Property(x => x.AttachmentName).HasMaxLength(300);
        b.Property(x => x.AttachmentType).HasMaxLength(100);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
        b.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
    }
}
