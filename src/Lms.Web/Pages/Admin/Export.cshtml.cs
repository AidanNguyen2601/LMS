using Lms.Infrastructure.Export;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Quản trị doanh nghiệp xuất toàn bộ dữ liệu của doanh nghiệp mình: gửi yêu cầu, job nền tạo file zip, tải trong 24 giờ.</summary>
[HasPermission(Permissions.SettingsManage)]
public sealed class ExportModel(DataExportService exports) : LmsPageModel
{
    public List<DataExport> Items { get; private set; } = [];
    public bool Busy => Items.Any(x => x.Status is DataExportStatus.Pending or DataExportStatus.Running);

    public async Task OnGetAsync() => Items = await exports.RecentAsync(10, Ct);

    public Task<IActionResult> OnPostAsync(bool includeFiles) =>
        RunAndRedirectAsync(() => exports.RequestAsync(UserId, includeFiles, Ct),
            "Đã gửi yêu cầu xuất dữ liệu. Hệ thống sẽ báo (chuông + email) khi file sẵn sàng.", () => RedirectToPage());

    public async Task<IActionResult> OnGetDownloadAsync(Guid id)
    {
        try
        {
            var (path, name) = await exports.OpenAsync(id, Ct);
            return PhysicalFile(path, "application/zip", name);
        }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; return RedirectToPage(); }
    }
}
