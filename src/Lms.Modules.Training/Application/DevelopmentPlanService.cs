using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class GoalInput
{
    public string Title { get; set; } = "";
    public Guid? CompetencyId { get; set; }
    public Guid? CourseId { get; set; }
    public DateOnly? TargetDate { get; set; }
    public string? Note { get; set; }
}

public sealed record GoalView(DevelopmentGoal Goal, string? CourseTitle, string? CompetencyName, bool CourseCompleted, DevelopmentGoalStatus EffectiveStatus);
public sealed record DevelopmentView(DevelopmentPlan Plan, string OwnerName, List<GoalView> Goals)
{
    public int Done => Goals.Count(g => g.EffectiveStatus == DevelopmentGoalStatus.Done);
    public int Active => Goals.Count(g => g.EffectiveStatus != DevelopmentGoalStatus.Cancelled);
}

/// <summary>Kế hoạch phát triển cá nhân (IDP): mục tiêu theo năm, gợi ý từ khoảng cách năng lực, gửi quản lý duyệt, tiến độ tự cập nhật theo khoá học.</summary>
public sealed class DevelopmentPlanService(DbContext db, IClock clock, UserDirectory directory, INotificationService notifications, CompetencyService competencies)
{
    public async Task<DevelopmentPlan> GetOrCreateAsync(Guid userId, int year, CancellationToken ct = default)
    {
        if (year is < 2000 or > 2100) throw new ValidationException("Năm không hợp lệ.");
        var p = await db.Set<DevelopmentPlan>().Include(x => x.Goals).FirstOrDefaultAsync(x => x.UserId == userId && x.Year == year, ct);
        if (p is not null) return p;
        db.Add(p = new DevelopmentPlan { UserId = userId, Year = year });
        await db.SaveChangesAsync(ct);
        return p;
    }

    private async Task<DevelopmentPlan> OwnedAsync(Guid userId, Guid planId, CancellationToken ct) =>
        await db.Set<DevelopmentPlan>().Include(x => x.Goals).FirstOrDefaultAsync(x => x.Id == planId && x.UserId == userId, ct) ?? throw new NotFoundException("kế hoạch phát triển");

    private static void RequireEditable(DevelopmentPlan p)
    {
        if (p.Status is DevelopmentPlanStatus.Submitted or DevelopmentPlanStatus.Approved) throw new ValidationException("Kế hoạch đang chờ duyệt hoặc đã được duyệt, không thêm/xoá mục tiêu được.");
    }

    public async Task<DevelopmentGoal> AddGoalAsync(Guid userId, Guid planId, GoalInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Title, "Title", "Mục tiêu").MaxLength(input.Title, 300, "Title", "Mục tiêu").MaxLength(input.Note, 500, "Note", "Ghi chú").ThrowIfInvalid();
        var p = await OwnedAsync(userId, planId, ct);
        RequireEditable(p);
        if (p.Goals.Count >= 30) throw new ValidationException("Tối đa 30 mục tiêu mỗi kế hoạch.");
        if (input.CourseId is { } cid && !await db.Set<Course>().AnyAsync(c => c.Id == cid, ct)) throw new NotFoundException("khoá học");
        if (input.CompetencyId is { } kid && !await db.Set<Competency>().AnyAsync(c => c.Id == kid, ct)) throw new NotFoundException("năng lực");
        var g = new DevelopmentGoal
        {
            PlanId = p.Id, Title = input.Title.Trim(), CompetencyId = input.CompetencyId, CourseId = input.CourseId, TargetDate = input.TargetDate, Note = input.Note?.Trim(),
            SortOrder = p.Goals.Select(x => x.SortOrder).DefaultIfEmpty(0).Max() + 1,
        };
        p.Goals.Add(g);
        if (p.Status == DevelopmentPlanStatus.Rejected) p.Status = DevelopmentPlanStatus.Draft;
        await db.SaveChangesAsync(ct);
        return g;
    }

    public async Task RemoveGoalAsync(Guid userId, Guid planId, Guid goalId, CancellationToken ct = default)
    {
        var p = await OwnedAsync(userId, planId, ct);
        RequireEditable(p);
        var g = p.Goals.FirstOrDefault(x => x.Id == goalId) ?? throw new NotFoundException("mục tiêu");
        db.Remove(g);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cập nhật trạng thái/ghi chú mục tiêu (cho phép cả khi đã duyệt — đây là theo dõi tiến độ).</summary>
    public async Task UpdateProgressAsync(Guid userId, Guid planId, Guid goalId, DevelopmentGoalStatus status, string? note, CancellationToken ct = default)
    {
        if (note?.Length > 500) throw new ValidationException("Ghi chú tối đa 500 ký tự.");
        var p = await OwnedAsync(userId, planId, ct);
        var g = p.Goals.FirstOrDefault(x => x.Id == goalId) ?? throw new NotFoundException("mục tiêu");
        g.Status = status; g.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Thêm mục tiêu từ khoảng cách năng lực: mỗi năng lực còn thiếu → một mục tiêu với khoá gợi ý đầu tiên. Bỏ qua năng lực đã có mục tiêu.</summary>
    public async Task<int> AddFromGapsAsync(Guid userId, Guid planId, CancellationToken ct = default)
    {
        var p = await OwnedAsync(userId, planId, ct);
        RequireEditable(p);
        return await AddGapGoalsAsync(p, await competencies.ProfileAsync(userId, ct), ct);
    }

    /// <summary>Thêm mục tiêu theo khoảng cách so với một chức danh đích vào kế hoạch năm của người đó (dùng cho ứng viên kế nhiệm; không nêu vị trí).</summary>
    public async Task<int> AddGapsForTitleAsync(Guid userId, int year, Guid jobTitleId, CancellationToken ct = default)
    {
        var p = await GetOrCreateAsync(userId, year, ct);
        RequireEditable(p);
        var added = await AddGapGoalsAsync(p, await competencies.ProfileAsync(userId, jobTitleId, ct), ct);
        if (added > 0) await notifications.NotifyAsync(userId, "Có mục tiêu phát triển mới", $"Kế hoạch phát triển năm {year} của bạn có thêm {added} mục tiêu.", "/Learn/Development", ct: ct);
        return added;
    }

    private async Task<int> AddGapGoalsAsync(DevelopmentPlan p, CompetencyProfile profile, CancellationToken ct)
    {
        var added = 0;
        foreach (var i in profile.Items.Where(i => i.Gap > 0 && p.Goals.All(g => g.CompetencyId != i.Competency.Id)))
        {
            if (p.Goals.Count >= 30) break;
            var course = i.Suggestions.FirstOrDefault();
            p.Goals.Add(new DevelopmentGoal
            {
                PlanId = p.Id, CompetencyId = i.Competency.Id, CourseId = course?.CourseId, SortOrder = p.Goals.Select(x => x.SortOrder).DefaultIfEmpty(0).Max() + 1,
                Title = course is null ? $"Nâng năng lực \"{i.Competency.Name}\" lên cấp {i.Required}" : $"Nâng năng lực \"{i.Competency.Name}\" lên cấp {i.Required} qua khoá \"{course.Title}\"",
            });
            added++;
        }
        if (added > 0 && p.Status == DevelopmentPlanStatus.Rejected) p.Status = DevelopmentPlanStatus.Draft;
        await db.SaveChangesAsync(ct);
        return added;
    }

    public async Task SubmitAsync(Guid userId, Guid planId, CancellationToken ct = default)
    {
        var p = await OwnedAsync(userId, planId, ct);
        if (p.Status is DevelopmentPlanStatus.Submitted or DevelopmentPlanStatus.Approved) throw new ValidationException("Kế hoạch đã được gửi.");
        if (!p.Goals.Any(g => g.Status != DevelopmentGoalStatus.Cancelled)) throw new ValidationException("Thêm ít nhất một mục tiêu trước khi gửi duyệt.");
        p.Status = DevelopmentPlanStatus.Submitted; p.SubmittedAt = clock.UtcNow; p.DecisionNote = null;
        await db.SaveChangesAsync(ct);
        var user = await directory.GetAsync(userId, ct);
        if (user?.ManagerId is { } m)
            await notifications.NotifyAsync(m, "Kế hoạch phát triển cá nhân chờ duyệt", $"{user.FullName} gửi kế hoạch phát triển năm {p.Year} ({p.Goals.Count} mục tiêu).", "/Learn/Development?tab=approve", true, ct);
    }

    public async Task DecideAsync(Guid approverId, bool canManageAll, Guid planId, bool approve, string? note, CancellationToken ct = default)
    {
        var p = await db.Set<DevelopmentPlan>().FirstOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("kế hoạch phát triển");
        if (p.UserId == approverId) throw new ForbiddenException("Bạn không thể tự duyệt kế hoạch của mình.");
        if (!canManageAll && !(await directory.GetReportIdsAsync(approverId, ct)).Contains(p.UserId)) throw new ForbiddenException("Bạn chỉ duyệt được kế hoạch của nhân viên cấp dưới.");
        if (p.Status != DevelopmentPlanStatus.Submitted) throw new ValidationException("Kế hoạch này không ở trạng thái chờ duyệt.");
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new ValidationException("Nhập lý do cần chỉnh sửa.");
        p.Status = approve ? DevelopmentPlanStatus.Approved : DevelopmentPlanStatus.Rejected;
        p.DecidedBy = approverId; p.DecidedAt = clock.UtcNow; p.DecisionNote = note?.Trim();
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(p.UserId, approve ? "Kế hoạch phát triển được duyệt" : "Kế hoạch phát triển cần chỉnh sửa",
            $"Kế hoạch phát triển năm {p.Year} {(approve ? "đã được duyệt" : "cần chỉnh sửa")}.{(string.IsNullOrWhiteSpace(p.DecisionNote) ? "" : " Ghi chú: " + p.DecisionNote)}", "/Learn/Development", true, ct);
    }

    public async Task<DevelopmentView> ViewAsync(Guid planId, CancellationToken ct = default)
    {
        var p = await db.Set<DevelopmentPlan>().AsNoTracking().Include(x => x.Goals).FirstOrDefaultAsync(x => x.Id == planId, ct) ?? throw new NotFoundException("kế hoạch phát triển");
        return (await ViewsAsync([p], ct)).Single();
    }

    private async Task<List<DevelopmentView>> ViewsAsync(List<DevelopmentPlan> plans, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var userIds = plans.Select(p => p.UserId).Distinct().ToList();
        var names = (await directory.GetManyAsync(userIds, ct)).ToDictionary(u => u.Id, u => u.FullName);
        var courseIds = plans.SelectMany(p => p.Goals).Where(g => g.CourseId != null).Select(g => g.CourseId!.Value).Distinct().ToList();
        var titles = await db.Set<Course>().AsNoTracking().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var compIds = plans.SelectMany(p => p.Goals).Where(g => g.CompetencyId != null).Select(g => g.CompetencyId!.Value).Distinct().ToList();
        var compNames = await db.Set<Competency>().AsNoTracking().Where(c => compIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var done = (await db.Set<CourseCompletion>().AsNoTracking().Where(c => userIds.Contains(c.UserId) && courseIds.Contains(c.CourseId) && (c.ExpiresAt == null || c.ExpiresAt > now))
            .Select(c => new { c.UserId, c.CourseId }).ToListAsync(ct)).Select(c => (c.UserId, c.CourseId)).ToHashSet();
        return plans.Select(p => new DevelopmentView(p, names.GetValueOrDefault(p.UserId, "—"), p.Goals.OrderBy(g => g.SortOrder).Select(g =>
        {
            var completed = g.CourseId is { } c && done.Contains((p.UserId, c));
            var eff = g.Status == DevelopmentGoalStatus.Cancelled ? g.Status : completed ? DevelopmentGoalStatus.Done : g.Status;
            return new GoalView(g, g.CourseId is { } cc ? titles.GetValueOrDefault(cc) : null, g.CompetencyId is { } k ? compNames.GetValueOrDefault(k) : null, completed, eff);
        }).ToList())).ToList();
    }

    public async Task<DevelopmentView> MineAsync(Guid userId, int year, CancellationToken ct = default)
    {
        var p = await GetOrCreateAsync(userId, year, ct);
        return (await ViewsAsync([p], ct)).Single();
    }

    /// <summary>Kế hoạch chờ duyệt của nhân viên cấp dưới (hoặc tất cả nếu có quyền quản lý đào tạo).</summary>
    public async Task<List<DevelopmentView>> PendingForAsync(Guid approverId, bool canManageAll, CancellationToken ct = default)
    {
        var q = db.Set<DevelopmentPlan>().AsNoTracking().Include(p => p.Goals).Where(p => p.Status == DevelopmentPlanStatus.Submitted && p.UserId != approverId);
        if (!canManageAll) { var reports = await directory.GetReportIdsAsync(approverId, ct); q = q.Where(p => reports.Contains(p.UserId)); }
        return await ViewsAsync(await q.OrderBy(p => p.SubmittedAt).Take(100).ToListAsync(ct), ct);
    }
}
