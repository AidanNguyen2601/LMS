using Lms.Modules.Assessment.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Assessment.Persistence;

internal static class Schema { public const string Name = "assessment"; }

internal sealed class BankConfig : IEntityTypeConfiguration<QuestionBank>
{
    public void Configure(EntityTypeBuilder<QuestionBank> b)
    {
        b.ToTable("question_banks", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
    }
}

internal sealed class QuestionConfig : IEntityTypeConfiguration<Question>
{
    public void Configure(EntityTypeBuilder<Question> b)
    {
        b.ToTable("questions", Schema.Name);
        b.Property(x => x.Points).HasPrecision(7, 2);
        b.Property(x => x.Tags).HasMaxLength(500);
        b.HasIndex(x => new { x.BankId, x.Difficulty });
        b.HasOne<QuestionBank>().WithMany().HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Options).WithOne().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OptionConfig : IEntityTypeConfiguration<QuestionOption>
{
    public void Configure(EntityTypeBuilder<QuestionOption> b) => b.ToTable("question_options", Schema.Name);
}

internal sealed class ExamConfig : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("exams", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.PassScorePercent).HasPrecision(5, 2);
        b.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.RandomRules).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ExamQuestionConfig : IEntityTypeConfiguration<ExamQuestion>
{
    public void Configure(EntityTypeBuilder<ExamQuestion> b)
    {
        b.ToTable("exam_questions", Schema.Name);
        b.Property(x => x.PointsOverride).HasPrecision(7, 2);
        b.HasIndex(x => new { x.ExamId, x.QuestionId }).IsUnique();
        b.HasOne(x => x.Question).WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RandomRuleConfig : IEntityTypeConfiguration<ExamRandomRule>
{
    public void Configure(EntityTypeBuilder<ExamRandomRule> b)
    {
        b.ToTable("exam_random_rules", Schema.Name);
        b.HasOne<QuestionBank>().WithMany().HasForeignKey(x => x.BankId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AttemptConfig : IEntityTypeConfiguration<ExamAttempt>
{
    public void Configure(EntityTypeBuilder<ExamAttempt> b)
    {
        b.ToTable("exam_attempts", Schema.Name);
        b.Property(x => x.Score).HasPrecision(9, 2);
        b.Property(x => x.MaxScore).HasPrecision(9, 2);
        b.Property(x => x.ScorePercent).HasPrecision(5, 2);
        b.HasIndex(x => new { x.TenantId, x.ExamId, x.UserId, x.AttemptNo }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Status });
        b.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AttemptQuestionConfig : IEntityTypeConfiguration<AttemptQuestion>
{
    public void Configure(EntityTypeBuilder<AttemptQuestion> b)
    {
        b.ToTable("attempt_questions", Schema.Name);
        b.Property(x => x.Points).HasPrecision(7, 2);
        b.Property(x => x.AwardedPoints).HasPrecision(7, 2);
        b.Property(x => x.OptionOrder).HasMaxLength(4000);
        b.Property(x => x.SelectedOptionIds).HasMaxLength(4000);
        b.HasOne<Question>().WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CertificateConfig : IEntityTypeConfiguration<Certificate>
{
    public void Configure(EntityTypeBuilder<Certificate> b)
    {
        b.ToTable("certificates", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.RecipientName).HasMaxLength(200);
        b.Property(x => x.Score).HasPrecision(7, 2);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.UserId });
        b.HasIndex(x => new { x.TenantId, x.ReferenceId }).IsUnique();
    }
}

internal sealed class AttemptEventConfig : IEntityTypeConfiguration<AttemptEvent>
{
    public void Configure(EntityTypeBuilder<AttemptEvent> b)
    {
        b.ToTable("attempt_events", Schema.Name);
        b.HasIndex(x => new { x.AttemptId, x.At });
        b.HasOne<ExamAttempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AttemptSnapshotConfig : IEntityTypeConfiguration<AttemptSnapshot>
{
    public void Configure(EntityTypeBuilder<AttemptSnapshot> b)
    {
        b.ToTable("attempt_snapshots", Schema.Name);
        b.Property(x => x.FileKey).HasMaxLength(500);
        b.HasIndex(x => new { x.AttemptId, x.CapturedAt });
        b.HasIndex(x => x.CapturedAt);
        b.HasOne<ExamAttempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
    }
}
