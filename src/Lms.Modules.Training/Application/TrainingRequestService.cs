using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class TrainingRequestInput
{
    public string Title { get; set; } = "";
    public Guid? CourseId { get; set; }
    public string? Provider { get; set; }
    public string? Url { get; set; }
    public DateOnly? StartDate { get; set; }
    public decimal EstimatedCost { get; set; }
    public string Reason { get; set; } = "";
}

public sealed record TrainingRequestRow(TrainingRequest Request, string UserName, string? CourseTitle);

/// <summary>
/// Đề xuất đào tạo: nhân viên gửi, quản lý trực tiếp (hoặc người có quyền quản lý đào tạo) duyệt.
/// Duyệt xong: khoá nội bộ → ghi danh người đề xuất; có chi phí + chọn kế hoạch ngân sách đã duyệt → ghi một khoản chi (cam kết) vào kế hoạch, tính vào phòng ban của người đề xuất nếu phòng ban đó có phân bổ.
/// </summary>
public sealed class TrainingRequestService(DbContext db, IClock clock, UserDirectory directory, INotificationService notifications, IDistributedLock locks,
    EnrollmentService enrollments, TrainingPlanService plans)
{
    private static EmailTemplateData Email(string kind, params (string Key, string? Value)[] values) => new(kind, values.ToDictionary(v => v.Key, v => v.Value));

    public async Task<TrainingRequest> SubmitAsync(Guid userId, TrainingRequestInput input, CancellationToken ct = default)
    {
        new Guard()
            .NotEmpty(input.Title, "Title", "Tên chương trình").MaxLength(input.Title, 300, "Title", "Tên chương trình")
            .NotEmpty(input.Reason, "Reason", "Lý do/mục tiêu").MaxLength(input.Reason, 2000, "Reason", "Lý do/mục tiêu")
            .MaxLength(input.Provider, 200, "Provider", "Đơn vị tổ chức").MaxLength(input.Url, 500, "Url", "Đường dẫn")
            .Require(input.EstimatedCost >= 0, "EstimatedCost", "Chi phí dự kiến không được âm.")
            .Require(string.IsNullOrEmpty(input.Url) || (Uri.TryCreate(input.Url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")), "Url", "Đường dẫn phải bắt đầu bằng http:// hoặc https://.")
            .ThrowIfInvalid();
        if (input.CourseId is { } cid && !await db.Set<Course>().AnyAsync(c => c.Id == cid, ct)) throw new NotFoundException("khoá học");
        var user = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        var r = new TrainingRequest
        {
            UserId = userId, Title = input.Title.Trim(), CourseId = input.CourseId, Provider = input.Provider?.Trim(), Url = input.Url?.Trim(),
            StartDate = input.StartDate, EstimatedCost = input.EstimatedCost, Reason = input.Reason.Trim(), ManagerId = user.ManagerId,
        };
        db.Add(r);
        await db.SaveChangesAsync(ct);
        if (user.ManagerId is { } m)
            await notifications.NotifyAsync(m, "Có đề xuất đào tạo chờ duyệt", $"{user.FullName} đề xuất \"{r.Title}\" (dự kiến {r.EstimatedCost:N0} đ).", "/Learn/Requests?tab=approve", true,
                Email(EmailKinds.TrainingRequestSubmitted, ("NhanVien", user.FullName), ("DeXuat", r.Title), ("ChiPhi", $"{r.EstimatedCost:N0} đ")), ct);
        return r;
    }

    public async Task<List<TrainingRequestRow>> MineAsync(Guid userId, CancellationToken ct = default) =>
        await RowsAsync(db.Set<TrainingRequest>().Where(r => r.UserId == userId), ct);

    /// <summary>Đề xuất chờ duyệt mà người này được duyệt: nhân viên cấp dưới (mọi cấp) hoặc tất cả nếu có quyền quản lý đào tạo.</summary>
    public async Task<List<TrainingRequestRow>> PendingForAsync(Guid approverId, bool canManageAll, CancellationToken ct = default)
    {
        var q = db.Set<TrainingRequest>().Where(r => r.Status == TrainingRequestStatus.Pending && r.UserId != approverId);
        if (!canManageAll)
        {
            var reports = await directory.GetReportIdsAsync(approverId, ct);
            q = q.Where(r => reports.Contains(r.UserId));
        }
        return await RowsAsync(q, ct);
    }

    private async Task<List<TrainingRequestRow>> RowsAsync(IQueryable<TrainingRequest> q, CancellationToken ct)
    {
        var list = await q.AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var users = (await directory.GetManyAsync(list.Select(r => r.UserId).Distinct(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        var ids = list.Where(r => r.CourseId != null).Select(r => r.CourseId!.Value).Distinct().ToList();
        var courses = await db.Set<Course>().AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Title, ct);
        return list.Select(r => new TrainingRequestRow(r, users.GetValueOrDefault(r.UserId, "—"), r.CourseId is { } c ? courses.GetValueOrDefault(c) : null)).ToList();
    }

    public async Task CancelAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var r = await db.Set<TrainingRequest>().FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct) ?? throw new NotFoundException("đề xuất");
        if (r.Status != TrainingRequestStatus.Pending) throw new ValidationException("Chỉ rút lại được đề xuất đang chờ duyệt.");
        r.Status = TrainingRequestStatus.Cancelled;
        await db.SaveChangesAsync(ct);
    }

    /// <param name="planId">Kế hoạch ngân sách (đã duyệt) để ghi chi phí; null = không ghi.</param>
    /// <param name="approvedCost">Chi phí được duyệt (mặc định bằng dự kiến).</param>
    public async Task DecideAsync(Guid approverId, bool canManageAll, Guid id, bool approve, string? note, Guid? planId, decimal? approvedCost, CancellationToken ct = default)
    {
        await using var decideLock = await locks.AcquireAsync($"training-request:{id}", ct);   // hai người duyệt cùng lúc không ghi chi phí hai lần
        var r = await db.Set<TrainingRequest>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("đề xuất");
        if (r.UserId == approverId) throw new ForbiddenException("Bạn không thể tự duyệt đề xuất của mình.");
        if (!canManageAll && !(await directory.GetReportIdsAsync(approverId, ct)).Contains(r.UserId))
            throw new ForbiddenException("Bạn chỉ duyệt được đề xuất của nhân viên cấp dưới.");
        if (r.Status != TrainingRequestStatus.Pending) throw new ValidationException("Đề xuất này đã được xử lý.");
        if (!approve && string.IsNullOrWhiteSpace(note)) throw new ValidationException("Nhập lý do từ chối.");
        var cost = approvedCost ?? r.EstimatedCost;
        if (cost < 0) throw new ValidationException("Chi phí được duyệt không được âm.");

        if (approve)
        {
            if (r.CourseId is { } cid) await enrollments.EnrollManyAsync(cid, [r.UserId], EnrollmentSource.Admin, null, ct);
            if (planId is { } pid && cost > 0)
            {
                var user = await directory.GetAsync(r.UserId, ct);
                Guid? dept = user?.DepartmentId is { } d && await db.Set<TrainingPlanAllocation>().AnyAsync(a => a.PlanId == pid && a.DepartmentId == d, ct) ? d : null;
                var e = await plans.AddExpenseAsync(pid, new ExpenseInput
                {
                    SpentOn = DateOnly.FromDateTime(clock.UtcNow), Category = ExpenseCategory.ExternalCourse, Amount = cost, DepartmentId = dept,
                    Description = $"Đề xuất đào tạo: {r.Title} — {user?.FullName}", Vendor = r.Provider,
                }, ct);
                r.PlanId = pid; r.ExpenseId = e.Id;
            }
            r.EstimatedCost = cost;
        }
        r.Status = approve ? TrainingRequestStatus.Approved : TrainingRequestStatus.Rejected;
        r.DecidedBy = approverId; r.DecidedAt = clock.UtcNow; r.DecisionNote = note?.Trim();
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(r.UserId, approve ? "Đề xuất đào tạo được duyệt" : "Đề xuất đào tạo bị từ chối",
            $"Đề xuất \"{r.Title}\" {(approve ? "đã được duyệt" : "bị từ chối")}.{(string.IsNullOrWhiteSpace(r.DecisionNote) ? "" : " Ghi chú: " + r.DecisionNote)}",
            r.CourseId is { } c && approve ? $"/Learn/Course?id={c}" : "/Learn/Requests", true,
            Email(EmailKinds.TrainingRequestDecided, ("DeXuat", r.Title), ("KetQua", approve ? "được duyệt" : "bị từ chối"), ("GhiChu", r.DecisionNote)), ct);
    }
}
