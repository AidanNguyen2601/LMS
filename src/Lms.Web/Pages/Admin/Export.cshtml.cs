using Lms.Infrastructure.Export;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Quản trị doanh nghiệp tải toàn bộ dữ liệu của doanh nghiệp mình (zip gồm CSV từng bảng, tuỳ chọn kèm file đã tải lên).</summary>
[HasPermission(Permissions.SettingsManage)]
public sealed class ExportModel(TenantExportService export, ITenantContext tenant, IClock clock) : LmsPageModel
{
    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(bool includeFiles)
    {
        if (tenant.TenantId is not { } tid) return Forbid();
        try { return await TenantExportDownload.CreateAsync(export, tid, includeFiles, clock.UtcNow, Ct); }
        catch (Lms.SharedKernel.Errors.ValidationException ex) { FlashError = ex.Message; return RedirectToPage(); }
    }
}
