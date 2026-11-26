using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Users;

[HasPermission(Permissions.UsersManage)]
public sealed class IndexModel(UserService users, UserDirectory directory) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? DepartmentId { get; set; }
    [BindProperty(SupportsGet = true)] public UserStatus? Status { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public PagedResult<UserListItem> Result { get; private set; } = new([], 0, 1, 25);
    public List<LookupItem> Departments { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Departments = await directory.DepartmentsAsync(Ct);
        Result = await users.SearchAsync(Q, DepartmentId, Status, PageNo, Ct);
    }
}
