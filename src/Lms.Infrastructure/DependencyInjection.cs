using Lms.Infrastructure.Context;
using Lms.Infrastructure.Email;
using Lms.Infrastructure.Events;
using Lms.Infrastructure.Jobs;
using Lms.Infrastructure.Meetings;
using Lms.Infrastructure.Pdf;
using Lms.Infrastructure.Persistence;
using Lms.Infrastructure.Security;
using Lms.Infrastructure.Storage;
using Lms.Modules.Assessment;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Engagement;
using Lms.Modules.Learning;
using Lms.Modules.Organization;
using Lms.Modules.Training;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Events;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Đăng ký toàn bộ module + hạ tầng. Web chỉ cần gọi một dòng này.</summary>
    public static IServiceCollection AddLms(this IServiceCollection services, IConfiguration config)
    {
        var conn = config.GetConnectionString("Default") ?? throw new InvalidOperationException("Thiếu ConnectionStrings:Default.");
        conn = DbPool.Apply(conn, config["Database:MaxPoolSize"]);

        services.AddScoped<RequestContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<RequestContext>());
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<RequestContext>());

        services.AddDbContext<LmsDbContext>(o => o.UseNpgsql(conn, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations", "public")));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<LmsDbContext>());
        services.AddScoped<ConcurrencyExpectations>();

        services.AddSingleton<IDistributedLock>(new Lms.Infrastructure.Locking.PostgresDistributedLock(conn));
        services.AddSingleton<IClock, SystemClock>();
        services.TryAddSingleton<IUiTranslator, NoUiTranslator>();   // Web thay bằng bản dùng từ điển resx
        services.AddSingleton<IPasswordHasher, AspNetPasswordHasher>();
        services.AddSingleton<IHtmlSanitizer, HtmlContentSanitizer>();
        services.AddSingleton<IVideoTranscoder, Lms.Infrastructure.Video.FfmpegVideoTranscoder>();
        services.AddHostedService<Lms.Infrastructure.Video.VideoTranscodeWorker>();
        services.AddSingleton<IDocumentConverter, Lms.Infrastructure.Documents.LibreOfficeConverter>();
        services.AddHostedService<Lms.Infrastructure.Documents.DocumentPreviewWorker>();
        services.AddDataProtection();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddHostedService<Lms.Infrastructure.Email.EmailQueueWorker>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IAppUrls, AppUrls>();
        services.AddSingleton<PdfFonts>();
        services.AddSingleton<ICertificateRenderer>(sp => new CertificatePdfRenderer(sp.GetRequiredService<PdfFonts>()));
        services.AddSingleton<IReportPdfRenderer, ReportPdfRenderer>();
        services.AddScoped<IEventBus, InProcessEventBus>();
        services.AddSingleton<EventRetryService>();
        services.AddScoped<Lms.Infrastructure.Jobs.SystemAlertService>();
        services.AddScoped<Lms.Modules.Training.Application.IReportRecordSource, Lms.Infrastructure.Reports.ExamAttemptReportSource>();
        services.AddScoped<Lms.Modules.Training.Application.IReportRecordSource, Lms.Infrastructure.Reports.CertificateReportSource>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<AuditRetentionService>();
        services.AddScoped<Lms.Infrastructure.Export.TenantExportService>();
        services.AddScoped<IEventHandler<Lms.SharedKernel.Events.UserAnonymized>, UserAnonymizedAuditHandler>();
        services.AddScoped<Lms.Infrastructure.Export.DataExportService>();
        services.AddScoped<Lms.Infrastructure.Export.TenantImportService>();
        services.AddHostedService<Lms.Infrastructure.Export.DataExportWorker>();

        services.AddHttpClient("zoom", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient("graph", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient("fcm", c => c.Timeout = TimeSpan.FromSeconds(15));
        // Webhook: không theo chuyển hướng; chặn địa chỉ nội bộ ngay lúc kết nối (sau khi phân giải DNS — chống cả tên miền trỏ về IP nội bộ)
        var allowPrivate = string.Equals(config["Webhooks:AllowPrivateNetwork"], "true", StringComparison.OrdinalIgnoreCase);
        services.AddHttpClient("webhook", c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => Lms.Infrastructure.Webhooks.SafeWebhookHandler.Create(allowPrivate));
        services.AddScoped<Lms.Modules.Organization.Application.IWebhookTransport, Lms.Infrastructure.Webhooks.HttpWebhookTransport>();
        services.AddHostedService<Lms.Infrastructure.Webhooks.WebhookWorker>();
        services.AddSingleton<IPushSender, Lms.Infrastructure.Push.FcmPushSender>();
        services.AddSingleton<Lms.Infrastructure.Push.PushQueue>();
        services.AddSingleton<IPushQueue>(sp => sp.GetRequiredService<Lms.Infrastructure.Push.PushQueue>());
        services.AddHostedService<Lms.Infrastructure.Push.PushWorker>();
        services.AddScoped<IVirtualMeetingProvider, ManualMeetingProvider>();
        services.AddScoped<IVirtualMeetingProvider, ZoomMeetingProvider>();
        services.AddScoped<IVirtualMeetingProvider, TeamsMeetingProvider>();

        services.AddOrganizationModule().AddLearningModule().AddAssessmentModule().AddTrainingModule().AddEngagementModule();

        services.AddSingleton<JobHeartbeat>();
        services.AddScoped<PlatformMonitorService>();
        services.AddScoped<BackupMonitorService>();
        services.AddSingleton<LmsBackgroundWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<LmsBackgroundWorker>());
        return services;
    }
}
