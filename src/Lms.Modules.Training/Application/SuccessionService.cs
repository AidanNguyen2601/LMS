using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public enum SuccessionCoverage { Covered, NotReady, NoSuccessor }

/// <summary>Luật kế nhiệm (thuần).</summary>
public static class SuccessionRules
{
    /// <summary>% năng lực yêu cầu đã đạt (null nếu chức danh chưa có năng lực yêu cầu).</summary>
    public static int? MatchPercent(int met, int total) => total <= 0 ? null : (int)Math.Round(100.0 * met / total);

    /// <summary>Độ phủ người kế nhiệm: chưa có ai / có nhưng chưa ai sẵn sàng ngay / đã có người sẵn sàng ngay.
    /// Vị trí quan trọng cao cần tối thiểu 2 ứng viên, trong đó ít nhất 1 sẵn sàng ngay.</summary>
    public static SuccessionCoverage Coverage(SuccessionCriticality criticality, IReadOnlyCollection<SuccessionReadiness> candidates)
    {
        if (candidates.Count == 0) return SuccessionCoverage.NoSuccessor;
        if (!candidates.Contains(SuccessionReadiness.ReadyNow)) return SuccessionCoverage.NotReady;
        return criticality == SuccessionCriticality.High && candidates.Count < 2 ? SuccessionCoverage.NotReady : SuccessionCoverage.Covered;
    }

    public static string ReadinessName(SuccessionReadiness r) => r switch
    {
        SuccessionReadiness.ReadyNow => "Sẵn sàng ngay",
        SuccessionReadiness.OneToTwoYears => "Sau 1–2 năm",
        _ => "Sau từ 3 năm"
    };
}

public sealed class SuccessionInput
{
    public string Title { get; set; } = "";
    public Guid JobTitleId { get; set; }
    public Guid? IncumbentId { get; set; }
    public SuccessionCriticality Criticality { get; set; } = SuccessionCriticality.Medium;
    public string? Notes { get; set; }
    public uint? Version { get; set; }
}

public sealed record SuccessionRow(Guid Id, string Title, string JobTitle, string? Incumbent, SuccessionCriticality Criticality, int Candidates, int ReadyNow, SuccessionCoverage Coverage);
public sealed record CandidateRow(Guid Id, Guid UserId, string FullName, string? Department, SuccessionReadiness Readiness, int? MatchPercent, int Gaps, string? Note);
public sealed record SuggestedRow(Guid UserId, string FullName, string? Department, int? MatchPercent, int Gaps);
public sealed record SuccessionDetail(SuccessionPlan Plan, string JobTitle, string? Incumbent, SuccessionCoverage Coverage, int RequiredCompetencies, List<CandidateRow> Candidates, List<SuggestedRow> Suggestions);

/// <summary>Kế hoạch kế nhiệm: vị trí then chốt, ứng viên kế nhiệm, mức sẵn sàng và khoảng cách năng lực so với chức danh đích. Dữ liệu nhạy cảm: chỉ bộ phận đào tạo/nhân sự xem.</summary>
public sealed class SuccessionService(DbContext db, IClock clock, UserDirectory directory)
{
    public async Task<List<SuccessionRow>> ListAsync(CancellationToken ct = default)
    {
        var plans = await db.Set<SuccessionPlan>().AsNoTracking().ToListAsync(ct);
        var cands = (await db.Set<SuccessionCandidate>().AsNoTracking().ToListAsync(ct)).GroupBy(c => c.PlanId).ToDictionary(g => g.Key, g => g.Select(c => c.Readiness).ToList());
        var titles = await db.Set<JobTitle>().AsNoTracking().ToDictionaryAsync(j => j.Id, j => j.Name, ct);
        var users = (await directory.GetManyAsync(plans.Where(p => p.IncumbentId != null).Select(p => p.IncumbentId!.Value).Distinct(), ct)).ToDictionary(u => u.Id);
        return plans.Select(p =>
        {
            var c = cands.GetValueOrDefault(p.Id) ?? [];
            return new SuccessionRow(p.Id, p.Title, titles.GetValueOrDefault(p.JobTitleId) ?? "—", p.IncumbentId is { } i ? users.GetValueOrDefault(i)?.FullName : null,
                p.Criticality, c.Count, c.Count(x => x == SuccessionReadiness.ReadyNow), SuccessionRules.Coverage(p.Criticality, c));
        }).OrderByDescending(r => r.Coverage).ThenByDescending(r => r.Criticality).ThenBy(r => r.Title).ToList();
    }

    public async Task<SuccessionPlan> SaveAsync(Guid? id, SuccessionInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, "Title", "Tên vị trí").MaxLength(input.Title, 200, "Title", "Tên vị trí").MaxLength(input.Notes, 2000, "Notes", "Ghi chú").ThrowIfInvalid();
        if (!await db.Set<JobTitle>().AnyAsync(j => j.Id == input.JobTitleId, ct)) throw new ValidationException("Hãy chọn chức danh của vị trí.");
        if (input.IncumbentId is { } inc && await directory.GetAsync(inc, ct) is null) throw new ValidationException("Người đang giữ vị trí không tồn tại.");
        SuccessionPlan p;
        if (id is { } pid)
        {
            p = await db.Set<SuccessionPlan>().FirstOrDefaultAsync(x => x.Id == pid, ct) ?? throw new NotFoundException("vị trí kế nhiệm");
            if (input.Version is { } v && v != db.Entry(p).Property<uint>("Version").CurrentValue)
                throw new ConflictException("Vị trí này vừa được người khác cập nhật. Vui lòng tải lại trang rồi sửa.");
        }
        else db.Add(p = new SuccessionPlan());
        p.Title = input.Title.Trim(); p.JobTitleId = input.JobTitleId; p.IncumbentId = input.IncumbentId; p.Criticality = input.Criticality; p.Notes = input.Notes?.Trim();
        await db.SaveChangesAsync(ct);
        // Người đang giữ vị trí không thể đồng thời là ứng viên kế nhiệm của chính vị trí đó
        if (p.IncumbentId is { } self)
        {
            var dup = await db.Set<SuccessionCandidate>().Where(c => c.PlanId == p.Id && c.UserId == self).ToListAsync(ct);
            if (dup.Count > 0) { db.RemoveRange(dup); await db.SaveChangesAsync(ct); }
        }
        return p;
    }

    public async Task<uint> VersionOfAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<SuccessionPlan>().AsNoTracking().Where(p => p.Id == id).Select(p => EF.Property<uint>(p, "Version")).FirstOrDefaultAsync(ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Set<SuccessionPlan>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("vị trí kế nhiệm");
        db.Remove(p);   // ứng viên xoá theo (cascade)
        await db.SaveChangesAsync(ct);
    }

    public async Task AddCandidateAsync(Guid planId, Guid userId, SuccessionReadiness readiness, string? note, CancellationToken ct = default)
    {
        var p = await db.Set<SuccessionPlan>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("vị trí kế nhiệm");
        var u = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        if (!u.IsActive) throw new ValidationException("Người dùng đã ngừng hoạt động.");
        if (p.IncumbentId == userId) throw new ValidationException("Người đang giữ vị trí không thể là ứng viên kế nhiệm.");
        if (note is { Length: > 1000 }) throw new ValidationException("Ghi chú tối đa 1000 ký tự.");
        var c = await db.Set<SuccessionCandidate>().FirstOrDefaultAsync(x => x.PlanId == planId && x.UserId == userId, ct);
        if (c is null) db.Add(c = new SuccessionCandidate { PlanId = planId, UserId = userId });
        c.Readiness = readiness; c.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveCandidateAsync(Guid planId, Guid candidateId, CancellationToken ct = default)
    {
        var c = await db.Set<SuccessionCandidate>().FirstOrDefaultAsync(x => x.Id == candidateId && x.PlanId == planId, ct) ?? throw new NotFoundException("ứng viên");
        db.Remove(c);
        await db.SaveChangesAsync(ct);
    }

    public async Task<SuccessionDetail> DetailAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Set<SuccessionPlan>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("vị trí kế nhiệm");
        var cands = await db.Set<SuccessionCandidate>().AsNoTracking().Where(c => c.PlanId == id).ToListAsync(ct);
        var all = (await directory.GetAllAsync(true, ct)).Where(u => u.IsActive && u.Id != p.IncumbentId).ToList();
        var match = await MatchAsync(p.JobTitleId, all.Select(u => u.Id).ToList(), ct);
        var byId = all.ToDictionary(u => u.Id);
        var inc = p.IncumbentId is { } i ? (await directory.GetAsync(i, ct))?.FullName : null;
        var title = await db.Set<JobTitle>().AsNoTracking().Where(j => j.Id == p.JobTitleId).Select(j => j.Name).FirstOrDefaultAsync(ct) ?? "—";

        var rows = cands.Select(c =>
        {
            var u = byId.GetValueOrDefault(c.UserId);
            var (met, total, gaps) = match.GetValueOrDefault(c.UserId);
            return new CandidateRow(c.Id, c.UserId, u?.FullName ?? "(đã ngừng hoạt động)", u?.DepartmentName, c.Readiness, SuccessionRules.MatchPercent(met, total), gaps, c.Note);
        }).OrderBy(r => r.Readiness).ThenByDescending(r => r.MatchPercent ?? -1).ToList();

        var taken = cands.Select(c => c.UserId).ToHashSet();
        var suggestions = all.Where(u => !taken.Contains(u.Id)).Select(u =>
        {
            var (met, total, gaps) = match.GetValueOrDefault(u.Id);
            return new SuggestedRow(u.Id, u.FullName, u.DepartmentName, SuccessionRules.MatchPercent(met, total), gaps);
        }).Where(s => s.MatchPercent is not null).OrderByDescending(s => s.MatchPercent).ThenBy(s => s.FullName).Take(8).ToList();

        var required = match.Values.Select(v => v.Total).DefaultIfEmpty(0).Max();
        return new SuccessionDetail(p, title, inc, SuccessionRules.Coverage(p.Criticality, cands.Select(c => c.Readiness).ToList()), required, rows, suggestions);
    }

    /// <summary>Với mỗi người: số năng lực đã đạt, tổng năng lực yêu cầu và số năng lực còn thiếu so với chức danh đích (theo mức hiệu lực: đánh giá hoặc khoá đã hoàn thành).</summary>
    private async Task<Dictionary<Guid, (int Met, int Total, int Gaps)>> MatchAsync(Guid jobTitleId, List<Guid> userIds, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var activeComps = (await db.Set<Competency>().AsNoTracking().Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var required = (await db.Set<JobTitleCompetency>().AsNoTracking().Where(r => r.JobTitleId == jobTitleId && r.RequiredLevel > 0).ToListAsync(ct)).Where(r => activeComps.Contains(r.CompetencyId)).ToList();
        var result = new Dictionary<Guid, (int, int, int)>();
        if (required.Count == 0) { foreach (var u in userIds) result[u] = (0, 0, 0); return result; }
        var compIds = required.Select(r => r.CompetencyId).ToList();
        var assessed = (await db.Set<UserCompetency>().AsNoTracking().Where(u => userIds.Contains(u.UserId) && compIds.Contains(u.CompetencyId)).ToListAsync(ct))
            .GroupBy(u => u.UserId).ToDictionary(g => g.Key, g => g.ToDictionary(x => x.CompetencyId, x => x.Level));
        var links = (await db.Set<CompetencyCourse>().AsNoTracking().Where(l => compIds.Contains(l.CompetencyId)).ToListAsync(ct)).GroupBy(l => l.CompetencyId).ToDictionary(g => g.Key, g => g.ToList());
        var done = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => userIds.Contains(c.UserId) && (c.ExpiresAt == null || c.ExpiresAt > now)).Select(c => new { c.UserId, c.CourseId }).ToListAsync(ct))
            .GroupBy(c => c.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.CourseId).ToHashSet());
        foreach (var uid in userIds)
        {
            var met = 0;
            foreach (var r in required)
            {
                var a = assessed.GetValueOrDefault(uid)?.GetValueOrDefault(r.CompetencyId) ?? 0;
                var granted = links.GetValueOrDefault(r.CompetencyId)?.Where(l => done.GetValueOrDefault(uid)?.Contains(l.CourseId) == true).Select(l => l.GrantsLevel) ?? [];
                if (CompetencyRules.Gap(r.RequiredLevel, CompetencyRules.Effective(a, granted)) == 0) met++;
            }
            result[uid] = (met, required.Count, required.Count - met);
        }
        return result;
    }
}
