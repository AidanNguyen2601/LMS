using Lms.Modules.Organization.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Platform;

[PlatformAdmin]
public sealed class TenantsModel(TenantService tenants) : LmsPageModel
{
    public List<TenantListItem> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await tenants.ListAsync(Ct);

    public Task<IActionResult> OnPostCreateAsync(string code, string name, string adminEmail, string adminName, string adminPassword, int? maxUsers) =>
        RunAsync(() => tenants.CreateAsync(code, name, adminEmail, adminName, adminPassword, maxUsers, Ct), () => RedirectToPage(),
            $"Đã tạo doanh nghiệp. Quản trị đăng nhập với mã doanh nghiệp đã nhập.", OnGetAsync);

    public Task<IActionResult> OnPostUpdateAsync(Guid id, string name, bool isActive, string? hostname, int? maxUsers) =>
        RunAndRedirectAsync(() => tenants.UpdateAsync(id, name, isActive, hostname, maxUsers, Ct), "Đã cập nhật.", () => RedirectToPage());

    /// <summary>Quản trị nền tảng xuất dữ liệu một doanh nghiệp (CSV, không kèm file — file nằm trên máy chủ).</summary>
    public async Task<IActionResult> OnPostExportAsync(Guid id, [FromServices] Lms.Infrastructure.Export.TenantExportService export, [FromServices] Lms.SharedKernel.Abstractions.IClock clock)
    {
        try { return await TenantExportDownload.CreateAsync(export, id, false, clock.UtcNow, Ct); }
        catch (Lms.SharedKernel.Errors.NotFoundException ex) { FlashError = ex.Message; return RedirectToPage(); }
    }
}
