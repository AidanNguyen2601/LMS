using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Quản lý chứng chỉ đã cấp: tìm kiếm, thu hồi (có lý do), khôi phục. Không xoá chứng chỉ (dữ liệu lịch sử).</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class CertificatesModel(CertificateService certificates) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    /// <summary>"valid" | "revoked" | null (tất cả).</summary>
    [BindProperty(SupportsGet = true)] public string? State { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public PagedResult<Lms.Modules.Assessment.Domain.Certificate> Result { get; private set; } = null!;

    public async Task OnGetAsync() =>
        Result = await certificates.SearchAsync(Q, State switch { "valid" => false, "revoked" => true, _ => null }, PageNo, Ct, State == "expiring" ? 60 : null);

    public Task<IActionResult> OnPostRevokeAsync(Guid id, string? reason) =>
        RunAndRedirectAsync(() => certificates.RevokeAsync(id, reason ?? "", Ct), "Đã thu hồi chứng chỉ và thông báo cho người nhận.", Back);

    public Task<IActionResult> OnPostRestoreAsync(Guid id) =>
        RunAndRedirectAsync(() => certificates.RestoreAsync(id, Ct), "Đã khôi phục chứng chỉ.", Back);
}
