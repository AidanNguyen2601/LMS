using Lms.Modules.Engagement.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Modules.Engagement;

public static class EngagementModule
{
    public static System.Reflection.Assembly Assembly => typeof(EngagementModule).Assembly;

    public static IServiceCollection AddEngagementModule(this IServiceCollection services)
    {
        services.AddScoped<GamificationService>();
        services.AddScoped<EmailComposer>();
        services.AddScoped<NotificationService>();
        services.AddScoped<EmailQueueService>();
        services.AddScoped<DeviceService>();
        services.AddScoped<PushPreferenceService>();
        services.AddScoped<SurveyService>();
        services.AddScoped<INotificationService>(sp => sp.GetRequiredService<NotificationService>());
        services.AddScoped<GamificationHandlers>();
        services.AddScoped<IEventHandler<UserAnonymized>, UserAnonymizedEngagementHandler>();
        services.AddScoped<IEventHandler<LessonCompleted>>(sp => sp.GetRequiredService<GamificationHandlers>());
        services.AddScoped<IEventHandler<CourseCompleted>>(sp => sp.GetRequiredService<GamificationHandlers>());
        services.AddScoped<IEventHandler<ExamPassed>>(sp => sp.GetRequiredService<GamificationHandlers>());
        services.AddScoped<IEventHandler<LearningPathCompleted>>(sp => sp.GetRequiredService<GamificationHandlers>());
        return services;
    }
}
