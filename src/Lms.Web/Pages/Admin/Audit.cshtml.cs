using Lms.Infrastructure.Persistence;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

[HasPermission(Permissions.AuditView)]
public sealed class AuditModel(AuditQueryService audit) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? EntityType { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    public List<AuditRow> Rows { get; private set; } = [];
    public List<string> Types { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Types = await audit.EntityTypesAsync(Ct);
        Rows = await audit.SearchAsync(EntityType, null, From is { } f ? Time.ToUtc(f.Date) : null, 200, Ct);
    }
}
