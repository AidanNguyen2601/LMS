using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Modules.Assessment;

public static class AssessmentModule
{
    public static System.Reflection.Assembly Assembly => typeof(AssessmentModule).Assembly;

    public static IServiceCollection AddAssessmentModule(this IServiceCollection services)
    {
        services.AddScoped<QuestionBankService>();
        services.AddScoped<ExamAdminService>();
        services.AddScoped<AttemptService>();
        services.AddScoped<ProctoringService>();
        services.AddScoped<KnowledgeStatsService>();
        services.AddScoped<CertificateService>();
        services.AddScoped<IEventHandler<CourseCompleted>, CourseCertificateHandler>();
        services.AddScoped<IEventHandler<UserAnonymized>, UserAnonymizedAssessmentHandler>();
        services.AddScoped<IEventHandler<LearningPathCompleted>, PathCertificateHandler>();
        services.AddScoped<IEventHandler<SharedCourseCopied>, SharedCourseExamCopyHandler>();
        return services;
    }
}
