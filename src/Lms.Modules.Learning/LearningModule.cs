using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Packages;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Modules.Learning;

public static class LearningModule
{
    public static System.Reflection.Assembly Assembly => typeof(LearningModule).Assembly;

    public static IServiceCollection AddLearningModule(this IServiceCollection services)
    {
        services.AddScoped<CourseAdminService>();
        services.AddScoped<EnrollmentService>();
        services.AddScoped<LearnerService>();
        services.AddScoped<ProgressService>();
        services.AddScoped<ChunkedUploadService>();
        services.AddScoped<SharedTemplateService>();
        services.AddScoped<LearningPathService>();
        services.AddScoped<PackageService>();
        services.AddScoped<ScormRuntimeService>();
        services.AddScoped<Packages.XapiDocumentService>();
        services.AddScoped<XapiService>();
        services.AddScoped<Packages.Cmi5LaunchService>();
        services.AddScoped<Packages.Cmi5TokenService>();
        services.AddScoped<IEventHandler<ExamPassed>, ExamPassedHandler>();
        services.AddScoped<IEventHandler<UserAnonymized>, UserAnonymizedLearningHandler>();
        services.AddScoped<IEventHandler<SessionAttended>, SessionAttendedHandler>();
        services.AddScoped<CourseIntakeService>();
        services.AddScoped<DiscussionService>();
        services.AddScoped<IEventHandler<CourseCompleted>, CourseCompletedPathHandler>();
        return services;
    }
}
