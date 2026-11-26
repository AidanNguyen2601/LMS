using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Lms.Web.Pages;

/// <summary>Trang công khai: đối tác/nhà tuyển dụng kiểm tra chứng chỉ theo mã in trên PDF.</summary>
[EnableRateLimiting("login")]
public sealed class VerifyModel(CertificateService certificates) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    public bool Searched { get; private set; }
    public (Certificate Cert, string OrganizationName)? Result { get; private set; }

    public async Task OnGetAsync()
    {
        if (string.IsNullOrWhiteSpace(Code)) return;
        Searched = true;
        Result = await certificates.VerifyAsync(Code, HttpContext.RequestAborted);
    }
}
