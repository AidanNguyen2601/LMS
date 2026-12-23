using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Assignments;

[HasPermission(Permissions.TrainingManage)]
public sealed class DetailModel(AssignmentService assignments) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true)] public ComplianceState? State { get; set; }
    public TrainingAssignment? Assignment { get; private set; }
    public string TargetName { get; private set; } = "";
    public List<TargetRow> Rows { get; private set; } = [];
    /// <summary>Tìm theo tên, email, phòng ban; phân trang 100 dòng (đợt giao toàn công ty có hàng nghìn người).</summary>
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true, Name = "page")] public int PageNo { get; set; } = 1;
    public const int PageSize = 100;
    public List<TargetRow> FilteredRows => Rows
        .Where(r => State is not { } s || r.State == s)
        .Where(r => string.IsNullOrWhiteSpace(Q) || r.FullName.Contains(Q.Trim(), StringComparison.CurrentCultureIgnoreCase)
                    || (r.Email ?? "").Contains(Q.Trim(), StringComparison.OrdinalIgnoreCase) || (r.Department ?? "").Contains(Q.Trim(), StringComparison.CurrentCultureIgnoreCase))
        .ToList();
    public int TotalPages(int total) => Math.Max(1, (total + PageSize - 1) / PageSize);

    public async Task OnGetAsync()
    {
        Assignment = await assignments.GetAsync(Id, Ct);
        TargetName = await assignments.TargetNameAsync(Assignment, Ct);
        Rows = await assignments.TargetsAsync(Id, Ct);
    }

    public async Task<IActionResult> OnPostSyncAsync()
    {
        try
        {
            var r = await assignments.SyncAsync(Id, Ct);
            Flash = $"Đã giao thêm {r.Added} người (tổng {r.TotalTargets}).";
        }
        catch (Lms.SharedKernel.Errors.AppException ex) { FlashError = ex.Message; }
        return RedirectToPage(new { Id });
    }

    public Task<IActionResult> OnPostStatusAsync(AssignmentStatus status) =>
        RunAndRedirectAsync(() => assignments.SetStatusAsync(Id, status, Ct), $"Trạng thái: {Labels.Of(status)}.", () => status == AssignmentStatus.Archived ? RedirectToPage("Index") : RedirectToPage(new { Id }));

    public Task<IActionResult> OnPostExemptAsync(Guid targetId, string reason) =>
        RunAndRedirectAsync(() => assignments.ExemptAsync(targetId, reason, Ct), "Đã miễn đào tạo.", () => RedirectToPage(new { Id }));

    public Task<IActionResult> OnPostExtendAsync(Guid targetId, DateTime due) =>
        RunAndRedirectAsync(() => assignments.ExtendDueAsync(targetId, Time.EndOfDayUtc(due), Ct), "Đã gia hạn.", () => RedirectToPage(new { Id }));

    public async Task<IActionResult> OnGetCsvAsync()
    {
        await OnGetAsync();
        var bytes = Csv.Write(["Họ tên", "Email", "Phòng ban", "Chu kỳ", "Ngày giao", "Hạn", "Hoàn thành", "Tiến độ %", "Trạng thái", "Lý do miễn"],
            Rows.Select(r => new object?[] { r.FullName, r.Email, r.Department, r.Cycle, Time.ToLocal(r.AssignedAt), Time.ToLocal(r.DueAt), Time.ToLocal(r.CompletedAt), r.ProgressPercent, ComplianceCalculator.Label(r.State), r.ExemptReason }), Loc.Lookup);
        return File(bytes, "text/csv", $"giao-dao-tao-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
}
