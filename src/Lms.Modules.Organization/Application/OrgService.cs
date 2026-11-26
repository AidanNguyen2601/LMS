using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

/// <summary>Phòng ban (dạng cây) và chức danh.</summary>
public sealed class OrgService(DbContext db)
{
    public async Task<List<DepartmentNode>> GetDepartmentTreeAsync(CancellationToken ct = default)
    {
        var depts = await db.Set<Department>().AsNoTracking().OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync(ct);
        var counts = await db.Set<User>().Where(u => u.DepartmentId != null && u.Status == UserStatus.Active)
            .GroupBy(u => u.DepartmentId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var managerIds = depts.Where(d => d.ManagerId != null).Select(d => d.ManagerId!.Value).ToList();
        var managers = await db.Set<User>().Where(u => managerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var result = new List<DepartmentNode>();
        void Walk(Guid? parent, int depth)
        {
            foreach (var d in depts.Where(x => x.ParentId == parent))
            {
                result.Add(new DepartmentNode(d.Id, d.Code, d.Name, d.ParentId, depth, counts.GetValueOrDefault(d.Id), d.IsActive,
                    d.ManagerId is { } m ? managers.GetValueOrDefault(m) : null));
                if (depth < 20) Walk(d.Id, depth + 1);
            }
        }
        Walk(null, 0);
        // Phòng ban có cha không tồn tại (dữ liệu lỗi) vẫn hiển thị
        result.AddRange(depts.Where(d => result.All(r => r.Id != d.Id))
            .Select(d => new DepartmentNode(d.Id, d.Code, d.Name, d.ParentId, 0, counts.GetValueOrDefault(d.Id), d.IsActive, null)));
        return result;
    }

    public async Task<Department> SaveDepartmentAsync(Guid? id, string code, string name, Guid? parentId, Guid? managerId, bool isActive, int sortOrder, CancellationToken ct = default)
    {
        new Guard().NotEmpty(code, "Code", "Mã").NotEmpty(name, "Name", "Tên").MaxLength(code, 50, "Code", "Mã").ThrowIfInvalid();
        code = code.Trim();
        if (await db.Set<Department>().AnyAsync(d => d.Code == code && d.Id != id, ct)) throw new ValidationException($"Mã phòng ban '{code}' đã tồn tại.");
        var dept = id is { } existing ? await db.Set<Department>().FirstOrDefaultAsync(d => d.Id == existing, ct) ?? throw new NotFoundException("phòng ban") : new Department();
        if (parentId is { } p && id is { } self)
        {
            // Chống vòng lặp: cha mới không được là chính nó hoặc con cháu của nó
            var parents = await db.Set<Department>().ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);
            Guid? cur = p;
            for (var i = 0; cur is not null && i < 50; i++)
            {
                if (cur == self) throw new ValidationException("Phòng ban cha không hợp lệ (tạo vòng lặp).");
                cur = parents.GetValueOrDefault(cur.Value);
            }
        }
        dept.Code = code; dept.Name = name.Trim(); dept.ParentId = parentId; dept.ManagerId = managerId; dept.IsActive = isActive; dept.SortOrder = sortOrder;
        if (id is null) db.Add(dept);
        await db.SaveChangesAsync(ct);
        return dept;
    }

    public async Task DeleteDepartmentAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<Department>().AnyAsync(d => d.ParentId == id, ct)) throw new ValidationException("Phòng ban còn phòng ban con.");
        if (await db.Set<User>().AnyAsync(u => u.DepartmentId == id, ct)) throw new ValidationException("Phòng ban còn nhân viên, hãy chuyển nhân viên trước.");
        var d = await db.Set<Department>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("phòng ban");
        db.Remove(d);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<JobTitle>> GetJobTitlesAsync(CancellationToken ct = default) =>
        db.Set<JobTitle>().AsNoTracking().OrderBy(j => j.Name).ToListAsync(ct);

    public async Task SaveJobTitleAsync(Guid? id, string code, string name, bool isActive, CancellationToken ct = default)
    {
        new Guard().NotEmpty(code, "Code", "Mã").NotEmpty(name, "Name", "Tên").ThrowIfInvalid();
        code = code.Trim();
        if (await db.Set<JobTitle>().AnyAsync(j => j.Code == code && j.Id != id, ct)) throw new ValidationException($"Mã chức danh '{code}' đã tồn tại.");
        var job = id is { } e ? await db.Set<JobTitle>().FirstOrDefaultAsync(j => j.Id == e, ct) ?? throw new NotFoundException("chức danh") : new JobTitle();
        job.Code = code; job.Name = name.Trim(); job.IsActive = isActive;
        if (id is null) db.Add(job);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteJobTitleAsync(Guid id, CancellationToken ct = default)
    {
        if (await db.Set<User>().AnyAsync(u => u.JobTitleId == id, ct)) throw new ValidationException("Chức danh đang được gán cho nhân viên.");
        var j = await db.Set<JobTitle>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("chức danh");
        db.Remove(j);
        await db.SaveChangesAsync(ct);
    }
}
