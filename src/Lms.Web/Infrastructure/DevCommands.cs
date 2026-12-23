using System.Security.Cryptography;
using Lms.Infrastructure.Context;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Lệnh dòng lệnh cho môi trường phát triển (không khởi động web, không chạy job nền):
///   dotnet Lms.Web.dll test-admin create   — tạo/bật tài khoản quản trị nền tảng thử qa-platform@lms.local,
///                                            mật khẩu lấy từ biến môi trường LMS_TEST_ADMIN_PASSWORD (≥ 12 ký tự, không ghi log)
///   dotnet Lms.Web.dll test-admin remove   — ngưng hoạt động tài khoản đó và đổi sang mật khẩu ngẫu nhiên
/// Chỉ chạy khi ASPNETCORE_ENVIRONMENT = Development. Không đụng tài khoản quản trị nền tảng thật (cấu hình trong .env).
/// </summary>
public static class DevCommands
{
    public const string TestAdminEmail = "qa-platform@lms.local";

    public static bool IsCommand(string[] args) => args.Length >= 1 && args[0] is "test-admin" or "load-data";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        if (!app.Environment.IsDevelopment())
        {
            Console.Error.WriteLine("Lệnh test-admin chỉ dùng ở môi trường Development.");
            return 2;
        }
        var action = args.Length > 1 ? args[1] : "";
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        if (args[0] == "load-data") return await LoadData.RunAsync(sp, action);
        var db = sp.GetRequiredService<LmsDbContext>();
        var system = await db.Set<Tenant>().AsNoTracking().FirstOrDefaultAsync(t => t.IsPlatform);
        if (system is null) { Console.Error.WriteLine("Chưa có doanh nghiệp nền tảng (database chưa khởi tạo)."); return 1; }
        sp.GetRequiredService<RequestContext>().SetTenant(system.Id);
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var norm = TextUtil.NormalizeEmail(TestAdminEmail);
        var user = await db.Set<User>().Include(u => u.Roles).FirstOrDefaultAsync(u => u.NormalizedEmail == norm);

        switch (action)
        {
            case "create":
                var password = Environment.GetEnvironmentVariable("LMS_TEST_ADMIN_PASSWORD");
                if (password is not { Length: >= 12 }) { Console.Error.WriteLine("Đặt LMS_TEST_ADMIN_PASSWORD (ít nhất 12 ký tự) trước khi chạy."); return 1; }
                var adminRole = await db.Set<Role>().FirstOrDefaultAsync(r => r.Name == DefaultRoles.Admin);
                if (adminRole is null) { Console.Error.WriteLine("Không thấy vai trò quản trị của doanh nghiệp nền tảng."); return 1; }
                if (user is null)
                {
                    user = new User { Email = TestAdminEmail, NormalizedEmail = norm, FullName = "Quản trị nền tảng (thử)" };
                    db.Add(user);
                }
                user.PasswordHash = hasher.Hash(password);
                user.IsPlatformAdmin = true;
                user.Status = UserStatus.Active;
                user.MustChangePassword = false;
                user.AccessFailedCount = 0; user.LockoutEnd = null;
                user.RotateSecurityStamp();
                if (user.Roles.All(r => r.RoleId != adminRole.Id)) user.Roles.Add(new UserRole { UserId = user.Id, RoleId = adminRole.Id });
                await db.SaveChangesAsync();
                Console.WriteLine($"Đã tạo/bật {TestAdminEmail} (mã doanh nghiệp: {system.Code}).");
                return 0;
            case "remove":
                if (user is null) { Console.WriteLine("Không có tài khoản thử."); return 0; }
                user.Status = UserStatus.Inactive;
                user.PasswordHash = hasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
                user.RotateSecurityStamp();
                await db.SaveChangesAsync();
                Console.WriteLine($"Đã ngưng hoạt động {TestAdminEmail}.");
                return 0;
            default:
                Console.Error.WriteLine("Dùng: test-admin create | test-admin remove");
                return 1;
        }
    }
}
