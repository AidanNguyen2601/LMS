using Lms.Infrastructure.Context;
using Lms.Infrastructure.Export;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Lệnh vận hành (chạy được ở mọi môi trường, cần quyền vào máy chủ), dùng khi chuyển một doanh nghiệp sang máy chủ khác:
///   dotnet Lms.Web.dll tenant-export &lt;mã doanh nghiệp&gt; &lt;file.zip&gt; [--files]   — xuất dữ liệu (và file đã tải lên nếu có --files)
///   dotnet Lms.Web.dll tenant-import &lt;file.zip&gt;                                — nhập vào máy chủ này (giữ nguyên Id; từ chối nếu đã có mã/Id)
/// Khi nhập, đặt mật khẩu cho một quản trị bằng biến môi trường LMS_IMPORT_ADMIN_EMAIL + LMS_IMPORT_ADMIN_PASSWORD (không ghi log);
/// người dùng khác đăng nhập bằng SSO hoặc "Quên mật khẩu" (mật khẩu không nằm trong file xuất).
/// </summary>
public static class OpsCommands
{
    public static bool IsCommand(string[] args) => args.Length >= 1 && args[0] is "tenant-export" or "tenant-import";

    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LmsDbContext>();
        try
        {
            if (args[0] == "tenant-export")
            {
                if (args.Length < 3) { Console.Error.WriteLine("Dùng: tenant-export <mã doanh nghiệp> <file.zip> [--files]"); return 1; }
                var tenant = await db.Set<Tenant>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Code == args[1] && !t.IsPlatform);
                if (tenant is null) { Console.Error.WriteLine($"Không có doanh nghiệp mã {args[1]}."); return 1; }
                sp.GetRequiredService<RequestContext>().SetTenant(tenant.Id);
                await using var fs = new FileStream(args[2], FileMode.CreateNew, FileAccess.ReadWrite);
                var r = await sp.GetRequiredService<TenantExportService>().WriteAsync(tenant.Id, fs, args.Contains("--files"));
                Console.WriteLine($"Đã xuất doanh nghiệp {r.TenantCode}: {r.Tables.Count} bảng, {r.Tables.Sum(t => t.Rows)} dòng, {r.Files} file → {args[2]} ({fs.Length / 1024.0 / 1024:0.#} MB).");
                return 0;
            }
            if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("Dùng: tenant-import <file.zip> (file phải tồn tại)"); return 1; }
            var result = await sp.GetRequiredService<TenantImportService>().ImportAsync(args[1],
                Environment.GetEnvironmentVariable("LMS_IMPORT_ADMIN_EMAIL"), Environment.GetEnvironmentVariable("LMS_IMPORT_ADMIN_PASSWORD"));
            Console.WriteLine($"Đã nhập doanh nghiệp {result.Code} ({result.TenantId}): {result.Tables} bảng, {result.Rows} dòng, {result.Files} file.");
            foreach (var w in result.Warnings) Console.WriteLine("  Lưu ý: " + w);
            Console.WriteLine("Người dùng chưa có mật khẩu: đăng nhập bằng SSO hoặc dùng \"Quên mật khẩu\". Khoá ký webhook đã sinh lại, token SCIM cần tạo lại.");
            return 0;
        }
        catch (Lms.SharedKernel.Errors.AppException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
