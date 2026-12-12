using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Log có cấu trúc (Serilog) và giám sát (OpenTelemetry). Mặc định chỉ ghi log ra console.
/// Logging:Format = json → mỗi dòng một bản ghi JSON (để hệ thống thu log đọc).
/// Có OTEL_EXPORTER_OTLP_ENDPOINT → gửi thêm log, trace, metric qua OTLP (xem README mục giám sát).
/// Không ghi query string, email, nội dung request: chỉ đường dẫn, mã trạng thái, thời gian, TenantId, UserId.
/// </summary>
public static class Observability
{
    private const string Service = "lms-web";

    public static WebApplicationBuilder AddLmsObservability(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var endpoint = config["OTEL_EXPORTER_OTLP_ENDPOINT"];
        var json = string.Equals(config["Logging:Format"], "json", StringComparison.OrdinalIgnoreCase);

        builder.Services.AddSerilog(log =>
        {
            log.MinimumLevel.Is(Level(config["Logging:LogLevel:Default"], LogEventLevel.Information));
            foreach (var section in config.GetSection("Logging:LogLevel").GetChildren().Where(s => s.Key != "Default"))
                log.MinimumLevel.Override(section.Key, Level(section.Value, LogEventLevel.Warning));
            log.Enrich.FromLogContext();
            if (json) log.WriteTo.Console(new RenderedCompactJsonFormatter());
            else log.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
            if (!string.IsNullOrWhiteSpace(endpoint))
                log.WriteTo.OpenTelemetry(o => { o.Endpoint = endpoint; o.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = Service }; });
        });

        if (!string.IsNullOrWhiteSpace(endpoint))
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(r => r.AddService(Service))
                .WithTracing(t => t.AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
                    .AddHttpClientInstrumentation().AddNpgsql().AddOtlpExporter())
                .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddRuntimeInstrumentation().AddMeter("Npgsql").AddOtlpExporter());
        return builder;
    }

    /// <summary>Một dòng log cho mỗi request (kèm doanh nghiệp và người dùng); /health chỉ ghi ở mức Verbose.</summary>
    public static WebApplication UseLmsRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(o =>
        {
            o.GetLevel = (ctx, _, ex) => ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
                : ctx.Request.Path.StartsWithSegments("/health") || ctx.Request.Path.StartsWithSegments("/lib") || ctx.Request.Path.StartsWithSegments("/css") || ctx.Request.Path.StartsWithSegments("/js") ? LogEventLevel.Verbose
                : LogEventLevel.Information;
            o.EnrichDiagnosticContext = (diag, ctx) =>
            {
                if (ctx.User.FindFirst(LmsClaims.TenantId)?.Value is { } tid) diag.Set("TenantId", tid);
                if (ctx.User.FindFirst(LmsClaims.UserId)?.Value is { } uid) diag.Set("UserId", uid);
            };
        });
        return app;
    }

    private static LogEventLevel Level(string? value, LogEventLevel fallback) => value switch
    {
        "Trace" => LogEventLevel.Verbose,
        "Debug" => LogEventLevel.Debug,
        "Information" => LogEventLevel.Information,
        "Warning" => LogEventLevel.Warning,
        "Error" => LogEventLevel.Error,
        "Critical" or "None" => LogEventLevel.Fatal,
        _ => fallback
    };
}
