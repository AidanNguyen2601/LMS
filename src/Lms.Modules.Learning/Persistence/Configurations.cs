using Lms.Modules.Learning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Learning.Persistence;

internal static class Schema { public const string Name = "learning"; }

internal sealed class CategoryConfig : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.ToTable("categories", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Slug).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Slug }).IsUnique();
    }
}

internal sealed class CourseConfig : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("courses", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Slug).HasMaxLength(300);
        b.Property(x => x.Summary).HasMaxLength(1000);
        b.Property(x => x.Tags).HasMaxLength(500);
        b.Property(x => x.ThumbnailKey).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Status });
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Sections).WithOne().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Lessons).WithOne().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SectionConfig : IEntityTypeConfiguration<CourseSection>
{
    public void Configure(EntityTypeBuilder<CourseSection> b)
    {
        b.ToTable("course_sections", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
    }
}

internal sealed class LessonConfig : IEntityTypeConfiguration<Lesson>
{
    public void Configure(EntityTypeBuilder<Lesson> b)
    {
        b.ToTable("lessons", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.MediaUrl).HasMaxLength(1000);
        b.Property(x => x.ExternalUrl).HasMaxLength(1000);
        b.Property(x => x.FileKey).HasMaxLength(500);
        b.Property(x => x.HlsKey).HasMaxLength(500);
        b.Property(x => x.HlsError).HasMaxLength(500);
        b.HasIndex(x => x.HlsStatus).HasFilter("\"HlsStatus\" IN (1, 2)");
        b.Property(x => x.PreviewKey).HasMaxLength(500);
        b.Property(x => x.PreviewError).HasMaxLength(500);
        b.HasIndex(x => x.PreviewStatus).HasFilter("\"PreviewStatus\" IN (1, 2)");
        b.Property(x => x.FileName).HasMaxLength(300);
        b.HasIndex(x => x.SectionId);
        b.HasIndex(x => x.ExamId);
        b.HasOne<CourseSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ContentPackage>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PathConfig : IEntityTypeConfiguration<LearningPath>
{
    public void Configure(EntityTypeBuilder<LearningPath> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("learning_paths", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PathId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class PathItemConfig : IEntityTypeConfiguration<LearningPathItem>
{
    public void Configure(EntityTypeBuilder<LearningPathItem> b)
    {
        b.ToTable("learning_path_items", Schema.Name);
        b.HasIndex(x => new { x.PathId, x.CourseId }).IsUnique();
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CourseIntakeConfig : IEntityTypeConfiguration<CourseIntake>
{
    public void Configure(EntityTypeBuilder<CourseIntake> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("course_intakes", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.CourseId });
        b.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EnrollmentConfig : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> b)
    {
        b.ToTable("enrollments", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.CourseId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CourseId, x.Status });
        b.HasIndex(x => x.IntakeId);
        b.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LessonProgressConfig : IEntityTypeConfiguration<LessonProgress>
{
    public void Configure(EntityTypeBuilder<LessonProgress> b)
    {
        b.ToTable("lesson_progress", Schema.Name);
        b.HasIndex(x => new { x.EnrollmentId, x.LessonId }).IsUnique();
        b.HasOne<Enrollment>().WithMany().HasForeignKey(x => x.EnrollmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CompletionConfig : IEntityTypeConfiguration<CourseCompletion>
{
    public void Configure(EntityTypeBuilder<CourseCompletion> b)
    {
        b.ToTable("course_completions", Schema.Name);
        b.Property(x => x.Score).HasPrecision(7, 2);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.CourseId, x.Cycle }).IsUnique();
    }
}

internal sealed class PathEnrollmentConfig : IEntityTypeConfiguration<PathEnrollment>
{
    public void Configure(EntityTypeBuilder<PathEnrollment> b)
    {
        b.ToTable("path_enrollments", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.PathId }).IsUnique();
        b.HasOne(x => x.Path).WithMany().HasForeignKey(x => x.PathId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PackageConfig : IEntityTypeConfiguration<ContentPackage>
{
    public void Configure(EntityTypeBuilder<ContentPackage> b)
    {
        b.ToTable("content_packages", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.StorageFolder).HasMaxLength(500);
        b.Property(x => x.LaunchPath).HasMaxLength(1000);
        b.Property(x => x.ActivityId).HasMaxLength(1000);
        b.Property(x => x.OriginalFileName).HasMaxLength(300);
        b.Property(x => x.UnitTitle).HasMaxLength(300);
        b.HasIndex(x => x.StorageFolder);
        b.Property(x => x.MoveOn).HasMaxLength(30);
        b.Property(x => x.MasteryScore).HasPrecision(5, 4);
    }
}

internal sealed class Cmi5FetchTokenConfig : IEntityTypeConfiguration<Cmi5FetchToken>
{
    public void Configure(EntityTypeBuilder<Cmi5FetchToken> b)
    {
        b.ToTable("cmi5_fetch_tokens", Schema.Name);
        b.Property(x => x.TokenHash).HasMaxLength(64);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.ExpiresAt);
    }
}

internal sealed class ScormRuntimeConfig : IEntityTypeConfiguration<ScormRuntime>
{
    public void Configure(EntityTypeBuilder<ScormRuntime> b)
    {
        b.ToTable("scorm_runtime", Schema.Name);
        b.Property(x => x.DataJson).HasColumnType("jsonb");
        b.Property(x => x.CompletionStatus).HasMaxLength(30);
        b.Property(x => x.SuccessStatus).HasMaxLength(30);
        b.Property(x => x.ScoreRaw).HasPrecision(7, 2);
        b.HasIndex(x => new { x.UserId, x.LessonId }).IsUnique();
    }
}

internal sealed class XapiConfig : IEntityTypeConfiguration<XapiStatement>
{
    public void Configure(EntityTypeBuilder<XapiStatement> b)
    {
        b.ToTable("xapi_statements", Schema.Name);
        b.Property(x => x.Verb).HasMaxLength(500);
        b.Property(x => x.ActivityId).HasMaxLength(1000);
        b.Property(x => x.Raw).HasColumnType("jsonb");
        b.HasIndex(x => x.StatementId).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.UserId, x.ActivityId });
        b.Property(x => x.ActorKey).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.ActorKey });
    }
}

internal sealed class XapiDocumentConfig : IEntityTypeConfiguration<XapiDocument>
{
    public void Configure(EntityTypeBuilder<XapiDocument> b)
    {
        b.ToTable("xapi_documents", Schema.Name);
        b.Property(x => x.ActivityId).HasMaxLength(1000);
        b.Property(x => x.DocId).HasMaxLength(500);
        b.Property(x => x.ContentType).HasMaxLength(200);
        b.Property(x => x.ETag).HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.Kind, x.UserId, x.ActivityId, x.Registration, x.DocId }).IsUnique();
    }
}

internal sealed class CourseThreadConfig : IEntityTypeConfiguration<CourseThread>
{
    public void Configure(EntityTypeBuilder<CourseThread> b)
    {
        b.ToTable("course_threads", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Body).HasMaxLength(5000);
        b.HasIndex(x => new { x.TenantId, x.CourseId, x.LastActivityAt });
        b.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CourseReplyConfig : IEntityTypeConfiguration<CourseReply>
{
    public void Configure(EntityTypeBuilder<CourseReply> b)
    {
        b.ToTable("course_replies", Schema.Name);
        b.Property(x => x.Body).HasMaxLength(5000);
        b.HasIndex(x => new { x.TenantId, x.ThreadId });
        b.HasOne<CourseThread>().WithMany().HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class LessonNoteConfig : IEntityTypeConfiguration<LessonNote>
{
    public void Configure(EntityTypeBuilder<LessonNote> b)
    {
        b.ToTable("lesson_notes", Schema.Name);
        b.Property(x => x.Text).HasMaxLength(4000);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.CourseId });
        b.HasOne<Lesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
    }
}
