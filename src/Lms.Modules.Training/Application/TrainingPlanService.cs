using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class PlanInput
{
    public int Year { get; set; } = DateTime.UtcNow.Year + 1;
    public string Title { get; set; } = "";
    public Guid? DepartmentId { get; set; }
    public decimal BudgetAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class PlanItemInput
{
    public string Title { get; set; } = "";
    public Guid? CourseId { get; set; }
    public Guid? LearningPathId { get; set; }
    public Guid? AssignmentId { get; set; }
    public int PlannedMonth { get; set; } = 1;
    public DeliveryMethod Delivery { get; set; } = DeliveryMethod.Online;
    public string? Provider { get; set; }
    public int TargetLearners { get; set; }
    public decimal EstimatedCost { get; set; }
    public PlanItemStatus Status { get; set; } = PlanItemStatus.Planned;
}

public sealed class ExpenseInput
{
    public Guid? ItemId { get; set; }
    public DateOnly SpentOn { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Other;
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Vendor { get; set; }
    public string? InvoiceNo { get; set; }
    public Guid? DepartmentId { get; set; }
}

public sealed record PlanListItem(Guid Id, int Year, string Title, string? DepartmentName, PlanStatus Status, decimal Budget, decimal Estimated, decimal Actual, int ItemCount);

/// <summary>Kết quả thực hiện một hạng mục: dự toán, thực chi, học viên (từ đợt giao gắn kèm).</summary>
public sealed record PlanItemRow(TrainingPlanItem Item, string? ProgramName, string? AssignmentTitle, decimal Actual, int Assigned, int Completed, decimal? CostPerCompletion, bool Overrun);

public sealed record PlanDetail(TrainingPlan Plan, string? DepartmentName, BudgetSummary Summary, IReadOnlyList<PlanItemRow> Items, IReadOnlyList<TrainingExpense> Expenses,
    int TotalTarget, int TotalAssigned, int TotalCompleted, decimal? CostPerCompletion, IReadOnlyList<AllocationRow>? Allocations = null, decimal Unallocated = 0, decimal UnattributedSpent = 0);

/// <summary>Một phòng ban được phân bổ ngân sách: đã phân bổ, thực chi, còn lại.</summary>
public sealed record AllocationRow(Guid DepartmentId, string DepartmentName, decimal Allocated, decimal Spent, decimal Remaining, decimal UsedPercent, bool Over);

/// <summary>Kết quả nhập chi phí từ file.</summary>
public sealed record ExpenseImportResult(int Imported, decimal Total);

/// <summary>
/// Kế hoạch & ngân sách đào tạo năm. Quy trình: Nháp → Gửi duyệt → Đã duyệt / Từ chối → Đóng.
/// - Nháp/Từ chối: sửa tự do. Đã duyệt: khoá ngân sách và dự toán (chỉ cập nhật tiến độ, đợt giao, nhà cung cấp); ghi chi phí thực tế.
/// - Muốn sửa dự toán sau khi duyệt: người duyệt "Mở lại" (về Nháp, chi phí đã ghi vẫn giữ).
/// - Chi phí là chứng từ: xoá được khi kế hoạch đang thực hiện (Đã duyệt), không xoá khi đã Đóng.
/// </summary>
public sealed class TrainingPlanService(DbContext db, IClock clock, ICurrentUser user, UserDirectory directory, INotificationService notifications)
{
    private static bool Editable(PlanStatus s) => s is PlanStatus.Draft or PlanStatus.Rejected;

    public async Task<List<PlanListItem>> ListAsync(int? year, CancellationToken ct = default)
    {
        var q = db.Set<TrainingPlan>().AsNoTracking().Include(p => p.Items).AsQueryable();
        if (year is { } y) q = q.Where(p => p.Year == y);
        var plans = await q.OrderByDescending(p => p.Year).ThenBy(p => p.Title).ToListAsync(ct);
        var ids = plans.Select(p => p.Id).ToList();
        var actual = await db.Set<TrainingExpense>().Where(e => ids.Contains(e.PlanId)).GroupBy(e => e.PlanId)
            .Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var depts = (await directory.DepartmentsAsync(ct)).ToDictionary(d => d.Id, d => d.Name);
        return plans.Select(p => new PlanListItem(p.Id, p.Year, p.Title, p.DepartmentId is { } d ? depts.GetValueOrDefault(d) : null, p.Status, p.BudgetAmount,
            p.Items.Where(i => i.Status != PlanItemStatus.Cancelled).Sum(i => i.EstimatedCost), actual.GetValueOrDefault(p.Id), p.Items.Count)).ToList();
    }

    public async Task<TrainingPlan> GetAsync(Guid id, CancellationToken ct = default)
    {
        var p = await db.Set<TrainingPlan>().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("kế hoạch đào tạo");
        p.Items = p.Items.OrderBy(i => i.PlannedMonth).ThenBy(i => i.SortOrder).ToList();
        return p;
    }

    public async Task<TrainingPlan> SavePlanAsync(Guid? id, PlanInput input, CancellationToken ct = default)
    {
        new Guard()
            .NotEmpty(input.Title, "Title", "Tên kế hoạch").MaxLength(input.Title, 300, "Title", "Tên kế hoạch")
            .Require(input.Year is >= 2000 and <= 2100, "Year", "Năm không hợp lệ.")
            .Require(input.BudgetAmount >= 0, "BudgetAmount", "Ngân sách không được âm.")
            .ThrowIfInvalid();
        var p = id is { } e ? await GetAsync(e, ct) : new TrainingPlan();
        if (id is not null && !Editable(p.Status))
            throw new ValidationException("Kế hoạch đã gửi duyệt/đã duyệt không sửa được thông tin chung và ngân sách. Người duyệt cần \"Mở lại\" trước.");
        p.Year = input.Year; p.Title = input.Title.Trim(); p.DepartmentId = input.DepartmentId; p.BudgetAmount = input.BudgetAmount; p.Notes = input.Notes?.Trim();
        if (id is null) db.Add(p);
        await db.SaveChangesAsync(ct);
        return p;
    }

    public async Task DeletePlanAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        if (!Editable(p.Status)) throw new ValidationException("Chỉ xoá được kế hoạch ở trạng thái Nháp hoặc Từ chối.");
        if (await db.Set<TrainingExpense>().AnyAsync(e => e.PlanId == id, ct)) throw new ValidationException("Kế hoạch đã có chi phí thực tế, không xoá được.");
        db.Remove(p);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Hạng mục ----------
    public async Task<TrainingPlanItem> SaveItemAsync(Guid planId, Guid? itemId, PlanItemInput input, CancellationToken ct = default)
    {
        new Guard()
            .NotEmpty(input.Title, "Title", "Tên hạng mục").MaxLength(input.Title, 300, "Title", "Tên hạng mục")
            .Require(input.PlannedMonth is >= 1 and <= 12, "PlannedMonth", "Tháng dự kiến từ 1 đến 12.")
            .Require(input.TargetLearners >= 0, "TargetLearners", "Số học viên không được âm.")
            .Require(input.EstimatedCost >= 0, "EstimatedCost", "Chi phí dự kiến không được âm.")
            .ThrowIfInvalid();
        var plan = await GetAsync(planId, ct);
        if (plan.Status is PlanStatus.Submitted or PlanStatus.Closed) throw new ValidationException("Kế hoạch đang chờ duyệt hoặc đã đóng, không sửa được hạng mục.");
        if (input.CourseId is { } cid && !await db.Set<Course>().AnyAsync(c => c.Id == cid, ct)) throw new NotFoundException("khoá học");
        if (input.LearningPathId is { } pid && !await db.Set<LearningPath>().AnyAsync(p => p.Id == pid, ct)) throw new NotFoundException("lộ trình");
        if (input.AssignmentId is { } aid && !await db.Set<TrainingAssignment>().AnyAsync(a => a.Id == aid, ct)) throw new NotFoundException("đợt giao đào tạo");

        var item = itemId is { } iid ? plan.Items.FirstOrDefault(i => i.Id == iid) ?? throw new NotFoundException("hạng mục") : null;
        if (plan.Status == PlanStatus.Approved)
        {
            // Đã duyệt: dự toán bị khoá, chỉ cập nhật thông tin thực hiện
            if (item is null) throw new ValidationException("Kế hoạch đã duyệt: không thêm hạng mục mới. Người duyệt cần \"Mở lại\" kế hoạch.");
            if (input.EstimatedCost != item.EstimatedCost || input.TargetLearners != item.TargetLearners || input.PlannedMonth != item.PlannedMonth)
                throw new ValidationException("Kế hoạch đã duyệt: không đổi được chi phí dự kiến, số học viên, tháng. Người duyệt cần \"Mở lại\" kế hoạch.");
        }
        if (item is null)
        {
            item = new TrainingPlanItem { PlanId = planId, SortOrder = plan.Items.Select(i => i.SortOrder).DefaultIfEmpty(0).Max() + 1 };
            plan.Items.Add(item);
        }
        item.Title = input.Title.Trim(); item.CourseId = input.CourseId; item.LearningPathId = input.LearningPathId; item.AssignmentId = input.AssignmentId;
        item.PlannedMonth = input.PlannedMonth; item.Delivery = input.Delivery; item.Provider = input.Provider?.Trim(); item.TargetLearners = input.TargetLearners;
        item.EstimatedCost = input.EstimatedCost; item.Status = input.Status;
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task DeleteItemAsync(Guid planId, Guid itemId, CancellationToken ct = default)
    {
        var plan = await GetAsync(planId, ct);
        if (!Editable(plan.Status)) throw new ValidationException("Chỉ xoá hạng mục khi kế hoạch ở trạng thái Nháp hoặc Từ chối (có thể đặt trạng thái \"Huỷ\").");
        var item = plan.Items.FirstOrDefault(i => i.Id == itemId) ?? throw new NotFoundException("hạng mục");
        if (await db.Set<TrainingExpense>().AnyAsync(e => e.ItemId == itemId, ct)) throw new ValidationException("Hạng mục đã có chi phí thực tế, không xoá được.");
        db.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Quy trình duyệt ----------
    public async Task SubmitAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        if (!Editable(p.Status)) throw new ValidationException("Chỉ gửi duyệt kế hoạch ở trạng thái Nháp hoặc Từ chối.");
        if (p.Items.Count(i => i.Status != PlanItemStatus.Cancelled) == 0) throw new ValidationException("Kế hoạch cần ít nhất một hạng mục.");
        if (p.BudgetAmount <= 0) throw new ValidationException("Nhập ngân sách trước khi gửi duyệt.");
        p.Status = PlanStatus.Submitted;
        p.SubmittedBy = user.UserId;
        p.SubmittedAt = clock.UtcNow;
        p.DecisionNote = null;
        await db.SaveChangesAsync(ct);
        foreach (var approver in (await directory.UsersWithPermissionAsync(Permissions.TrainingPlanApprove, ct)).Where(u => u != user.UserId))
            await notifications.NotifyAsync(approver, "Kế hoạch đào tạo chờ duyệt", $"\"{p.Title}\" (năm {p.Year}, ngân sách {p.BudgetAmount:#,0} đ) đang chờ bạn duyệt.",
                $"/Admin/Plans/Detail?id={p.Id}", true, ct);
    }

    public Task ApproveAsync(Guid id, string? note, CancellationToken ct = default) => DecideAsync(id, true, note, ct);

    public Task RejectAsync(Guid id, string? note, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Nhập lý do từ chối để người lập kế hoạch chỉnh sửa.");
        return DecideAsync(id, false, note, ct);
    }

    private async Task DecideAsync(Guid id, bool approve, string? note, CancellationToken ct)
    {
        var p = await GetAsync(id, ct);
        if (p.Status != PlanStatus.Submitted) throw new ValidationException("Kế hoạch không ở trạng thái chờ duyệt.");
        p.Status = approve ? PlanStatus.Approved : PlanStatus.Rejected;
        p.DecidedBy = user.UserId;
        p.DecidedAt = clock.UtcNow;
        p.DecisionNote = note?.Trim();
        await db.SaveChangesAsync(ct);
        if (p.SubmittedBy is { } submitter && submitter != user.UserId)
            await notifications.NotifyAsync(submitter, approve ? "Kế hoạch đào tạo đã được duyệt" : "Kế hoạch đào tạo bị từ chối",
                $"\"{p.Title}\" (năm {p.Year}) {(approve ? "đã được duyệt" : "bị từ chối")}.{(string.IsNullOrWhiteSpace(note) ? "" : " Ghi chú: " + note.Trim())}",
                $"/Admin/Plans/Detail?id={p.Id}", true, ct);
    }

    /// <summary>Người duyệt mở lại kế hoạch đã duyệt để điều chỉnh dự toán (về Nháp, phải gửi duyệt lại).</summary>
    public async Task ReopenAsync(Guid id, string? note, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        if (p.Status is not (PlanStatus.Approved or PlanStatus.Closed)) throw new ValidationException("Chỉ mở lại kế hoạch đã duyệt hoặc đã đóng.");
        p.Status = PlanStatus.Draft;
        p.DecisionNote = string.IsNullOrWhiteSpace(note) ? "Mở lại để điều chỉnh" : note.Trim();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Kết thúc năm kế hoạch: không ghi thêm/xoá chi phí.</summary>
    public async Task CloseAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        if (p.Status != PlanStatus.Approved) throw new ValidationException("Chỉ đóng kế hoạch đã duyệt.");
        p.Status = PlanStatus.Closed;
        await db.SaveChangesAsync(ct);
    }

    // ---------- Chi phí thực tế ----------
    public async Task<TrainingExpense> AddExpenseAsync(Guid planId, ExpenseInput input, CancellationToken ct = default)
    {
        new Guard()
            .NotEmpty(input.Description, "Description", "Nội dung chi").MaxLength(input.Description, 500, "Description", "Nội dung chi")
            .Require(input.Amount > 0, "Amount", "Số tiền phải lớn hơn 0.")
            .ThrowIfInvalid();
        var plan = await GetAsync(planId, ct);
        if (plan.Status != PlanStatus.Approved) throw new ValidationException("Chỉ ghi chi phí cho kế hoạch đã duyệt và chưa đóng.");
        if (input.ItemId is { } iid && plan.Items.All(i => i.Id != iid)) throw new NotFoundException("hạng mục");
        if (input.DepartmentId is { } did) await RequireAllocatedAsync(planId, did, ct);
        var e = new TrainingExpense
        {
            PlanId = planId, ItemId = input.ItemId, SpentOn = input.SpentOn, Category = input.Category, Description = input.Description.Trim(),
            Amount = input.Amount, Vendor = input.Vendor?.Trim(), InvoiceNo = input.InvoiceNo?.Trim(), DepartmentId = input.DepartmentId,
        };
        db.Add(e);
        await db.SaveChangesAsync(ct);
        return e;
    }

    public async Task DeleteExpenseAsync(Guid planId, Guid expenseId, CancellationToken ct = default)
    {
        var plan = await GetAsync(planId, ct);
        if (plan.Status == PlanStatus.Closed) throw new ValidationException("Kế hoạch đã đóng, không xoá được chi phí.");
        var e = await db.Set<TrainingExpense>().FirstOrDefaultAsync(x => x.Id == expenseId && x.PlanId == planId, ct) ?? throw new NotFoundException("chi phí");
        db.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Phân bổ ngân sách theo phòng ban con ----------
    public sealed record DepartmentOption(Guid Id, string Code, string Name, int Depth, decimal Allocated);

    /// <summary>Phòng ban có thể nhận phân bổ: con cháu của phạm vi kế hoạch (kế hoạch toàn doanh nghiệp: mọi phòng ban đang hoạt động), kèm số đã phân bổ.</summary>
    public async Task<List<DepartmentOption>> AllocationOptionsAsync(Guid planId, CancellationToken ct = default)
    {
        var plan = await GetAsync(planId, ct);
        var current = await db.Set<TrainingPlanAllocation>().AsNoTracking().Where(a => a.PlanId == planId).ToDictionaryAsync(a => a.DepartmentId, a => a.Amount, ct);
        return (await CandidateDepartmentsAsync(plan, ct)).Select(x => new DepartmentOption(x.Dept.Id, x.Dept.Code, x.Dept.Name, x.Depth, current.GetValueOrDefault(x.Dept.Id))).ToList();
    }

    private async Task<List<(Lms.Modules.Organization.Domain.Department Dept, int Depth)>> CandidateDepartmentsAsync(TrainingPlan plan, CancellationToken ct)
    {
        var all = await db.Set<Lms.Modules.Organization.Domain.Department>().AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync(ct);
        var byParent = all.ToLookup(d => d.ParentId);
        var result = new List<(Lms.Modules.Organization.Domain.Department, int)>();
        void Walk(Guid? parent, int depth)
        {
            foreach (var d in byParent[parent]) { result.Add((d, depth)); Walk(d.Id, depth + 1); }
        }
        if (plan.DepartmentId is { } root) Walk(root, 0);
        else foreach (var d in all) result.Add((d, 0));
        return result;
    }

    /// <summary>Lưu phân bổ ngân sách (thay toàn bộ; số 0 = bỏ). Chỉ khi kế hoạch còn sửa được (Nháp/Từ chối), giống ngân sách.</summary>
    public async Task SaveAllocationsAsync(Guid planId, IReadOnlyDictionary<Guid, decimal> amounts, CancellationToken ct = default)
    {
        var plan = await GetAsync(planId, ct);
        if (!Editable(plan.Status)) throw new ValidationException("Kế hoạch đã gửi duyệt/đã duyệt, không đổi phân bổ ngân sách được. Người duyệt cần \"Mở lại\" trước.");
        var allowed = (await CandidateDepartmentsAsync(plan, ct)).Select(x => x.Dept.Id).ToHashSet();
        var wanted = amounts.Where(kv => kv.Value != 0).Select(kv => new AllocationCalculator.Allocation(kv.Key, kv.Value)).ToList();
        var errors = AllocationCalculator.Validate(plan.BudgetAmount, wanted, allowed);
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));
        var existing = await db.Set<TrainingPlanAllocation>().Where(a => a.PlanId == planId).ToListAsync(ct);
        foreach (var old in existing.Where(o => wanted.All(w => w.DepartmentId != o.DepartmentId))) db.Remove(old);
        foreach (var w in wanted)
        {
            var row = existing.FirstOrDefault(o => o.DepartmentId == w.DepartmentId);
            if (row is null) db.Add(new TrainingPlanAllocation { PlanId = planId, DepartmentId = w.DepartmentId, Amount = w.Amount });
            else row.Amount = w.Amount;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task RequireAllocatedAsync(Guid planId, Guid departmentId, CancellationToken ct)
    {
        if (!await db.Set<TrainingPlanAllocation>().AnyAsync(a => a.PlanId == planId && a.DepartmentId == departmentId, ct))
            throw new ValidationException("Phòng ban chưa được phân bổ ngân sách trong kế hoạch này.");
    }

    // ---------- Nhập chi phí từ file ----------
    /// <summary>
    /// Nhập hàng loạt chi phí đã đọc từ CSV/Excel (ExpenseImporter). Tất cả hoặc không: nếu có dòng không khớp hạng mục/phòng ban thì không nhập dòng nào
    /// và báo lỗi theo dòng. Hạng mục khớp theo tên (không phân biệt hoa thường); phòng ban khớp theo mã hoặc tên và phải đã được phân bổ ngân sách.
    /// </summary>
    public async Task<ExpenseImportResult> ImportExpensesAsync(Guid planId, IReadOnlyList<ExpenseImportRow> rows, CancellationToken ct = default)
    {
        if (rows.Count == 0) throw new ValidationException("Không có dòng chi phí nào để nhập.");
        var plan = await GetAsync(planId, ct);
        if (plan.Status != PlanStatus.Approved) throw new ValidationException("Chỉ ghi chi phí cho kế hoạch đã duyệt và chưa đóng.");
        var items = plan.Items.Where(i => i.Status != PlanItemStatus.Cancelled).GroupBy(i => i.Title.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.ToList());
        var allocated = await db.Set<TrainingPlanAllocation>().AsNoTracking().Where(a => a.PlanId == planId).Select(a => a.DepartmentId).ToListAsync(ct);
        var depts = await db.Set<Lms.Modules.Organization.Domain.Department>().AsNoTracking().Where(d => allocated.Contains(d.Id)).ToListAsync(ct);
        var errors = new List<string>();
        var entities = new List<TrainingExpense>();
        foreach (var r in rows)
        {
            Guid? itemId = null, deptId = null;
            if (r.ItemTitle is { } title)
            {
                if (!items.TryGetValue(title.Trim().ToLowerInvariant(), out var found)) { errors.Add($"Dòng {r.Line}: không có hạng mục '{title}' trong kế hoạch."); continue; }
                if (found.Count > 1) { errors.Add($"Dòng {r.Line}: có nhiều hạng mục trùng tên '{title}'."); continue; }
                itemId = found[0].Id;
            }
            if (r.Department is { } dk)
            {
                var d = depts.FirstOrDefault(x => string.Equals(x.Code, dk, StringComparison.OrdinalIgnoreCase)) ?? depts.FirstOrDefault(x => string.Equals(x.Name, dk, StringComparison.OrdinalIgnoreCase));
                if (d is null) { errors.Add($"Dòng {r.Line}: phòng ban '{dk}' không có hoặc chưa được phân bổ ngân sách."); continue; }
                deptId = d.Id;
            }
            entities.Add(new TrainingExpense
            {
                PlanId = planId, ItemId = itemId, DepartmentId = deptId, SpentOn = r.SpentOn, Category = r.Category, Description = r.Description,
                Amount = r.Amount, Vendor = r.Vendor, InvoiceNo = r.InvoiceNo,
            });
        }
        if (errors.Count > 0) throw new ValidationException(string.Join("\n", errors.Take(20)) + (errors.Count > 20 ? $"\n… và {errors.Count - 20} lỗi khác." : ""));
        db.AddRange(entities);
        await db.SaveChangesAsync(ct);
        return new ExpenseImportResult(entities.Count, entities.Sum(e => e.Amount));
    }

    // ---------- Tổng hợp ----------
    public async Task<PlanDetail> DetailAsync(Guid id, CancellationToken ct = default)
    {
        var plan = await GetAsync(id, ct);
        var expenses = await db.Set<TrainingExpense>().AsNoTracking().Where(e => e.PlanId == id).OrderByDescending(e => e.SpentOn).ThenByDescending(e => e.CreatedAt).ToListAsync(ct);
        var summary = BudgetCalculator.Summarize(plan.BudgetAmount,
            plan.Items.Select(i => new BudgetItemInput(i.Id, i.PlannedMonth, i.EstimatedCost, i.Status)),
            expenses.Select(e => new BudgetExpenseInput(e.ItemId, e.SpentOn, e.Category, e.Amount)));

        var courseIds = plan.Items.Where(i => i.CourseId != null).Select(i => i.CourseId!.Value).ToList();
        var pathIds = plan.Items.Where(i => i.LearningPathId != null).Select(i => i.LearningPathId!.Value).ToList();
        var assignmentIds = plan.Items.Where(i => i.AssignmentId != null).Select(i => i.AssignmentId!.Value).ToList();
        var courses = await db.Set<Course>().Where(c => courseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        var paths = await db.Set<LearningPath>().Where(p => pathIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var assignments = await db.Set<TrainingAssignment>().Where(a => assignmentIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        var stats = await db.Set<AssignmentTarget>().Where(t => assignmentIds.Contains(t.AssignmentId) && t.Status != TargetStatus.Exempt).GroupBy(t => t.AssignmentId)
            .Select(g => new { g.Key, Assigned = g.Count(), Done = g.Count(t => t.Status == TargetStatus.Completed) }).ToDictionaryAsync(x => x.Key, ct);

        var rows = plan.Items.Select(i =>
        {
            var actual = summary.ActualByItem.GetValueOrDefault(i.Id);
            var st = i.AssignmentId is { } a ? stats.GetValueOrDefault(a) : null;
            var program = i.CourseId is { } c ? courses.GetValueOrDefault(c) : i.LearningPathId is { } p ? paths.GetValueOrDefault(p) : null;
            return new PlanItemRow(i, program, i.AssignmentId is { } aa ? assignments.GetValueOrDefault(aa) : null, actual, st?.Assigned ?? 0, st?.Done ?? 0,
                BudgetCalculator.CostPerCompletion(actual, st?.Done ?? 0), summary.OverrunItems.Contains(i.Id));
        }).ToList();
        var active = rows.Where(r => r.Item.Status != PlanItemStatus.Cancelled).ToList();
        var completed = active.Sum(r => r.Completed);
        var deptNames = (await directory.DepartmentsAsync(ct)).ToDictionary(x => x.Id, x => x.Name);
        var dept = plan.DepartmentId is { } d ? deptNames.GetValueOrDefault(d) : null;
        var allocs = await db.Set<TrainingPlanAllocation>().AsNoTracking().Where(a => a.PlanId == id).ToListAsync(ct);
        var spentBy = expenses.Where(e => e.DepartmentId != null).GroupBy(e => e.DepartmentId!.Value).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        var alloc = AllocationCalculator.Summarize(plan.BudgetAmount, allocs.Select(a => new AllocationCalculator.Allocation(a.DepartmentId, a.Amount)).ToList(), spentBy, summary.Actual);
        var allocRows = alloc.Rows.Select(r => new AllocationRow(r.DepartmentId, deptNames.GetValueOrDefault(r.DepartmentId, "(đã xoá)"), r.Allocated, r.Spent, r.Remaining, r.UsedPercent, r.Over))
            .OrderBy(r => r.DepartmentName).ToList();
        return new PlanDetail(plan, dept, summary, rows, expenses, active.Sum(r => r.Item.TargetLearners), active.Sum(r => r.Assigned), completed,
            BudgetCalculator.CostPerCompletion(summary.Actual, completed), allocRows, alloc.Unallocated, alloc.UnattributedSpent);
    }
}
