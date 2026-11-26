using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Lms.Web.Pages;

[IgnoreAntiforgeryToken]
public sealed class ErrorModel : PageModel
{
    public int Code { get; private set; }
    public string Title { get; private set; } = "";
    public string Message { get; private set; } = "";

    public void OnGet(int? code, string? message) => Set(code, message);
    public void OnPost(int? code, string? message) => Set(code, message);

    private void Set(int? code, string? message)
    {
        Code = code ?? 500;
        Title = Code switch { 404 => "Không tìm thấy trang", 403 => "Bạn không có quyền truy cập", 400 => "Yêu cầu không hợp lệ", 429 => "Thao tác quá nhanh", _ => "Đã có lỗi xảy ra" };
        Message = message is { Length: > 0 and < 300 } ? message : Code switch
        {
            404 => "Trang hoặc dữ liệu bạn tìm không tồn tại hoặc đã bị xoá.",
            403 => "Liên hệ quản trị viên nếu bạn cần quyền này.",
            429 => "Vui lòng đợi một phút rồi thử lại.",
            _ => "Vui lòng thử lại sau ít phút.",
        };
    }
}
