using Lms.Infrastructure.Context;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Persistence;

/// <summary>
/// Khởi tạo database khi app chạy:
/// - Có migration trong project → Migrate (khuyến nghị cho production).
/// - Chưa có migration → EnsureCreated (tạo nhanh khi mới phát triển). Xem CLAUDE.md mục "Database".
/// - Database trống → tạo tenant hệ thống + quản trị nền tảng; tuỳ chọn dữ liệu demo (Seed:DemoData).
/// </summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider root, CancellationToken ct = default)
    {
        using var scope = root.CreateScope();
        var sp = scope.ServiceProvider;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var config = sp.GetRequiredService<IConfiguration>();
        var db = sp.GetRequiredService<LmsDbContext>();

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync(ct);
                else await db.Database.EnsureCreatedAsync(ct);
                break;
            }
            catch (Exception ex) when (attempt < 10)
            {
                logger.LogWarning("Chưa kết nối được PostgreSQL (lần {Attempt}): {Message}. Thử lại sau 3 giây...", attempt, ex.Message);
                await Task.Delay(3000, ct);
            }
        }

        if (await db.Set<Tenant>().AnyAsync(ct))
        {
            // Database đã có: bổ sung dữ liệu mẫu mới của doanh nghiệp demo (chỉ phần còn thiếu, không đụng dữ liệu đã có)
            if (!string.Equals(config["Seed:DemoData"], "false", StringComparison.OrdinalIgnoreCase))
            {
                try { if (await DemoSeeder.TopUpAsync(sp, ct) is { Count: > 0 } added) logger.LogInformation("Đã bổ sung dữ liệu mẫu demo: {Items}", string.Join(", ", added)); }
                catch (Exception ex) { logger.LogWarning(ex, "Không bổ sung được dữ liệu mẫu demo"); }
            }
            return;
        }

        var ctx = sp.GetRequiredService<RequestContext>();
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var tenants = sp.GetRequiredService<TenantService>();

        var system = new Tenant { Code = "system", Name = "Quản trị nền tảng", IsPlatform = true };
        db.Add(system);
        ctx.SetTenant(system.Id);
        var roles = tenants.SeedRoles(system.Id);
        var email = config["Seed:PlatformAdminEmail"] is { Length: > 0 } e ? e : "admin@lms.local";
        var password = config["Seed:PlatformAdminPassword"] is { Length: > 0 } p ? p : "Admin@2026";
        var admin = new User
        {
            TenantId = system.Id, Email = email, NormalizedEmail = TextUtil.NormalizeEmail(email), FullName = "Quản trị nền tảng",
            PasswordHash = hasher.Hash(password), IsPlatformAdmin = true,
        };
        admin.Roles.Add(new UserRole { UserId = admin.Id, RoleId = roles[DefaultRoles.Admin].Id });
        db.Add(admin);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Đã tạo tenant 'system' và tài khoản quản trị nền tảng {Email}", email);

        if (!string.Equals(config["Seed:DemoData"], "false", StringComparison.OrdinalIgnoreCase))
        {
            await DemoSeeder.SeedAsync(sp, config["Seed:DemoPassword"] is { Length: > 0 } dp ? dp : "Demo@2026", ct);
            logger.LogInformation("Đã tạo doanh nghiệp demo (mã: demo)");
        }
    }
}
