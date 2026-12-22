using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Lms.Web.Infrastructure;

/// <summary>PageModel gốc: người dùng hiện tại, thông báo flash, bắt lỗi nghiệp vụ thành lỗi trên form.</summary>
public abstract class LmsPageModel : PageModel
{
    [TempData] public string? Flash { get; set; }
    [TempData] public string? FlashError { get; set; }

    protected ICurrentUser CurrentUser => HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
    protected Guid UserId => CurrentUser.RequireUserId();
    protected TenantTime Time => HttpContext.RequestServices.GetRequiredService<TenantTime>();
    protected CancellationToken Ct => HttpContext.RequestAborted;

    /// <summary>Phiên bản dữ liệu lúc mở form sửa (ô ẩn name="FormVersion"); dùng với LoadFormVersionAsync / ExpectFormVersion.</summary>
    [BindProperty] public uint? FormVersion { get; set; }

    /// <summary>Đọc phiên bản (xmin) hiện tại của bản ghi để đặt vào form sửa.</summary>
    protected async Task LoadFormVersionAsync<T>(Guid id) where T : Lms.SharedKernel.Domain.Entity
    {
        var db = HttpContext.RequestServices.GetRequiredService<Microsoft.EntityFrameworkCore.DbContext>();
        FormVersion = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.Set<T>().Where(e => e.Id == id).Select(e => (uint?)Microsoft.EntityFrameworkCore.EF.Property<uint>(e, ConcurrencyExpectations.VersionProperty)), Ct);
    }

    /// <summary>Gọi trước service lưu: người khác đã lưu sau lúc mở form → lỗi "vừa được người khác cập nhật" thay vì ghi đè.</summary>
    protected void ExpectFormVersion<T>(Guid? id) where T : class =>
        HttpContext.RequestServices.GetRequiredService<ConcurrencyExpectations>().Expect<T>(id, FormVersion);

    /// <summary>Chạy thao tác; lỗi nghiệp vụ → hiện trên form (trả về Page), thành công → redirect với thông báo.</summary>
    protected async Task<IActionResult> RunAsync(Func<Task> action, Func<IActionResult> onSuccess, string? successMessage = null, Func<Task>? reload = null)
    {
        try
        {
            await action();
            if (successMessage is not null) Flash = successMessage;
            return onSuccess();
        }
        catch (ValidationException ex)
        {
            foreach (var (field, messages) in ex.Errors)
                foreach (var m in messages) ModelState.AddModelError(field, m);
        }
        catch (AppException ex)
        {
            ModelState.AddModelError("", ex.Message);
        }
        if (reload is not null) await reload();
        return Page();
    }

    /// <summary>Thao tác nhanh (xoá, đổi trạng thái): lỗi hiện thành thông báo đỏ rồi quay về trang.</summary>
    protected async Task<IActionResult> RunAndRedirectAsync(Func<Task> action, string successMessage, Func<IActionResult> redirect)
    {
        try
        {
            await action();
            Flash = successMessage;
        }
        catch (AppException ex)
        {
            FlashError = ex.Message;
        }
        return redirect();
    }

    protected IActionResult Back() => Redirect(Request.Headers.Referer.ToString() is { Length: > 0 } r && Url.IsLocalUrl(new Uri(r).PathAndQuery) ? new Uri(r).PathAndQuery : "/");
}
