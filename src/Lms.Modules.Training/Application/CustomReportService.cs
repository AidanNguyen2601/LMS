using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class CustomReportInput
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = "";
    public ReportDataset Dataset { get; set; }
    public List<string> Columns { get; set; } = [];
    public Guid? DepartmentId { get; set; }
    public Guid? GroupId { get; set; }
    public string? Status { get; set; }
    public int? Days { get; set; }
    public string? GroupBy { get; set; }
    public ReportFrequency? Schedule { get; set; }
}

/// <summary>Báo cáo tự dựng: lưu định nghĩa, chạy, xuất CSV và gửi CSV qua email theo lịch.</summary>
public sealed class CustomReportService(DbContext db, IClock clock, ITenantContext tenant, ComplianceReportService compliance, UserDirectory directory,
    INotificationService notifications, IEnumerable<IReportRecordSource> sources, IUiTranslator translator)
{
    public const int MaxPerUser = 50;

    public Task<List<CustomReport>> MineAsync(Guid userId, CancellationToken ct = default) =>
        db.Set<CustomReport>().AsNoTracking().Where(r => r.OwnerId == userId).OrderBy(r => r.Name).ToListAsync(ct);

    public async Task<CustomReport> GetAsync(Guid id, Guid userId, CancellationToken ct = default) =>
        await db.Set<CustomReport>().FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId, ct)
        ?? throw new NotFoundException("báo cáo");

    public async Task<Guid> SaveAsync(Guid userId, CustomReportInput input, CancellationToken ct = default, bool canSeeAll = true)
    {
        if (!Enum.IsDefined(input.Dataset)) throw new ValidationException("Nguồn dữ liệu không hợp lệ.");
        if (CustomReportRules.RequiresOrgScope(input.Dataset) && !canSeeAll) throw new ForbiddenException("Bạn không có quyền xem báo cáo chi phí toàn doanh nghiệp.");
        new Guard().NotEmpty(input.Name, "Name", "Tên báo cáo").MaxLength(input.Name, 150, "Name", "Tên báo cáo").ThrowIfInvalid();
        if (input.Days is < 1 or > 3650) throw new ValidationException("Số ngày gần đây phải từ 1 đến 3650.");
        if (!string.IsNullOrEmpty(input.Status) && CustomReportRules.Statuses(input.Dataset).All(s => s.Key != input.Status))
            throw new ValidationException("Trạng thái không hợp lệ.");
        if (!string.IsNullOrEmpty(input.GroupBy) && CustomReportRules.Groups(input.Dataset).All(g => g.Key != input.GroupBy))
            throw new ValidationException("Cột gộp nhóm không hợp lệ.");

        CustomReport r;
        if (input.Id is { } id) r = await GetAsync(id, userId, ct);
        else
        {
            if (await db.Set<CustomReport>().CountAsync(x => x.OwnerId == userId, ct) >= MaxPerUser)
                throw new ValidationException($"Mỗi người lưu tối đa {MaxPerUser} báo cáo.");
            db.Add(r = new CustomReport { OwnerId = userId, Dataset = input.Dataset });
        }
        if (r.Dataset != input.Dataset) throw new ValidationException("Không đổi được nguồn dữ liệu của báo cáo đã lưu.");
        r.Name = input.Name.Trim();
        r.Columns = string.Join(",", CustomReportRules.Selected(input.Dataset, string.Join(",", input.Columns)).Select(c => c.Key));
        r.DepartmentId = input.DepartmentId;
        r.GroupId = input.GroupId;
        r.Status = string.IsNullOrEmpty(input.Status) ? null : input.Status;
        r.Days = input.Days;
        r.GroupBy = string.IsNullOrEmpty(input.GroupBy) ? null : input.GroupBy;
        r.Schedule = input.Schedule;
        await db.SaveChangesAsync(ct);
        return r.Id;
    }

    public async Task DeleteAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        db.Remove(await GetAsync(id, userId, ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Chạy báo cáo trong phạm vi của chủ báo cáo: quyền xem báo cáo → toàn doanh nghiệp; chỉ quyền nhóm → nhân viên cấp dưới.</summary>
    public async Task<ReportTable> RunAsync(CustomReport r, bool canSeeAll, bool canSeeTeam, CancellationToken ct = default)
    {
        if (!canSeeAll && !canSeeTeam) throw new ForbiddenException("Bạn không có quyền xem báo cáo.");
        if (CustomReportRules.RequiresOrgScope(r.Dataset) && !canSeeAll) throw new ForbiddenException("Bạn không có quyền xem báo cáo chi phí toàn doanh nghiệp.");
        IReadOnlyCollection<Guid>? userIds = canSeeAll ? null : await directory.GetReportIdsAsync(r.OwnerId, ct);
        userIds = await GroupScope.ApplyAsync(directory, userIds, r.GroupId, ct);   // lọc nhóm (chi phí không theo người nên không áp dụng)
        var tz = await TenantZones.FindAsync(db, tenant.TenantId, ct);
        DateTime? since = r.Days is { } days ? clock.UtcNow.AddDays(-days) : null;
        var records = r.Dataset switch
        {
            ReportDataset.Assignments => await AssignmentRecordsAsync(userIds, r.DepartmentId, since, tz, ct),
            ReportDataset.Enrollments => await EnrollmentRecordsAsync(userIds, r.DepartmentId, since, tz, ct),
            ReportDataset.Expenses => await ExpenseRecordsAsync(r.DepartmentId, since, tz, ct),
            _ => await (sources.FirstOrDefault(s => s.Dataset == r.Dataset) ?? throw new ValidationException("Nguồn dữ liệu chưa được hỗ trợ."))
                .LoadAsync(new ReportQuery(userIds, r.DepartmentId, since, tz), ct),
        };
        return CustomReportRules.Build(r.Dataset, records, r.Columns, r.Status, r.GroupBy);
    }

    /// <summary>Người trong phạm vi (đã lọc phòng ban gồm phòng con) — dùng chung cho các nguồn dữ liệu theo nhân viên.</summary>
    public static async Task<Dictionary<Guid, UserOrgInfo>> PeopleAsync(UserDirectory directory, IEnumerable<Guid> userIds, Guid? departmentId, CancellationToken ct = default)
    {
        var users = (await directory.GetManyAsync(userIds, ct)).ToDictionary(u => u.Id);
        if (departmentId is not { } dep) return users;
        var parents = await directory.GetDepartmentParentsAsync(ct);
        return users.Values.Where(u => u.DepartmentId is { } d && AudienceResolver.InDepartment(d, dep, true, parents)).ToDictionary(u => u.Id);
    }

    private async Task<List<ReportRecord>> ExpenseRecordsAsync(Guid? departmentId, DateTime? since, TimeZoneInfo tz, CancellationToken ct)
    {
        var q = db.Set<TrainingExpense>().AsNoTracking().AsQueryable();
        if (since is { } s)
        {
            var from = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(s, tz));
            q = q.Where(e => e.SpentOn >= from);
        }
        var rows = await (from e in q join p in db.Set<TrainingPlan>() on e.PlanId equals p.Id orderby e.SpentOn
                          select new { e.Category, e.Description, e.Amount, e.Vendor, e.InvoiceNo, e.DepartmentId, e.SpentOn, Plan = p.Title, p.Year }).ToListAsync(ct);
        var parents = await directory.GetDepartmentParentsAsync(ct);
        if (departmentId is { } dep) rows = rows.Where(r => r.DepartmentId is { } d && AudienceResolver.InDepartment(d, dep, true, parents)).ToList();
        var names = (await directory.DepartmentsAsync(ct)).ToDictionary(d => d.Id, d => d.Name);
        return rows.Select(r => new ReportRecord(new Dictionary<string, object?>
        {
            ["plan"] = r.Plan, ["year"] = r.Year, ["status"] = ExpenseLabels.Of(r.Category), ["description"] = r.Description,
            ["department"] = r.DepartmentId is { } d ? names.GetValueOrDefault(d) : null, ["amount"] = r.Amount, ["vendor"] = r.Vendor,
            ["invoice"] = r.InvoiceNo, ["start"] = r.SpentOn,
        }, r.Category.ToString(), false, false, 0, r.Amount)).ToList();
    }

    public static byte[] ToCsv(ReportTable table, Func<string, string?>? translate = null) => Csv.Write(table.Headers, table.Rows, translate);

    /// <summary>Gửi các báo cáo đến hạn (job nền, mỗi doanh nghiệp). Chủ báo cáo đã mất quyền hoặc bị khoá thì không gửi.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var due = (await db.Set<CustomReport>().Where(r => r.Schedule != null).ToListAsync(ct))
            .Where(r => ReportScheduleRules.IsDue(r.Schedule!.Value, r.LastSentAt, now)).ToList();
        if (due.Count == 0) return 0;
        var all = (await directory.UsersWithPermissionAsync(Permissions.ReportsView, ct)).ToHashSet();
        var team = (await directory.UsersWithPermissionAsync(Permissions.ReportsTeam, ct)).ToHashSet();
        var sent = 0;
        foreach (var r in due.Where(r => all.Contains(r.OwnerId) || (team.Contains(r.OwnerId) && !CustomReportRules.RequiresOrgScope(r.Dataset))))
        {
            var table = await RunAsync(r, all.Contains(r.OwnerId), team.Contains(r.OwnerId), ct);
            var csv = new EmailAttachment($"bao-cao-{now:yyyyMMdd}.csv", ToCsv(table, translator.LookupFor(await directory.LanguageAsync(r.OwnerId, ct))), "text/csv");
            r.LastSentAt = now;
            await db.SaveChangesAsync(ct);
            await notifications.NotifyAsync(r.OwnerId, $"Báo cáo \"{r.Name}\"", $"Báo cáo có {table.Rows.Count} dòng. Mở để xem hoặc tải tệp CSV.",
                $"/Reports/Custom?id={r.Id}", true, new EmailTemplateData(EmailKinds.General, new Dictionary<string, string?>(), csv), ct);
            sent++;
        }
        return sent;
    }

    private static DateTime? Local(DateTime? utc, TimeZoneInfo tz) => TenantZones.ToLocal(utc, tz);

    private async Task<List<ReportRecord>> AssignmentRecordsAsync(IReadOnlyCollection<Guid>? userIds, Guid? departmentId, DateTime? since, TimeZoneInfo tz, CancellationToken ct)
    {
        var report = await compliance.BuildAsync(new ComplianceFilter(null, departmentId, userIds, MandatoryOnly: false), ct);
        return report.Rows.Where(x => since is null || x.Target.AssignedAt >= since).Select(x =>
        {
            var t = x.Target;
            var values = new Dictionary<string, object?>
            {
                ["title"] = x.AssignmentTitle, ["name"] = t.FullName, ["email"] = t.Email, ["department"] = t.Department,
                ["status"] = ComplianceCalculator.Label(t.State), ["progress"] = t.ProgressPercent,
                ["start"] = Local(t.AssignedAt, tz), ["due"] = Local(t.DueAt, tz), ["done"] = Local(t.CompletedAt, tz),
            };
            return new ReportRecord(values, t.State.ToString(), t.State is ComplianceState.CompletedOnTime or ComplianceState.CompletedLate,
                t.State == ComplianceState.Exempt, t.ProgressPercent);
        }).ToList();
    }

    private async Task<List<ReportRecord>> EnrollmentRecordsAsync(IReadOnlyCollection<Guid>? userIds, Guid? departmentId, DateTime? since, TimeZoneInfo tz, CancellationToken ct)
    {
        var q = db.Set<Enrollment>().AsNoTracking().AsQueryable();
        if (userIds is not null) { var ids = userIds.ToList(); q = q.Where(e => ids.Contains(e.UserId)); }
        if (since is { } s) q = q.Where(e => e.EnrolledAt >= s);
        var rows = await q.Select(e => new { e.UserId, e.Course!.Code, e.Course.Title, e.Status, e.ProgressPercent, e.EnrolledAt, e.DueAt, e.CompletedAt })
            .OrderBy(e => e.Title).ThenBy(e => e.EnrolledAt).ToListAsync(ct);
        var users = (await directory.GetManyAsync(rows.Select(r => r.UserId), ct)).ToDictionary(u => u.Id);
        if (departmentId is { } dep)
        {
            var parents = await directory.GetDepartmentParentsAsync(ct);
            rows = rows.Where(r => users.GetValueOrDefault(r.UserId)?.DepartmentId is { } d && AudienceResolver.InDepartment(d, dep, true, parents)).ToList();
        }
        var labels = CustomReportRules.Statuses(ReportDataset.Enrollments).ToDictionary(x => x.Key, x => x.Label);
        return rows.Where(r => users.ContainsKey(r.UserId)).Select(r =>
        {
            var u = users[r.UserId];
            var values = new Dictionary<string, object?>
            {
                ["title"] = r.Title, ["code"] = r.Code, ["name"] = u.FullName, ["email"] = u.Email, ["department"] = u.DepartmentName,
                ["status"] = labels[r.Status.ToString()], ["progress"] = r.ProgressPercent,
                ["start"] = Local(r.EnrolledAt, tz), ["due"] = Local(r.DueAt, tz), ["done"] = Local(r.CompletedAt, tz),
            };
            return new ReportRecord(values, r.Status.ToString(), r.Status == EnrollmentStatus.Completed, false, r.ProgressPercent);
        }).ToList();
    }
}
