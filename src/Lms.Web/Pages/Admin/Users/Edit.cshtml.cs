using Lms.Modules.Organization.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Users;

[HasPermission(Permissions.UsersManage)]
public sealed class EditModel(UserService users, UserDirectory directory, RoleService roles, UserContextCache cache, TwoFactorService twoFactor,
    UserAnonymizer anonymizer) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public UserInput Input { get; set; } = new();
    [TempData] public string? TempPassword { get; set; }
    public bool TwoFactorEnabled { get; private set; }
    public DateTime? AnonymizedAt { get; private set; }
    public bool IsInactive { get; private set; }
    public List<LookupItem> Departments { get; private set; } = [];
    public List<LookupItem> JobTitles { get; private set; } = [];
    public List<LookupItem> Users { get; private set; } = [];
    public List<LookupItem> Roles { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        if (Id is { } id)
        {
            var u = await users.GetAsync(id, Ct);
            TwoFactorEnabled = u.TwoFactorEnabled;
            AnonymizedAt = u.AnonymizedAt;
            IsInactive = u.Status == UserStatus.Inactive;
            Input = new UserInput
            {
                FullName = u.FullName, Email = u.Email, EmployeeCode = u.EmployeeCode, Phone = u.Phone, DepartmentId = u.DepartmentId, JobTitleId = u.JobTitleId,
                ManagerId = u.ManagerId, HireDate = u.HireDate, Status = u.Status, RoleIds = u.Roles.Select(r => r.RoleId).ToList(),
            };
        }
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        Guid newId = Id ?? Guid.Empty;
        return await RunAsync(async () =>
        {
            if (Id is { } id) { await users.UpdateAsync(id, Input, Ct); cache.Invalidate(id); }
            else
            {
                var (user, temp) = await users.CreateAsync(Input, Ct);
                newId = user.Id;
                TempPassword = temp;
            }
        }, () => RedirectToPage(new { id = newId }), "Đã lưu người dùng.", LoadAsync);
    }

    /// <summary>Tắt 2FA giúp nhân viên mất điện thoại (họ đăng nhập lại bằng mật khẩu rồi tự bật lại).</summary>
    public Task<IActionResult> OnPostResetTwoFactorAsync() =>
        RunAndRedirectAsync(async () => { await twoFactor.AdminResetAsync(Id!.Value, Ct); cache.Invalidate(Id.Value); },
            "Đã tắt xác thực 2 lớp của người dùng.", () => RedirectToPage(new { id = Id }));

    /// <summary>Ẩn danh hoá người đã nghỉ việc (không hoàn tác).</summary>
    public Task<IActionResult> OnPostAnonymizeAsync() =>
        RunAndRedirectAsync(async () => { await anonymizer.AnonymizeAsync(Id!.Value, Ct); cache.Invalidate(Id.Value); },
            "Đã ẩn danh hoá người dùng.", () => RedirectToPage(new { id = Id }));

    /// <summary>Đăng xuất mọi phiên của người dùng (VD mất máy, nghi lộ mật khẩu).</summary>
    public Task<IActionResult> OnPostSignOutAllAsync([FromServices] LoginSessionService sessions) =>
        RunAndRedirectAsync(async () => { await sessions.RevokeAllAsync(Id!.Value, Ct); cache.Invalidate(Id.Value); },
            "Đã đăng xuất mọi phiên của người dùng.", () => RedirectToPage(new { id = Id }));

    public async Task<IActionResult> OnPostResetPasswordAsync()
    {
        TempPassword = await users.ResetPasswordAsync(Id!.Value, Ct);
        cache.Invalidate(Id.Value);
        Flash = "Đã đặt lại mật khẩu.";
        return RedirectToPage(new { id = Id });
    }

    private async Task LoadAsync()
    {
        Departments = await directory.DepartmentsAsync(Ct);
        JobTitles = await directory.JobTitlesAsync(Ct);
        Users = await users.LookupAsync(Ct);
        Roles = await roles.LookupAsync(Ct);
    }
}
