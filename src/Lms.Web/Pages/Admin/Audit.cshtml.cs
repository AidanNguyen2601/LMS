using Lms.Infrastructure.Persistence;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.AuditView)]
public sealed class AuditModel(AuditQueryService audit, AuditRetentionService retention) : LmsPageModel
{
    public List<AuditArchiveFile> Archives { get; private set; } = [];

    /// <summary>Tải file lưu kho nhật ký cũ (tên file trong thư mục lưu kho của doanh nghiệp).</summary>
    public IActionResult OnGetArchive(string name) =>
        retention.FilePath(name) is { } path ? PhysicalFile(path, "application/gzip", name) : NotFound();

    [BindProperty(SupportsGet = true)] public string? EntityType { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    public List<AuditRow> Rows { get; private set; } = [];
    public List<string> Types { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Types = await audit.EntityTypesAsync(Ct);
        Archives = retention.Files();
        Rows = await audit.SearchAsync(EntityType, null, From is { } f ? Time.ToUtc(f.Date) : null, 200, Ct);
    }
}
