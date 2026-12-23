using Lms.Modules.Organization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

/// <summary>Cổng đọc thông tin nhân sự cho các module khác (Đào tạo, Báo cáo, Thông báo) — chỉ đọc.</summary>
public sealed class UserDirectory(DbContext db)
{
    public Task<List<UserOrgInfo>> GetAllAsync(bool activeOnly = true, CancellationToken ct = default) =>
        Query(db.Set<User>().Where(u => !activeOnly || u.Status == UserStatus.Active)).ToListAsync(ct);

    public Task<List<UserOrgInfo>> GetManyAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        return Query(db.Set<User>().Where(u => list.Contains(u.Id))).ToListAsync(ct);
    }

    public Task<UserOrgInfo?> GetAsync(Guid id, CancellationToken ct = default) =>
        Query(db.Set<User>().Where(u => u.Id == id)).FirstOrDefaultAsync(ct);

    /// <summary>Nhân viên cấp dưới trực tiếp và gián tiếp (tối đa 10 cấp).</summary>
    public async Task<List<Guid>> GetReportIdsAsync(Guid managerId, CancellationToken ct = default)
    {
        var pairs = await db.Set<User>().Where(u => u.ManagerId != null).Select(u => new { u.Id, u.ManagerId }).ToListAsync(ct);
        var result = new HashSet<Guid>();
        var frontier = new List<Guid> { managerId };
        for (var level = 0; level < 10 && frontier.Count > 0; level++)
        {
            frontier = pairs.Where(p => frontier.Contains(p.ManagerId!.Value) && result.Add(p.Id)).Select(p => p.Id).ToList();
        }
        result.Remove(managerId);
        return result.ToList();
    }

    public Task<Dictionary<Guid, Guid?>> GetDepartmentParentsAsync(CancellationToken ct = default) =>
        db.Set<Department>().ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);

    /// <summary>Người dùng đang hoạt động có quyền (qua vai trò) — VD gửi thông báo cho người duyệt.</summary>
    public async Task<List<Guid>> UsersWithPermissionAsync(string permission, CancellationToken ct = default)
    {
        var roleIds = db.Set<Role>().Where(r => r.Permissions.Any(p => p.Permission == permission)).Select(r => r.Id);
        return await db.Set<User>().Where(u => u.Status == UserStatus.Active && u.Roles.Any(ur => roleIds.Contains(ur.RoleId))).Select(u => u.Id).ToListAsync(ct);
    }

    public Task<List<LookupItem>> DepartmentsAsync(CancellationToken ct = default) =>
        db.Set<Department>().Where(d => d.IsActive).OrderBy(d => d.Name).Select(d => new LookupItem(d.Id, d.Name)).ToListAsync(ct);

    /// <summary>Nhóm người dùng đang dùng (chọn làm đối tượng giao đào tạo).</summary>
    public Task<List<LookupItem>> GroupsAsync(CancellationToken ct = default) =>
        db.Set<UserGroup>().Where(g => g.IsActive).OrderBy(g => g.Name).Select(g => new LookupItem(g.Id, g.Name)).ToListAsync(ct);

    /// <summary>Thành viên của các nhóm đang dùng (nhóm ngưng dùng → không ai).</summary>
    public async Task<Dictionary<Guid, HashSet<Guid>>> GroupMembersAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default)
    {
        var ids = groupIds.Distinct().ToList();
        var rows = await (from m in db.Set<UserGroupMember>() join g in db.Set<UserGroup>() on m.GroupId equals g.Id
                          where ids.Contains(m.GroupId) && g.IsActive select new { m.GroupId, m.UserId }).ToListAsync(ct);
        return ids.ToDictionary(id => id, id => rows.Where(r => r.GroupId == id).Select(r => r.UserId).ToHashSet());
    }

    /// <summary>Doanh nghiệp đông người (quá ngưỡng này): ô chọn người dùng đổi thành ô nhập email để trang không phình to.</summary>
    public const int PickerLimit = 300;

    public Task<int> ActiveCountAsync(CancellationToken ct = default) => db.Set<User>().CountAsync(u => u.Status == UserStatus.Active, ct);

    public async Task<List<string>> EmailsOfAsync(IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] : await db.Set<User>().Where(u => list.Contains(u.Id)).OrderBy(u => u.Email).Select(u => u.Email).ToListAsync(ct);
    }

    /// <summary>Danh sách email (mỗi dòng, hoặc cách nhau dấu phẩy/chấm phẩy) → người dùng; email không có trong doanh nghiệp → ValidationException.</summary>
    public async Task<List<Guid>> ResolveEmailsAsync(string? text, CancellationToken ct = default)
    {
        var emails = (text ?? "").Split(['\n', '\r', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (emails.Count == 0) return [];
        var norms = emails.Select(Lms.SharedKernel.Text.TextUtil.NormalizeEmail).ToList();
        var found = await db.Set<User>().Where(u => norms.Contains(u.NormalizedEmail)).Select(u => new { u.Id, u.NormalizedEmail }).ToListAsync(ct);
        var unknown = emails.Where(e => found.All(f => f.NormalizedEmail != Lms.SharedKernel.Text.TextUtil.NormalizeEmail(e))).ToList();
        if (unknown.Count > 0) throw new Lms.SharedKernel.Errors.ValidationException("Không tìm thấy người dùng có email: " + string.Join(", ", unknown.Take(10)) + (unknown.Count > 10 ? "..." : ""));
        return found.Select(f => f.Id).ToList();
    }

    public Task<List<LookupItem>> JobTitlesAsync(CancellationToken ct = default) =>
        db.Set<JobTitle>().Where(d => d.IsActive).OrderBy(d => d.Name).Select(d => new LookupItem(d.Id, d.Name)).ToListAsync(ct);

    private static IQueryable<UserOrgInfo> Query(IQueryable<User> q) =>
        q.Select(u => new UserOrgInfo(u.Id, u.FullName, u.Email, u.DepartmentId, u.JobTitleId, u.ManagerId, u.HireDate,
            u.Status == UserStatus.Active, u.Department != null ? u.Department.Name : null, u.EmployeeCode, u.PreferredLanguage));

    /// <summary>Ngôn ngữ ưa thích của người nhận (null = tiếng Việt).</summary>
    public Task<string?> LanguageAsync(Guid id, CancellationToken ct = default) =>
        db.Set<User>().Where(u => u.Id == id).Select(u => u.PreferredLanguage).FirstOrDefaultAsync(ct);
}
