using Lms.Infrastructure.Export;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Infrastructure;

/// <summary>Tạo file zip xuất dữ liệu doanh nghiệp vào file tạm (tự xoá khi tải xong) rồi trả về trình duyệt.</summary>
public static class TenantExportDownload
{
    public static async Task<IActionResult> CreateAsync(TenantExportService export, Guid tenantId, bool includeFiles, DateTime nowUtc, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"lms-export-{Guid.NewGuid():N}.zip");
        TenantExportResult result;
        try
        {
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                result = await export.WriteAsync(tenantId, fs, includeFiles, ct);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        var stream = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        return new FileStreamResult(stream, "application/zip") { FileDownloadName = $"du-lieu-{result.TenantCode}-{nowUtc:yyyyMMdd-HHmm}.zip" };
    }
}
