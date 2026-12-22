using Lms.Modules.Training.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Modules.Training.Persistence;

internal static class Schema { public const string Name = "training"; }

internal sealed class AssignmentConfig : IEntityTypeConfiguration<TrainingAssignment>
{
    public void Configure(EntityTypeBuilder<TrainingAssignment> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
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
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("virtual_sessions", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.JoinUrl).HasMaxLength(2000);
        b.Property(x => x.HostUrl).HasMaxLength(2000);
        b.Property(x => x.ExternalId).HasMaxLength(200);
        b.Property(x => x.Location).HasMaxLength(300);
        b.Property(x => x.CheckInSecret).HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.InstructorProfileId, x.StartAt });
        b.HasIndex(x => new { x.TenantId, x.StartAt });
        b.HasMany(x => x.Attendees).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AttendeeConfig : IEntityTypeConfiguration<SessionAttendee>
{
    public void Configure(EntityTypeBuilder<SessionAttendee> b)
    {
        b.ToTable("session_attendees", Schema.Name);
        b.Property(x => x.Feedback).HasMaxLength(1000);
        b.HasIndex(x => new { x.SessionId, x.UserId }).IsUnique();
    }
}

internal sealed class TrainingPlanConfig : IEntityTypeConfiguration<TrainingPlan>
{
    public void Configure(EntityTypeBuilder<TrainingPlan> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi hai người sửa đồng thời
        b.ToTable("plans", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.BudgetAmount).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(4000);
        b.Property(x => x.DecisionNote).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Year });
        b.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TrainingPlanItemConfig : IEntityTypeConfiguration<TrainingPlanItem>
{
    public void Configure(EntityTypeBuilder<TrainingPlanItem> b)
    {
        b.ToTable("plan_items", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Provider).HasMaxLength(200);
        b.Property(x => x.EstimatedCost).HasPrecision(18, 2);
        b.HasIndex(x => x.PlanId);
    }
}

internal sealed class TrainingExpenseConfig : IEntityTypeConfiguration<TrainingExpense>
{
    public void Configure(EntityTypeBuilder<TrainingExpense> b)
    {
        b.ToTable("expenses", Schema.Name);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Vendor).HasMaxLength(200);
        b.Property(x => x.InvoiceNo).HasMaxLength(100);
        b.HasIndex(x => new { x.PlanId, x.SpentOn });
        // Chi phí là chứng từ tài chính: không cho xoá kế hoạch khi đã có chi phí
        b.HasOne<TrainingPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TrainingPlanItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EvaluationFormConfig : IEntityTypeConfiguration<EvaluationForm>
{
    public void Configure(EntityTypeBuilder<EvaluationForm> b)
    {
        b.ToTable("evaluation_forms", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Intro).HasMaxLength(2000);
        b.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class EvaluationQuestionConfig : IEntityTypeConfiguration<EvaluationQuestion>
{
    public void Configure(EntityTypeBuilder<EvaluationQuestion> b)
    {
        b.ToTable("evaluation_questions", Schema.Name);
        b.Property(x => x.Text).HasMaxLength(1000);
    }
}

internal sealed class CourseEvaluationSettingConfig : IEntityTypeConfiguration<CourseEvaluationSetting>
{
    public void Configure(EntityTypeBuilder<CourseEvaluationSetting> b)
    {
        b.ToTable("course_evaluation_settings", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.CourseId }).IsUnique();
        b.HasOne<EvaluationForm>().WithMany().HasForeignKey(x => x.ReactionFormId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EvaluationForm>().WithMany().HasForeignKey(x => x.BehaviorFormId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EvaluationRequestConfig : IEntityTypeConfiguration<EvaluationRequest>
{
    public void Configure(EntityTypeBuilder<EvaluationRequest> b)
    {
        b.ToTable("evaluation_requests", Schema.Name);
        b.HasIndex(x => new { x.CompletionId, x.Level }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.RespondentId, x.Status });
        b.HasIndex(x => new { x.TenantId, x.CourseId, x.Level });
        // Phiếu đã trả lời là dữ liệu lịch sử: không cho xoá mẫu phiếu đang được dùng
        b.HasOne<EvaluationForm>().WithMany().HasForeignKey(x => x.FormId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class EvaluationAnswerConfig : IEntityTypeConfiguration<EvaluationAnswer>
{
    public void Configure(EntityTypeBuilder<EvaluationAnswer> b)
    {
        b.ToTable("evaluation_answers", Schema.Name);
        b.Property(x => x.Text).HasMaxLength(4000);
        b.HasIndex(x => new { x.RequestId, x.QuestionId }).IsUnique();
        b.HasOne<EvaluationQuestion>().WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ResultMetricConfig : IEntityTypeConfiguration<ResultMetric>
{
    public void Configure(EntityTypeBuilder<ResultMetric> b)
    {
        b.ToTable("result_metrics", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(300);
        b.Property(x => x.Unit).HasMaxLength(50);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.Property(x => x.Baseline).HasPrecision(18, 4);
        b.Property(x => x.Target).HasPrecision(18, 4);
        b.Property(x => x.Actual).HasPrecision(18, 4);
        b.Property(x => x.ValuePerUnit).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.CourseId });
    }
}

internal sealed class TrainingPlanAllocationConfig : IEntityTypeConfiguration<TrainingPlanAllocation>
{
    public void Configure(EntityTypeBuilder<TrainingPlanAllocation> b)
    {
        b.ToTable("plan_allocations", Schema.Name);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.PlanId, x.DepartmentId }).IsUnique();
        b.HasOne<TrainingPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ReportSubscriptionConfig : IEntityTypeConfiguration<ReportSubscription>
{
    public void Configure(EntityTypeBuilder<ReportSubscription> b)
    {
        b.ToTable("report_subscriptions", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.Scope }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Active });
    }
}

internal sealed class CustomReportConfig : IEntityTypeConfiguration<CustomReport>
{
    public void Configure(EntityTypeBuilder<CustomReport> b)
    {
        b.ToTable("custom_reports", Schema.Name);
        b.Property(x => x.Name).HasMaxLength(150);
        b.Property(x => x.Columns).HasMaxLength(500);
        b.Property(x => x.Status).HasMaxLength(30);
        b.Property(x => x.GroupBy).HasMaxLength(30);
        b.HasIndex(x => new { x.TenantId, x.OwnerId });
    }
}

internal sealed class SuccessionPlanConfig : IEntityTypeConfiguration<SuccessionPlan>
{
    public void Configure(EntityTypeBuilder<SuccessionPlan> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi sửa đồng thời
        b.ToTable("succession_plans", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.HasIndex(x => new { x.TenantId, x.Criticality });
    }
}

internal sealed class SuccessionCandidateConfig : IEntityTypeConfiguration<SuccessionCandidate>
{
    public void Configure(EntityTypeBuilder<SuccessionCandidate> b)
    {
        b.ToTable("succession_candidates", Schema.Name);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.PlanId, x.UserId }).IsUnique();
        b.HasOne<SuccessionPlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TrainingRequestConfig : IEntityTypeConfiguration<TrainingRequest>
{
    public void Configure(EntityTypeBuilder<TrainingRequest> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi hai người sửa đồng thời
        b.ToTable("training_requests", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Provider).HasMaxLength(200);
        b.Property(x => x.Url).HasMaxLength(500);
        b.Property(x => x.Reason).HasMaxLength(2000);
        b.Property(x => x.DecisionNote).HasMaxLength(500);
        b.Property(x => x.EstimatedCost).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedAt });
        b.HasIndex(x => new { x.TenantId, x.Status, x.ManagerId });
    }
}

internal sealed class InstructorProfileConfig : IEntityTypeConfiguration<InstructorProfile>
{
    public void Configure(EntityTypeBuilder<InstructorProfile> b)
    {
        b.ToTable("instructors", Schema.Name);
        b.Property(x => x.FullName).HasMaxLength(200);
        b.Property(x => x.Email).HasMaxLength(200);
        b.Property(x => x.Phone).HasMaxLength(50);
        b.Property(x => x.Organization).HasMaxLength(200);
        b.Property(x => x.Expertise).HasMaxLength(500);
        b.Property(x => x.Bio).HasMaxLength(2000);
        b.Property(x => x.HourlyRate).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.UserId });
    }
}

internal sealed class CompetencyConfig : IEntityTypeConfiguration<Competency>
{
    public void Configure(EntityTypeBuilder<Competency> b)
    {
        b.ToTable("competencies", Schema.Name);
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }
}

internal sealed class CompetencyCourseConfig : IEntityTypeConfiguration<CompetencyCourse>
{
    public void Configure(EntityTypeBuilder<CompetencyCourse> b)
    {
        b.ToTable("competency_courses", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.CompetencyId, x.CourseId }).IsUnique();
    }
}

internal sealed class JobTitleCompetencyConfig : IEntityTypeConfiguration<JobTitleCompetency>
{
    public void Configure(EntityTypeBuilder<JobTitleCompetency> b)
    {
        b.ToTable("job_title_competencies", Schema.Name);
        b.HasIndex(x => new { x.TenantId, x.JobTitleId, x.CompetencyId }).IsUnique();
    }
}

internal sealed class UserCompetencyConfig : IEntityTypeConfiguration<UserCompetency>
{
    public void Configure(EntityTypeBuilder<UserCompetency> b)
    {
        b.ToTable("user_competencies", Schema.Name);
        b.Property(x => x.Note).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.CompetencyId }).IsUnique();
    }
}

internal sealed class DevelopmentPlanConfig : IEntityTypeConfiguration<DevelopmentPlan>
{
    public void Configure(EntityTypeBuilder<DevelopmentPlan> b)
    {
        b.Property<uint>("Version").IsRowVersion();   // xmin: chặn ghi đè khi hai người sửa đồng thời
        b.ToTable("development_plans", Schema.Name);
        b.Property(x => x.DecisionNote).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.UserId, x.Year }).IsUnique();
        b.HasMany(x => x.Goals).WithOne().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DevelopmentGoalConfig : IEntityTypeConfiguration<DevelopmentGoal>
{
    public void Configure(EntityTypeBuilder<DevelopmentGoal> b)
    {
        b.ToTable("development_goals", Schema.Name);
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Note).HasMaxLength(500);
    }
}
