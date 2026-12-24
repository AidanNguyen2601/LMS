using Lms.Modules.Training.Application;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Modules.Training;

public static class TrainingModule
{
    public static System.Reflection.Assembly Assembly => typeof(TrainingModule).Assembly;

    public static IServiceCollection AddTrainingModule(this IServiceCollection services)
    {
        services.AddScoped<AssignmentService>();
        services.AddScoped<TrainingJobs>();
        services.AddScoped<ComplianceReportService>();
        services.AddMemoryCache();   // ReportCache (gọi nhiều lần không sao)
        services.AddSingleton<ReportCache>();
        services.AddScoped<SessionService>();
        services.AddScoped<TrainingPlanService>();
        services.AddScoped<EvaluationService>();
        services.AddScoped<TrainingRequestService>();
        services.AddScoped<InstructorService>();
        services.AddScoped<CompetencyService>();
        services.AddScoped<DevelopmentPlanService>();
        services.AddScoped<RecommendationService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ReportSubscriptionService>();
        services.AddScoped<CustomReportService>();
        services.AddScoped<SuccessionService>();
        services.AddScoped<IEventHandler<CourseCompleted>, CourseCompletedEvaluationHandler>();
        services.AddScoped<IEventHandler<UserAnonymized>, UserAnonymizedTrainingHandler>();
        services.AddScoped<IEventHandler<CourseCompleted>, CourseCompletedTargetHandler>();
        services.AddScoped<IEventHandler<LearningPathCompleted>, PathCompletedTargetHandler>();
        services.AddScoped<IEventHandler<UserCreated>, UserCreatedAssignHandler>();
        return services;
    }
}
