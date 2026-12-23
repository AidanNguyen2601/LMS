using Lms.Modules.Engagement.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Mẫu email theo doanh nghiệp: tiêu đề/nội dung từng loại email hệ thống, lời chào và chân thư chung, gửi thử.</summary>
[HasPermission(Permissions.SettingsManage)]
public sealed class EmailTemplatesModel(ITenantSettings settings, EmailComposer composer, IEmailSender email) : LmsPageModel
{
    public const int MaxLength = 2000;
    public Dictionary<string, string?> Values { get; } = [];
    public bool EmailEnabled => email.IsConfigured;

    private static IEnumerable<string> EditableKeys =>
        new[] { EmailKinds.LayoutGreeting, EmailKinds.LayoutFooter }
            .Concat(EmailKinds.All.SelectMany(k => new[] { EmailKinds.SubjectKey(k.Code), EmailKinds.BodyKey(k.Code) }))
            .SelectMany(key => new[] { key, EmailKinds.En(key) });   // kèm bản tiếng Anh

    public async Task OnGetAsync()
    {
        foreach (var key in EditableKeys) Values[key] = await settings.GetAsync(key, Ct);
    }

    public async Task<IActionResult> OnPostSaveAsync(Dictionary<string, string?> values)
    {
        await SaveAsync(values);
        Flash = "Đã lưu mẫu email.";
        return RedirectToPage(null, null, null, Request.Form["open"].ToString() is { Length: > 0 } open ? open : null);
    }

    private async Task SaveAsync(Dictionary<string, string?> values)
    {
        foreach (var key in EditableKeys)
        {
            if (!values.TryGetValue(key, out var v)) continue;
            v = v?.Trim();
            if (v?.Length > MaxLength) v = v[..MaxLength];
            await settings.SetAsync(key, string.IsNullOrEmpty(v) ? null : v, Ct);
        }
    }

    /// <summary>Lưu mẫu đang sửa rồi gửi thử tới email của người đang đăng nhập.</summary>
    public async Task<IActionResult> OnPostTestAsync(string kind, Dictionary<string, string?> values, string? lang)
    {
        await SaveAsync(values);
        var k = EmailKinds.Find(kind);
        if (k is null || !EmailEnabled || CurrentUser.Email is not { } to) { FlashError = "Không gửi thử được (chưa cấu hình email hoặc loại email không hợp lệ)."; return RedirectToPage(); }
        try
        {
            var c = await composer.ComposeAsync(k.Code, CurrentUser.FullName ?? "", $"[Gửi thử] {k.Name}",
                $"Đây là email gửi thử cho mẫu \"{k.Name}\". Nội dung mặc định của hệ thống sẽ hiện ở vị trí này.", "/", Samples, Ct, lang == "en" ? "en" : null);
            await email.SendAsync(to, c.Subject, c.Html, Ct);
            Flash = $"Đã gửi thử \"{k.Name}\" tới {to}.";
        }
        catch (Exception ex)
        {
            FlashError = "Gửi thử thất bại: " + ex.Message;
        }
        return RedirectToPage(null, null, null, k.Code.Replace('.', '-'));
    }

    /// <summary>Giá trị mẫu cho các biến khi gửi thử.</summary>
    private Dictionary<string, string?> Samples => new()
    {
        ["DotGiao"] = "An toàn thông tin bắt buộc 2026", ["BatBuoc"] = "bắt buộc", ["Han"] = Time.Date(DateTime.UtcNow.AddDays(7)),
        ["NhanVien"] = "Nguyễn Văn A", ["LopHoc"] = "Hỏi đáp An toàn thông tin", ["ThoiGian"] = Time.Format(DateTime.UtcNow.AddDays(1), "HH:mm dd/MM/yyyy"),
        ["ChungChi"] = "An toàn thông tin cho nhân viên", ["MaChungChi"] = "CERT-2026-ABCD2345", ["LyDo"] = "Cấp nhầm người",
        ["BaiThi"] = "Kiểm tra An toàn thông tin", ["KetQua"] = "85% — Đạt", ["Email"] = CurrentUser.Email, ["ThoiHan"] = "30",
    };
}
