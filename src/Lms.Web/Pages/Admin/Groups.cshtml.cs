using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Nhóm người dùng tự do (một người thuộc nhiều nhóm) — dùng làm đối tượng giao đào tạo. Nhóm từ SCIM chỉ xem, sửa ở IdP.</summary>
[HasPermission(Permissions.UsersManage)]
public sealed class GroupsModel(UserGroupService groups, UserService users, UserDirectory directory) : LmsPageModel
{
    /// <summary>Nhóm động: điều kiện (phòng ban, chức danh, vào làm trong N ngày).</summary>
    [BindProperty(SupportsGet = true)] public bool Dynamic { get; set; }
    [BindProperty] public Guid? RuleDepartmentId { get; set; }
    [BindProperty] public bool RuleIncludeSubDepartments { get; set; } = true;
    [BindProperty] public Guid? RuleJobTitleId { get; set; }
    [BindProperty] public int? RuleHiredWithinDays { get; set; }
    public List<LookupItem> Departments { get; private set; } = [];
    public List<LookupItem> JobTitles { get; private set; } = [];
    private DateOnly Today => DateOnly.FromDateTime(Time.ToLocal(DateTime.UtcNow));

    public Task<IActionResult> OnPostRefreshAsync() =>
        RunAndRedirectAsync(() => groups.RefreshDynamicAsync(Today, Id, Ct), "Đã cập nhật thành viên theo điều kiện.", () => RedirectToPage(new { id = Id }));
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public string Name { get; set; } = "";
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public List<Guid> UserIds { get; set; } = [];
    public List<UserGroupRow> Rows { get; private set; } = [];
    public UserGroup? Current { get; private set; }
    public List<UserGroupMemberRow> Members { get; private set; } = [];
    public List<LookupItem> Users { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        Rows = await groups.ListAsync(includeInactive: true, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
        JobTitles = await directory.JobTitlesAsync(Ct);
        if (Id is { } id)
        {
            Current = await groups.GetAsync(id, Ct);
            Members = await groups.MembersAsync(id, Ct);
            Dynamic = Current.Source == UserGroupSource.Dynamic;
            if (Request.Method == "GET")
            {
                Name = Current.Name; Description = Current.Description;
                RuleDepartmentId = Current.RuleDepartmentId; RuleIncludeSubDepartments = Current.RuleIncludeSubDepartments;
                RuleJobTitleId = Current.RuleJobTitleId; RuleHiredWithinDays = Current.RuleHiredWithinDays;
            }
            var memberIds = Members.Select(m => m.UserId).ToHashSet();
            Users = (await users.LookupAsync(Ct)).Where(u => !memberIds.Contains(u.Id)).ToList();
        }
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        UserGroup? saved = null;
        return await RunAsync(async () => saved = Dynamic
                ? await groups.SaveDynamicAsync(Id, Name, Description, new DynamicRule(RuleDepartmentId, RuleIncludeSubDepartments, RuleJobTitleId, RuleHiredWithinDays), Today, Ct)
                : await groups.SaveAsync(Id, Name, Description, Ct),
            () => RedirectToPage(new { id = saved!.Id }), "Đã lưu nhóm.", LoadAsync);
    }

    public Task<IActionResult> OnPostAddAsync() =>
        RunAndRedirectAsync(() => groups.SetMembersAsync(Id!.Value, UserIds, replace: false, Ct), "Đã thêm thành viên.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostRemoveAsync(Guid userId) =>
        RunAndRedirectAsync(() => groups.RemoveMembersAsync(Id!.Value, [userId], Ct), "Đã bỏ thành viên.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostActiveAsync(bool active) =>
        RunAndRedirectAsync(() => groups.SetActiveAsync(Id!.Value, active, Ct), active ? "Đã bật lại nhóm." : "Đã ngưng dùng nhóm.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostDeleteAsync() =>
        RunAndRedirectAsync(() => groups.DeleteAsync(Id!.Value, Ct), "Đã xoá nhóm.", () => RedirectToPage(new { id = (Guid?)null }));
}
