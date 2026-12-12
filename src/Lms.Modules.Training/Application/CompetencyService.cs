using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class CompetencyInput
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record CompetencyRow(Competency Competency, int Courses, int JobTitles);
public sealed record CourseSuggestion(Guid CourseId, string Title, int GrantsLevel, bool Enrolled);
public sealed record CompetencyStatus(Competency Competency, int Required, int Assessed, int FromCourses, int Effective, int Gap, List<CourseSuggestion> Suggestions, string? Note);
public sealed record CompetencyProfile(Guid UserId, string FullName, string? JobTitle, List<CompetencyStatus> Items)
{
    public int TotalGap => Items.Sum(i => i.Gap);
}
public sealed record MatrixData(List<(Guid Id, string Name)> JobTitles, List<Competency> Competencies, Dictionary<(Guid JobTitleId, Guid CompetencyId), int> Required);
public sealed record TeamGapRow(Guid UserId, string FullName, string? JobTitle, int Gaps, int TotalGap, int Required);

/// <summary>Khung năng lực: danh mục, khoá học nâng cấp, yêu cầu theo chức danh, đánh giá của quản lý, khoảng cách và gợi ý khoá học.</summary>
public sealed class CompetencyService(DbContext db, IClock clock, UserDirectory directory)
{
    // ---------- Danh mục ----------
    public async Task<List<CompetencyRow>> ListAsync(CancellationToken ct = default)
    {
        var comps = await db.Set<Competency>().AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        var courses = await db.Set<CompetencyCourse>().AsNoTracking().GroupBy(c => c.CompetencyId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var titles = await db.Set<JobTitleCompetency>().AsNoTracking().Where(j => j.RequiredLevel > 0).GroupBy(j => j.CompetencyId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return comps.Select(c => new CompetencyRow(c, courses.GetValueOrDefault(c.Id), titles.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<Competency> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<Competency>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("năng lực");

    public async Task<Competency> SaveAsync(Guid? id, CompetencyInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Code, "Code", "Mã").MaxLength(input.Code, 50, "Code", "Mã")
            .NotEmpty(input.Name, "Name", "Tên năng lực").MaxLength(input.Name, 200, "Name", "Tên năng lực").MaxLength(input.Description, 1000, "Description", "Mô tả").ThrowIfInvalid();
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Set<Competency>().AnyAsync(c => c.Code == code && c.Id != id, ct)) throw new ValidationException("Mã năng lực đã tồn tại.");
        var c = id is { } e ? await GetAsync(e, ct) : new Competency();
        c.Code = code; c.Name = input.Name.Trim(); c.Description = input.Description?.Trim(); c.IsActive = input.IsActive;
        if (id is null) db.Add(c);
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<Dictionary<Guid, int>> CourseLinksAsync(Guid competencyId, CancellationToken ct = default) =>
        await db.Set<CompetencyCourse>().AsNoTracking().Where(c => c.CompetencyId == competencyId).ToDictionaryAsync(c => c.CourseId, c => c.GrantsLevel, ct);

    /// <summary>Đặt lại danh sách khoá học nâng cấp cho năng lực: cấp 1–5 = liên kết, 0 = bỏ liên kết.</summary>
    public async Task SetCourseLinksAsync(Guid competencyId, IReadOnlyDictionary<Guid, int> levels, CancellationToken ct = default)
    {
        await GetAsync(competencyId, ct);
        if (levels.Values.Any(l => l is < 0 or > Competency.MaxLevel)) throw new ValidationException($"Cấp độ từ 0 đến {Competency.MaxLevel}.");
        var courseIds = levels.Keys.ToList();
        var valid = (await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var existing = await db.Set<CompetencyCourse>().Where(c => c.CompetencyId == competencyId).ToListAsync(ct);
        foreach (var (courseId, level) in levels.Where(l => valid.Contains(l.Key)))
        {
            var row = existing.FirstOrDefault(x => x.CourseId == courseId);
            if (level == 0) { if (row != null) db.Remove(row); continue; }
            if (row is null) db.Add(new CompetencyCourse { CompetencyId = competencyId, CourseId = courseId, GrantsLevel = level });
            else row.GrantsLevel = level;
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- Ma trận chức danh × năng lực ----------
    public async Task<MatrixData> MatrixAsync(CancellationToken ct = default)
    {
        var titles = await db.Set<JobTitle>().AsNoTracking().Where(j => j.IsActive).OrderBy(j => j.Name).Select(j => new { j.Id, j.Name }).ToListAsync(ct);
        var comps = await db.Set<Competency>().AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Name).ToListAsync(ct);
        var req = (await db.Set<JobTitleCompetency>().AsNoTracking().ToListAsync(ct)).ToDictionary(r => (r.JobTitleId, r.CompetencyId), r => r.RequiredLevel);
        return new MatrixData(titles.Select(t => (t.Id, t.Name)).ToList(), comps, req);
    }

    /// <summary>Lưu các ô đã gửi lên (0 = không yêu cầu). Ô không gửi giữ nguyên.</summary>
    public async Task SaveMatrixAsync(IReadOnlyDictionary<(Guid JobTitleId, Guid CompetencyId), int> cells, CancellationToken ct = default)
    {
        if (cells.Values.Any(l => l is < 0 or > Competency.MaxLevel)) throw new ValidationException($"Cấp độ từ 0 đến {Competency.MaxLevel}.");
        var titleIds = (await db.Set<JobTitle>().Select(j => j.Id).ToListAsync(ct)).ToHashSet();
        var compIds = (await db.Set<Competency>().Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var existing = await db.Set<JobTitleCompetency>().ToListAsync(ct);
        foreach (var (key, level) in cells.Where(c => titleIds.Contains(c.Key.JobTitleId) && compIds.Contains(c.Key.CompetencyId)))
        {
            var row = existing.FirstOrDefault(x => x.JobTitleId == key.JobTitleId && x.CompetencyId == key.CompetencyId);
            if (level == 0) { if (row != null) db.Remove(row); continue; }
            if (row is null) db.Add(new JobTitleCompetency { JobTitleId = key.JobTitleId, CompetencyId = key.CompetencyId, RequiredLevel = level });
            else row.RequiredLevel = level;
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- Đánh giá ----------
    private async Task EnsureCanAssessAsync(Guid assessorId, bool canManageAll, Guid userId, CancellationToken ct)
    {
        if (assessorId == userId && !canManageAll) throw new ForbiddenException("Bạn không thể tự đánh giá năng lực của mình.");
        if (!canManageAll && !(await directory.GetReportIdsAsync(assessorId, ct)).Contains(userId)) throw new ForbiddenException("Bạn chỉ đánh giá được nhân viên cấp dưới.");
    }

    /// <summary>Quản lý (hoặc bộ phận đào tạo) đánh giá cấp độ hiện tại của nhân viên. Cấp 0 = xoá đánh giá.</summary>
    public async Task AssessAsync(Guid assessorId, bool canManageAll, Guid userId, Guid competencyId, int level, string? note, CancellationToken ct = default)
    {
        if (level is < 0 or > Competency.MaxLevel) throw new ValidationException($"Cấp độ từ 0 đến {Competency.MaxLevel}.");
        if (note?.Length > 500) throw new ValidationException("Ghi chú tối đa 500 ký tự.");
        await EnsureCanAssessAsync(assessorId, canManageAll, userId, ct);
        await GetAsync(competencyId, ct);
        var row = await db.Set<UserCompetency>().FirstOrDefaultAsync(u => u.UserId == userId && u.CompetencyId == competencyId, ct);
        if (level == 0) { if (row != null) db.Remove(row); }
        else
        {
            if (row is null) db.Add(row = new UserCompetency { UserId = userId, CompetencyId = competencyId });
            row.Level = level; row.AssessedBy = assessorId; row.AssessedAt = clock.UtcNow; row.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- Hồ sơ năng lực và khoảng cách ----------
    public async Task<CompetencyProfile> ProfileAsync(Guid userId, CancellationToken ct = default) => await ProfileAsync(userId, null, ct);

    /// <summary>asJobTitleId: tính khoảng cách so với chức danh khác chức danh hiện tại (chức danh đích của kế nhiệm).</summary>
    public async Task<CompetencyProfile> ProfileAsync(Guid userId, Guid? asJobTitleId, CancellationToken ct = default)
    {
        var user = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        var now = clock.UtcNow;
        var required = (asJobTitleId ?? user.JobTitleId) is { } jt
            ? await db.Set<JobTitleCompetency>().AsNoTracking().Where(r => r.JobTitleId == jt && r.RequiredLevel > 0).ToDictionaryAsync(r => r.CompetencyId, r => r.RequiredLevel, ct)
            : new Dictionary<Guid, int>();
        var assessed = await db.Set<UserCompetency>().AsNoTracking().Where(u => u.UserId == userId).ToDictionaryAsync(u => u.CompetencyId, ct);
        var ids = required.Keys.Concat(assessed.Keys).Distinct().ToList();
        var comps = await db.Set<Competency>().AsNoTracking().Where(c => ids.Contains(c.Id) && c.IsActive).OrderBy(c => c.Name).ToListAsync(ct);
        var links = await db.Set<CompetencyCourse>().AsNoTracking().Where(l => ids.Contains(l.CompetencyId)).ToListAsync(ct);
        var completed = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => c.UserId == userId && (c.ExpiresAt == null || c.ExpiresAt > now)).Select(c => c.CourseId).ToListAsync(ct)).ToHashSet();
        var enrolled = (await db.Set<Enrollment>().AsNoTracking().Where(e => e.UserId == userId).Select(e => e.CourseId).ToListAsync(ct)).ToHashSet();
        var titles = await db.Set<Course>().AsNoTracking().Where(c => links.Select(l => l.CourseId).Contains(c.Id) && c.Status == CourseStatus.Published).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var title = user.JobTitleId is { } j ? (await db.Set<JobTitle>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == j, ct))?.Name : null;

        var items = comps.Select(c =>
        {
            var req = required.GetValueOrDefault(c.Id);
            var a = assessed.TryGetValue(c.Id, out var ua) ? ua.Level : 0;
            var mine = links.Where(l => l.CompetencyId == c.Id && titles.ContainsKey(l.CourseId)).ToList();
            var fromCourses = mine.Where(l => completed.Contains(l.CourseId)).Select(l => l.GrantsLevel).DefaultIfEmpty(0).Max();
            var eff = CompetencyRules.Effective(a, [fromCourses]);
            var sug = CompetencyRules.Suggest(mine.Select(l => new CompetencyRules.CourseOption(l.CourseId, l.GrantsLevel)), req, eff, completed)
                .Select(s => new CourseSuggestion(s.CourseId, titles[s.CourseId], s.GrantsLevel, enrolled.Contains(s.CourseId))).ToList();
            return new CompetencyStatus(c, req, a, fromCourses, eff, CompetencyRules.Gap(req, eff), sug, ua?.Note);
        }).ToList();
        return new CompetencyProfile(userId, user.FullName, title, items);
    }

    /// <summary>Khoảng cách năng lực của nhân viên cấp dưới (hoặc toàn công ty nếu có quyền quản lý đào tạo), sắp theo tổng khoảng cách giảm dần.</summary>
    public async Task<List<TeamGapRow>> TeamGapsAsync(Guid managerId, bool canManageAll, CancellationToken ct = default)
    {
        var users = canManageAll ? await directory.GetAllAsync(true, ct) : await directory.GetManyAsync(await directory.GetReportIdsAsync(managerId, ct), ct);
        users = users.Where(u => u.IsActive && u.Id != managerId).ToList();
        var now = clock.UtcNow;
        var userIds = users.Select(u => u.Id).ToList();
        var required = (await db.Set<JobTitleCompetency>().AsNoTracking().Where(r => r.RequiredLevel > 0).ToListAsync(ct)).GroupBy(r => r.JobTitleId).ToDictionary(g => g.Key, g => g.ToList());
        var activeComps = (await db.Set<Competency>().AsNoTracking().Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var assessed = (await db.Set<UserCompetency>().AsNoTracking().Where(u => userIds.Contains(u.UserId)).ToListAsync(ct)).GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.CompetencyId, x => x.Level));
        var links = (await db.Set<CompetencyCourse>().AsNoTracking().ToListAsync(ct)).GroupBy(l => l.CompetencyId).ToDictionary(g => g.Key, g => g.ToList());
        var done = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => userIds.Contains(c.UserId) && (c.ExpiresAt == null || c.ExpiresAt > now)).Select(c => new { c.UserId, c.CourseId }).ToListAsync(ct))
            .GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.CourseId).ToHashSet());
        var titleNames = await db.Set<JobTitle>().AsNoTracking().ToDictionaryAsync(j => j.Id, j => j.Name, ct);

        var rows = new List<TeamGapRow>();
        foreach (var u in users)
        {
            var reqs = (u.JobTitleId is { } jt && required.TryGetValue(jt, out var rl) ? rl : []).Where(r => activeComps.Contains(r.CompetencyId)).ToList();
            var gaps = 0; var total = 0;
            foreach (var r in reqs)
            {
                var a = assessed.GetValueOrDefault(u.Id)?.GetValueOrDefault(r.CompetencyId) ?? 0;
                var granted = links.GetValueOrDefault(r.CompetencyId)?.Where(l => done.GetValueOrDefault(u.Id)?.Contains(l.CourseId) == true).Select(l => l.GrantsLevel) ?? [];
                var gap = CompetencyRules.Gap(r.RequiredLevel, CompetencyRules.Effective(a, granted));
                if (gap > 0) { gaps++; total += gap; }
            }
            rows.Add(new TeamGapRow(u.Id, u.FullName, u.JobTitleId is { } t ? titleNames.GetValueOrDefault(t) : null, gaps, total, reqs.Count));
        }
        return rows.OrderByDescending(r => r.TotalGap).ThenBy(r => r.FullName).ToList();
    }
}
