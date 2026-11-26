using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed record RoleView(Guid Id, string Name, string? Description, bool IsSystem, IReadOnlySet<string> Permissions, int UserCount);

public sealed class RoleService(DbContext db)
{
    public async Task<List<RoleView>> ListAsync(CancellationToken ct = default)
    {
        var roles = await db.Set<Role>().AsNoTracking().Include(r => r.Permissions).OrderBy(r => r.Name).ToListAsync(ct);
        var ids = roles.Select(r => r.Id).ToList();
        var counts = await db.Set<UserRole>().Where(u => ids.Contains(u.RoleId)).GroupBy(u => u.RoleId)
            .Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C, ct);
        return roles.Select(r => new RoleView(r.Id, r.Name, r.Description, r.IsSystem, r.Permissions.Select(p => p.Permission).ToHashSet(), counts.GetValueOrDefault(r.Id))).ToList();
    }

    public Task<List<LookupItem>> LookupAsync(CancellationToken ct = default) =>
        db.Set<Role>().OrderBy(r => r.Name).Select(r => new LookupItem(r.Id, r.Name)).ToListAsync(ct);

    public async Task SaveAsync(Guid? id, string name, string? description, IEnumerable<string> permissions, CancellationToken ct = default)
    {
        new Guard().NotEmpty(name, "Name", "Tên vai trò").MaxLength(name, 100, "Name", "Tên vai trò").ThrowIfInvalid();
        name = name.Trim();
        if (await db.Set<Role>().AnyAsync(r => r.Name == name && r.Id != id, ct)) throw new ValidationException("Tên vai trò đã tồn tại.");
        var perms = permissions.Where(Permissions.IsKnown).ToHashSet();
        var role = id is { } e ? await db.Set<Role>().Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == e, ct) ?? throw new NotFoundException("vai trò") : new Role();
        role.Name = name;
        role.Description = description;
        // Cập nhật theo chênh lệch (không xoá rồi thêm lại cùng khoá trong một lần lưu)
        role.Permissions.RemoveAll(p => !perms.Contains(p.Permission));
        foreach (var p in perms.Where(p => role.Permissions.All(x => x.Permission != p)))
            role.Permissions.Add(new RolePermission { RoleId = role.Id, Permission = p });
        if (id is null) db.Add(role);
        await db.SaveChangesAsync(ct);
        // Quyền được cache phía Web theo SecurityStamp → đổi stamp người dùng của vai trò để áp dụng ngay
        if (id is not null)
        {
            var users = await db.Set<User>().Where(u => u.Roles.Any(r => r.RoleId == role.Id)).ToListAsync(ct);
            users.ForEach(u => u.RotateSecurityStamp());
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var role = await db.Set<Role>().FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("vai trò");
        if (role.IsSystem) throw new ValidationException("Không xoá được vai trò hệ thống.");
        if (await db.Set<UserRole>().AnyAsync(u => u.RoleId == id, ct)) throw new ValidationException("Vai trò đang được gán cho người dùng.");
        db.Remove(role);
        await db.SaveChangesAsync(ct);
    }
}
