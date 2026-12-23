using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Modules.Organization;

public static class OrganizationModule
{
    public static System.Reflection.Assembly Assembly => typeof(OrganizationModule).Assembly;

    public static IServiceCollection AddOrganizationModule(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<TwoFactorService>();
        services.AddScoped<Application.Scim.ScimService>();
        services.AddScoped<Application.Scim.ScimGroupService>();
        services.AddScoped<Application.UserGroupService>();
        services.AddScoped<SamlSettingsService>();
        services.AddScoped<UserService>();
        services.AddScoped<UserAnonymizer>();
        services.AddScoped<LoginSessionService>();
        services.AddScoped<IncidentService>();
        services.AddScoped<OrgService>();
        services.AddScoped<RoleService>();
        services.AddScoped<TenantService>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<WebhookService>();
        services.AddScoped<IEventHandler<UserCreated>, WebhookUserCreatedHandler>();
        services.AddScoped<IEventHandler<CourseCompleted>, WebhookCourseCompletedHandler>();
        services.AddScoped<IEventHandler<LearningPathCompleted>, WebhookPathCompletedHandler>();
        services.AddScoped<IEventHandler<ExamPassed>, WebhookExamPassedHandler>();
        services.AddScoped<IEventHandler<CertificateIssued>, WebhookCertificateIssuedHandler>();
        services.AddScoped<TenantSettingsService>();
        services.AddScoped<ITenantSettings>(sp => sp.GetRequiredService<TenantSettingsService>());
        return services;
    }
}
