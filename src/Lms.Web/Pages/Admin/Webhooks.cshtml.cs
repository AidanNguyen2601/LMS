using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Webhook: gửi sự kiện (hoàn thành khoá học, cấp chứng chỉ...) sang hệ thống khác, có ký HMAC và thử lại.</summary>
[HasPermission(Permissions.SettingsManage)]
public sealed class WebhooksModel(WebhookService webhooks) : LmsPageModel
{
    [BindProperty] public string Name { get; set; } = "";
    [BindProperty(Name = "Url")] public string EndpointUrl { get; set; } = "";
    [BindProperty] public List<string> Events { get; set; } = [];
    public List<WebhookEndpoint> Endpoints { get; private set; } = [];
    public Dictionary<Guid, List<WebhookDelivery>> Recent { get; private set; } = [];
    /// <summary>Khoá ký vừa tạo/đổi — chỉ hiện một lần.</summary>
    [TempData] public string? NewSecret { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        try
        {
            var (_, secret) = await webhooks.CreateAsync(new WebhookInput(Name, EndpointUrl, Events), Ct);
            NewSecret = secret; Flash = "Đã thêm địa chỉ nhận webhook. Hãy sao chép khoá ký ngay bây giờ.";
            return RedirectToPage();
        }
        catch (Lms.SharedKernel.Errors.AppException ex) { ModelState.AddModelError("", ex.Message); await LoadAsync(); return Page(); }
    }

    public Task<IActionResult> OnPostToggleAsync(Guid id, bool active) =>
        RunAndRedirectAsync(() => webhooks.SetActiveAsync(id, active, Ct), active ? "Đã bật." : "Đã tắt.", () => RedirectToPage());

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => webhooks.DeleteAsync(id, Ct), "Đã xoá địa chỉ nhận và lịch sử gửi.", () => RedirectToPage());

    public async Task<IActionResult> OnPostRotateAsync(Guid id)
    {
        NewSecret = await webhooks.RotateSecretAsync(id, Ct); Flash = "Đã đổi khoá ký. Cập nhật khoá mới ở hệ thống nhận.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPingAsync(Guid id)
    {
        var d = await webhooks.PingAsync(id, Ct);
        if (d.Status == WebhookDeliveryStatus.Delivered) Flash = $"Gửi thử thành công (mã {d.LastStatusCode}).";
        else FlashError = "Gửi thử thất bại: " + d.LastError;
        return RedirectToPage();
    }

    public Task<IActionResult> OnPostRetryAsync(Guid deliveryId) =>
        RunAndRedirectAsync(() => webhooks.RetryAsync(deliveryId, Ct), "Đã đưa lại vào hàng đợi gửi.", () => RedirectToPage());

    private async Task LoadAsync()
    {
        Endpoints = await webhooks.ListAsync(Ct);
        foreach (var e in Endpoints) Recent[e.Id] = await webhooks.RecentAsync(e.Id, 8, Ct);
    }
}
