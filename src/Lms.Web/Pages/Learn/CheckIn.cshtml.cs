using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

/// <summary>Học viên quét QR của lớp: hiện nút xác nhận điểm danh (POST) để tránh điểm danh vô tình khi chỉ mở liên kết.</summary>
public sealed class CheckInModel(SessionService sessions) : LmsPageModel
{
    [BindProperty(SupportsGet = true, Name = "s")] public Guid SessionId { get; set; }
    [BindProperty(SupportsGet = true, Name = "c")] public string? Code { get; set; }
    public string? Title { get; private set; }

    public async Task OnGetAsync() => Title = (await sessions.GetAsync(SessionId, Ct)).Title;

    public async Task<IActionResult> OnPostAsync()
    {
        try { await sessions.CheckInAsync(UserId, SessionId, Code, Ct); Flash = "Điểm danh thành công."; }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; }
        return RedirectToPage("/Learn/Sessions");
    }
}
