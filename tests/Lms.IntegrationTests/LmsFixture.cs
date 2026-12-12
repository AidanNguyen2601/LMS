using Lms.Infrastructure;
using Lms.Modules.Training.Application;
using Lms.Infrastructure.Context;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Lms.IntegrationTests;

/// <summary>
/// Dựng toàn bộ module + PostgreSQL thật một lần cho cả bộ test: chạy migration và dữ liệu demo (như lúc ứng dụng khởi động).
/// PostgreSQL: biến môi trường LMS_TEST_DB (tự tạo database riêng rồi xoá khi xong) hoặc container tạm qua Testcontainers.
/// </summary>
public sealed class LmsFixture : IAsyncLifetime
{
    public const string DemoPassword = "Demo@2026";
    private PostgreSqlContainer? _container;
    private string? _externalAdminConn;
    private string? _databaseName;
    private string _filesRoot = "";

    public ServiceProvider Services { get; private set; } = null!;
    public Guid DemoTenantId { get; private set; }

    public async Task InitializeAsync()
    {
        string conn;
        if (Environment.GetEnvironmentVariable("LMS_TEST_DB") is { Length: > 0 } external)
        {
            _externalAdminConn = external;
            _databaseName = $"lms_it_{Guid.NewGuid():N}"[..20];
            await using (var c = new NpgsqlConnection(external))
            {
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\"", c);
                await cmd.ExecuteNonQueryAsync();
            }
            conn = new NpgsqlConnectionStringBuilder(external) { Database = _databaseName }.ConnectionString;
        }
        else
        {
            _container = new PostgreSqlBuilder().WithImage("postgres:17").WithDatabase("lms").WithUsername("lms").WithPassword("lms_test").Build();
            await _container.StartAsync();
            conn = _container.GetConnectionString();
        }

        _filesRoot = Path.Combine(Path.GetTempPath(), "lms-it-" + Guid.NewGuid().ToString("N")[..8]);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = conn,
            ["App:BaseUrl"] = "https://lms.test",
            ["Storage:RootPath"] = _filesRoot,
            ["Seed:PlatformAdminPassword"] = "Admin@2026",
            ["Seed:DemoData"] = "true",
            ["Seed:DemoPassword"] = DemoPassword,
            ["Jobs:Enabled"] = "false",
        }).Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestEnvironment());
        services.AddLms(config);
        services.AddSingleton<Lms.SharedKernel.Abstractions.IVideoTranscoder>(FakeTranscoder.Instance); // không cần ffmpeg thật trong test
        services.AddSingleton<Lms.SharedKernel.Abstractions.IDocumentConverter>(FakeDocumentConverter.Instance);
        services.AddScoped<IVirtualMeetingProvider>(_ => FakeMeetingProvider.Instance); // Zoom giả: không gọi mạng
        services.AddSingleton<Lms.SharedKernel.Abstractions.IPushQueue>(FakePush.Instance);
        services.AddSingleton<Lms.SharedKernel.Abstractions.IPushSender>(FakePush.Instance);
        services.AddScoped<Lms.Modules.Organization.Application.IWebhookTransport>(_ => FakeWebhookTransport.Instance);
        services.AddScoped<Lms.SharedKernel.Events.IEventHandler<Lms.SharedKernel.Events.LessonCompleted>, FlakyHandler>();
        Services = services.BuildServiceProvider();

        await DbInitializer.InitializeAsync(Services);
        await using var scope = Services.CreateAsyncScope();
        DemoTenantId = await scope.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Tenant>().Where(t => t.Code == "demo").Select(t => t.Id).SingleAsync();
    }

    /// <summary>Scope như một request/job nền của doanh nghiệp (mặc định: demo).</summary>
    public AsyncServiceScope Scope(Guid? tenantId = null)
    {
        var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(tenantId ?? DemoTenantId);
        return scope;
    }

    public async Task<User> DemoUserAsync(string email)
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<LmsDbContext>().Set<User>().AsNoTracking().SingleAsync(u => u.Email == email);
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        if (_container is not null) await _container.DisposeAsync();
        if (_externalAdminConn is not null && _databaseName is not null)
        {
            await using var c = new NpgsqlConnection(_externalAdminConn);
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", c);
            await cmd.ExecuteNonQueryAsync();
        }
        try { Directory.Delete(_filesRoot, true); } catch { /* thư mục tạm */ }
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Lms.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

[CollectionDefinition(Name)]
public sealed class DbCollection : ICollectionFixture<LmsFixture>
{
    public const string Name = "PostgreSQL";
}
