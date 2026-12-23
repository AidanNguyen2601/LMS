using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Organization.Application;

public sealed class UserService(DbContext db, IPasswordHasher hasher, IEventBus events, ITenantContext tenant)
{
    public async Task<PagedResult<UserListItem>> SearchAsync(string? q, Guid? departmentId, UserStatus? status, int page, CancellationToken ct = default)
    {
        var query = db.Set<User>().AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = $"%{q.Trim()}%";
            query = query.Where(u => EF.Functions.ILike(u.FullName, pattern) || EF.Functions.ILike(u.Email, pattern)
                                     || (u.EmployeeCode != null && EF.Functions.ILike(u.EmployeeCode, pattern)));
        }
        if (departmentId is { } d) query = query.Where(u => u.DepartmentId == d);
        if (status is { } s) query = query.Where(u => u.Status == s);
        var paged = await query.OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.Email, u.EmployeeCode, Dept = u.Department!.Name, Job = u.JobTitle!.Name, u.Status, u.LastLoginAt })
            .ToPagedAsync(page, 25, ct);
        var ids = paged.Items.Select(i => i.Id).ToList();
        var roles = await db.Set<UserRole>().Where(r => ids.Contains(r.UserId)).Select(r => new { r.UserId, r.Role!.Name }).ToListAsync(ct);
        var items = paged.Items.Select(i => new UserListItem(i.Id, i.FullName, i.Email, i.EmployeeCode, i.Dept, i.Job, i.Status, i.LastLoginAt,
            string.Join(", ", roles.Where(r => r.UserId == i.Id).Select(r => r.Name)))).ToList();
        return new PagedResult<UserListItem>(items, paged.Total, paged.Page, paged.PageSize);
    }

    /// <summary>Lưu ngôn ngữ ưa thích (nút VI/EN). Cập nhật thẳng một cột: không đụng phiên bản bản ghi, không ghi nhật ký thay đổi.</summary>
    public async Task SetLanguageAsync(Guid id, string? language, CancellationToken ct = default)
    {
        var lang = UiLanguages.Normalize(language);
        await db.Set<User>().Where(u => u.Id == id && u.PreferredLanguage != lang).ExecuteUpdateAsync(s => s.SetProperty(u => u.PreferredLanguage, lang), ct);
        // Bản ghi đang được theo dõi trong request (VD vừa tạo qua SCIM): đồng bộ giá trị, không đánh dấu là đã sửa
        if (db.Set<User>().Local.FirstOrDefault(u => u.Id == id) is { } tracked)
        {
            var p = db.Entry(tracked).Property(u => u.PreferredLanguage);
            p.CurrentValue = lang;
            p.OriginalValue = lang;
        }
    }

    public async Task<User> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<User>().Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("người dùng");

    /// <summary>Tạo người dùng. Trả về mật khẩu tạm (nếu hệ thống sinh) để hiển thị một lần cho quản trị viên.</summary>
    public async Task<(User User, string? TempPassword)> CreateAsync(UserInput input, CancellationToken ct = default)
    {
        await ValidateAsync(input, null, ct);
        var t = await db.Set<Tenant>().FirstAsync(x => x.Id == tenant.TenantId, ct);
        if (t.MaxUsers is { } max && await db.Set<User>().CountAsync(u => u.Status == UserStatus.Active, ct) >= max)
            throw new ValidationException($"Đã đạt giới hạn {max} người dùng của gói dịch vụ.");

        string? temp = null;
        var password = input.Password;
        if (string.IsNullOrWhiteSpace(password)) password = temp = PasswordPolicy.GenerateTemporary();
        else if (PasswordPolicy.Validate(password) is { Count: > 0 } errs) throw new ValidationException(string.Join(" ", errs));

        var user = new User { PasswordHash = hasher.Hash(password), MustChangePassword = temp is not null };
        Apply(user, input);
        user.Roles = input.RoleIds.Distinct().Select(r => new UserRole { UserId = user.Id, RoleId = r }).ToList();
        db.Add(user);
        var userCreated = new UserCreated(tenant.TenantId!.Value, user.Id);
        events.Stage(userCreated);
        await db.SaveChangesAsync(ct);
        await events.PublishAsync(userCreated, ct);
        return (user, temp);
    }

    public async Task UpdateAsync(Guid id, UserInput input, CancellationToken ct = default)
    {
        var user = await GetAsync(id, ct);
        if (user.AnonymizedAt is not null) throw new ValidationException("Tài khoản đã ẩn danh hoá, không sửa hoặc kích hoạt lại được.");
        await ValidateAsync(input, id, ct);
        if (input.ManagerId == id) throw new ValidationException("Người dùng không thể là quản lý của chính mình.");
        var rolesChanged = !user.Roles.Select(r => r.RoleId).ToHashSet().SetEquals(input.RoleIds);
        var statusChanged = user.Status != input.Status;
        Apply(user, input);
        if (rolesChanged)
        {
            user.Roles.RemoveAll(r => !input.RoleIds.Contains(r.RoleId));
            foreach (var r in input.RoleIds.Distinct().Where(r => user.Roles.All(x => x.RoleId != r)))
                user.Roles.Add(new UserRole { UserId = user.Id, RoleId = r });
        }
        if (rolesChanged || statusChanged) user.RotateSecurityStamp();
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> ResetPasswordAsync(Guid id, CancellationToken ct = default)
    {
        var user = await GetAsync(id, ct);
        var temp = PasswordPolicy.GenerateTemporary();
        user.PasswordHash = hasher.Hash(temp);
        user.MustChangePassword = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.RotateSecurityStamp();
        await db.SaveChangesAsync(ct);
        return temp;
    }

    /// <summary>Nhập/cập nhật nhân sự từ CSV (khớp theo email). Dùng cho đồng bộ từ hệ thống HRM.</summary>
    public async Task<UserImportResult> ImportAsync(string csv, Guid? defaultRoleId, CancellationToken ct = default)
    {
        var parsed = UserCsvImporter.Parse(csv);
        var errors = parsed.Errors.ToList();
        var depts = await db.Set<Department>().ToDictionaryAsync(d => d.Code.ToLower(), d => d.Id, ct);
        var jobs = await db.Set<JobTitle>().ToDictionaryAsync(j => j.Code.ToLower(), j => j.Id, ct);
        var existing = await db.Set<User>().ToDictionaryAsync(u => u.NormalizedEmail, ct);
        int created = 0, updated = 0;
        var newUsers = new List<User>();

        foreach (var row in parsed.Rows)
        {
            Guid? deptId = null, jobId = null;
            if (row.DepartmentCode is { } dc)
            {
                if (depts.TryGetValue(dc.ToLower(), out var d)) deptId = d;
                else errors.Add($"Dòng {row.Line}: không có phòng ban mã '{dc}'.");
            }
            if (row.JobTitleCode is { } jc)
            {
                if (jobs.TryGetValue(jc.ToLower(), out var j)) jobId = j;
                else errors.Add($"Dòng {row.Line}: không có chức danh mã '{jc}'.");
            }
            var norm = TextUtil.NormalizeEmail(row.Email);
            if (!existing.TryGetValue(norm, out var user))
            {
                user = new User { Email = row.Email, NormalizedEmail = norm, MustChangePassword = true, PasswordHash = hasher.Hash(PasswordPolicy.GenerateTemporary()) };
                if (defaultRoleId is { } rid) user.Roles.Add(new UserRole { UserId = user.Id, RoleId = rid });
                db.Add(user);
                existing[norm] = user;
                newUsers.Add(user);
                created++;
            }
            else updated++;
            user.FullName = row.FullName;
            user.EmployeeCode = row.EmployeeCode ?? user.EmployeeCode;
            user.DepartmentId = deptId ?? user.DepartmentId;
            user.JobTitleId = jobId ?? user.JobTitleId;
            user.HireDate = row.HireDate ?? user.HireDate;
            var status = row.Active ? UserStatus.Active : UserStatus.Inactive;
            if (user.Status != status) { user.Status = status; user.RotateSecurityStamp(); }
        }
        // Gán quản lý sau khi đã có đủ người dùng trong file
        foreach (var row in parsed.Rows.Where(r => r.ManagerEmail is not null))
        {
            if (existing.TryGetValue(TextUtil.NormalizeEmail(row.ManagerEmail!), out var manager))
                existing[TextUtil.NormalizeEmail(row.Email)].ManagerId = manager.Id;
            else errors.Add($"Dòng {row.Line}: không tìm thấy quản lý {row.ManagerEmail}.");
        }
        var createdEvents = newUsers.Select(u => new UserCreated(tenant.TenantId!.Value, u.Id)).ToList();
        foreach (var e in createdEvents) events.Stage(e);
        await db.SaveChangesAsync(ct);
        foreach (var e in createdEvents) await events.PublishAsync(e, ct);
        return new UserImportResult(created, updated, errors);
    }

    public Task<List<LookupItem>> LookupAsync(CancellationToken ct = default) =>
        db.Set<User>().Where(u => u.Status == UserStatus.Active).OrderBy(u => u.FullName)
            .Select(u => new LookupItem(u.Id, u.FullName + " (" + u.Email + ")")).ToListAsync(ct);

    private async Task ValidateAsync(UserInput input, Guid? id, CancellationToken ct)
    {
        var guard = new Guard()
            .NotEmpty(input.FullName, nameof(input.FullName), "Họ tên")
            .MaxLength(input.FullName, 200, nameof(input.FullName), "Họ tên")
            .Require(TextUtil.IsValidEmail(input.Email), nameof(input.Email), "Email không hợp lệ.");
        guard.ThrowIfInvalid();
        var norm = TextUtil.NormalizeEmail(input.Email);
        if (await db.Set<User>().AnyAsync(u => u.NormalizedEmail == norm && u.Id != id, ct))
            throw new ValidationException(new Dictionary<string, string[]> { [nameof(input.Email)] = ["Email đã được dùng cho tài khoản khác."] });
    }

    private static void Apply(User user, UserInput input)
    {
        user.FullName = input.FullName.Trim();
        user.Email = input.Email.Trim();
        user.NormalizedEmail = TextUtil.NormalizeEmail(input.Email);
        user.EmployeeCode = string.IsNullOrWhiteSpace(input.EmployeeCode) ? null : input.EmployeeCode.Trim();
        user.Phone = input.Phone;
        user.DepartmentId = input.DepartmentId;
        user.JobTitleId = input.JobTitleId;
        user.ManagerId = input.ManagerId;
        user.HireDate = input.HireDate;
        user.Status = input.Status;
    }
}
