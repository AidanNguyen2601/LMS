using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed record UserGroupRow(Guid Id, string Name, string? Description, UserGroupSource Source, bool IsActive, int MemberCount);
public sealed record UserGroupMemberRow(Guid UserId, string FullName, string Email, string? Department, bool IsActive);

/// <summary>
/// Nhóm người dùng tự do (VD "Nhân viên mới Q1", "Đội bán hàng miền Nam"): một người thuộc được nhiều nhóm; làm đối tượng giao đào tạo.
/// Nhóm đến từ SCIM do IdP quản lý (sửa ở IdP); nhóm tạo tay sửa trong trang Nhóm người dùng.
/// </summary>
public sealed class UserGroupService(DbContext db)
{
    public const int NameMax = 200;

    public async Task<List<UserGroupRow>> ListAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var groups = await db.Set<UserGroup>().AsNoTracking().Where(g => includeInactive || g.IsActive).OrderBy(g => g.Name).ToListAsync(ct);
        var ids = groups.Select(g => g.Id).ToList();
        var counts = await db.Set<UserGroupMember>().Where(m => ids.Contains(m.GroupId)).GroupBy(m => m.GroupId)
            .Select(x => new { x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return groups.Select(g => new UserGroupRow(g.Id, g.Name, g.Description, g.Source, g.IsActive, counts.GetValueOrDefault(g.Id))).ToList();
    }

    public async Task<UserGroup> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<UserGroup>().AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw new NotFoundException("nhóm người dùng");

    public Task<List<UserGroupMemberRow>> MembersAsync(Guid groupId, CancellationToken ct = default) =>
        (from m in db.Set<UserGroupMember>() join u in db.Set<User>() on m.UserId equals u.Id
         where m.GroupId == groupId orderby u.FullName
         select new UserGroupMemberRow(u.Id, u.FullName, u.Email, u.Department != null ? u.Department.Name : null, u.Status == UserStatus.Active)).ToListAsync(ct);

    public async Task<UserGroup?> FindByNameAsync(string name, CancellationToken ct = default)
    {
        var key = name.Trim().ToLower();
        return await db.Set<UserGroup>().OrderByDescending(g => g.IsActive).FirstOrDefaultAsync(g => g.Name.ToLower() == key, ct);
    }

    /// <summary>Tạo/sửa nhóm. Tên không trùng với nhóm đang dùng khác. Nhóm từ SCIM chỉ sửa được qua SCIM (allowScim).</summary>
    public async Task<UserGroup> SaveAsync(Guid? id, string name, string? description, CancellationToken ct = default, UserGroupSource source = UserGroupSource.Manual, bool allowScim = false)
    {
        name = (name ?? "").Trim();
        new Guard().NotEmpty(name, "name", "Tên nhóm").MaxLength(name, NameMax, "name", "Tên nhóm").MaxLength(description, 1000, "description", "Mô tả").ThrowIfInvalid();
        var key = name.ToLower();
        if (await db.Set<UserGroup>().AnyAsync(g => g.Id != id && g.IsActive && g.Name.ToLower() == key, ct)) throw new ValidationException($"Nhóm \"{name}\" đã tồn tại.");
        var group = id is { } gid ? await db.Set<UserGroup>().FirstOrDefaultAsync(g => g.Id == gid, ct) ?? throw new NotFoundException("nhóm người dùng") : new UserGroup { Source = source };
        if (group.Source == UserGroupSource.Scim && !allowScim) throw new ValidationException("Nhóm đồng bộ từ SCIM chỉ sửa được ở IdP.");
        group.Name = name;
        group.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (id is null) db.Add(group);
        await db.SaveChangesAsync(ct);
        return group;
    }

    public async Task SetActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        var g = await db.Set<UserGroup>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("nhóm người dùng");
        if (active && await db.Set<UserGroup>().AnyAsync(x => x.Id != id && x.IsActive && x.Name.ToLower() == g.Name.ToLower(), ct))
            throw new ValidationException($"Nhóm \"{g.Name}\" đã tồn tại.");
        g.IsActive = active;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Xoá nhóm tạo tay (thành viên xoá theo). Đợt giao đang dùng nhóm sẽ không còn ai từ điều kiện này.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var g = await db.Set<UserGroup>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("nhóm người dùng");
        if (g.Source == UserGroupSource.Scim) throw new ValidationException("Nhóm đồng bộ từ SCIM chỉ xoá được ở IdP.");
        db.Remove(g);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Thêm thành viên (bỏ qua người đã có hoặc id không thuộc doanh nghiệp); replace = true thì người không có trong danh sách bị bỏ ra.</summary>
    public async Task SetMembersAsync(Guid groupId, IEnumerable<Guid> userIds, bool replace, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        var valid = await db.Set<User>().Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
        var current = await db.Set<UserGroupMember>().Where(m => m.GroupId == groupId).ToListAsync(ct);
        foreach (var uid in valid.Where(u => current.All(m => m.UserId != u))) db.Add(new UserGroupMember { GroupId = groupId, UserId = uid });
        if (replace) db.RemoveRange(current.Where(m => !valid.Contains(m.UserId)));
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveMembersAsync(Guid groupId, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        db.RemoveRange(await db.Set<UserGroupMember>().Where(m => m.GroupId == groupId && ids.Contains(m.UserId)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
