using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Plans;

public sealed class DetailModel(TrainingPlanService plans, UserDirectory directory, ReportExports exports) : PlanPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty] public PlanInput Input { get; set; } = new();
    [BindProperty] public ExpenseInput Expense { get; set; } = new();
    public PlanDetail D { get; private set; } = null!;
    public List<LookupItem> Departments { get; private set; } = [];
    public List<TrainingPlanService.DepartmentOption> AllocationOptions { get; private set; } = [];
    /// <summary>Kết quả nhập file chi phí (hiện ngay trên trang).</summary>
    [TempData] public string? ImportResult { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAsync();
        var p = D.Plan;
        Input = new PlanInput { Year = p.Year, Title = p.Title, DepartmentId = p.DepartmentId, BudgetAmount = p.BudgetAmount, Notes = p.Notes };
        Expense.SpentOn = DateOnly.FromDateTime(Time.ToLocal(DateTime.UtcNow));
    }

    public Task<IActionResult> OnPostUpdateAsync() =>
        RunAsync(async () => { RequireManage(); await plans.SavePlanAsync(Id, Input, Ct); }, Self, "Đã lưu thông tin kế hoạch.", LoadAsync);

    public Task<IActionResult> OnPostSubmitAsync() => Act(() => { RequireManage(); return plans.SubmitAsync(Id, Ct); }, "Đã gửi duyệt kế hoạch.");
    public Task<IActionResult> OnPostApproveAsync(string? note) => Act(() => { RequireApprove(); return plans.ApproveAsync(Id, note, Ct); }, "Đã duyệt kế hoạch.");
    public Task<IActionResult> OnPostRejectAsync(string? note) => Act(() => { RequireApprove(); return plans.RejectAsync(Id, note, Ct); }, "Đã từ chối kế hoạch.");
    public Task<IActionResult> OnPostReopenAsync(string? note) => Act(() => { RequireApprove(); return plans.ReopenAsync(Id, note, Ct); }, "Đã mở lại kế hoạch để điều chỉnh.");
    public Task<IActionResult> OnPostCloseAsync() => Act(() => { RequireManage(); return plans.CloseAsync(Id, Ct); }, "Đã đóng kế hoạch.");
    public Task<IActionResult> OnPostDeleteItemAsync(Guid itemId) => Act(() => { RequireManage(); return plans.DeleteItemAsync(Id, itemId, Ct); }, "Đã xoá hạng mục.");
    public Task<IActionResult> OnPostDeleteExpenseAsync(Guid expenseId) => Act(() => { RequireManage(); return plans.DeleteExpenseAsync(Id, expenseId, Ct); }, "Đã xoá chi phí.");

    public Task<IActionResult> OnPostDeleteAsync() =>
        RunAndRedirectAsync(() => { RequireManage(); return plans.DeletePlanAsync(Id, Ct); }, "Đã xoá kế hoạch.", () => RedirectToPage("Index"));

    public Task<IActionResult> OnPostAddExpenseAsync() =>
        RunAsync(async () => { RequireManage(); await plans.AddExpenseAsync(Id, Expense, Ct); }, () => Redirect($"?id={Id}#expenses"), "Đã ghi nhận chi phí.", LoadAsync);

    public Task<IActionResult> OnPostSaveAllocationsAsync() =>
        RunAndRedirectAsync(() =>
        {
            RequireManage();
            var amounts = new Dictionary<Guid, decimal>();
            foreach (var key in Request.Form.Keys.Where(k => k.StartsWith("alloc[") && k.EndsWith(']')))
            {
                if (!Guid.TryParse(key[6..^1], out var depId)) continue;
                var text = Request.Form[key].ToString();
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!ExpenseImporter.TryParseMoney(text, out var v)) throw new Lms.SharedKernel.Errors.ValidationException($"Số tiền '{text}' không hợp lệ.");
                amounts[depId] = v;
            }
            return plans.SaveAllocationsAsync(Id, amounts, Ct);
        }, "Đã lưu phân bổ ngân sách.", () => Redirect($"?id={Id}#allocations"));

    public const long MaxImportBytes = 2 * 1024 * 1024;

    /// <summary>Nhập chi phí từ CSV (UTF-8) hoặc Excel (.xlsx). Tất cả hợp lệ mới nhập.</summary>
    public Task<IActionResult> OnPostImportExpensesAsync(IFormFile? file) =>
        RunAndRedirectAsync(async () =>
        {
            RequireManage();
            if (file is null || file.Length == 0) throw new Lms.SharedKernel.Errors.ValidationException("Chọn file CSV hoặc Excel (.xlsx).");
            if (file.Length > MaxImportBytes) throw new Lms.SharedKernel.Errors.ValidationException("File tối đa 2 MB.");
            await using var s = file.OpenReadStream();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, Ct);
            List<Dictionary<string, string>> records;
            try
            {
                records = Lms.SharedKernel.Text.XlsxReader.LooksLikeXlsx(ms.GetBuffer().AsSpan(0, (int)Math.Min(ms.Length, 4)))
                    ? Lms.SharedKernel.Text.XlsxReader.WithHeader(Lms.SharedKernel.Text.XlsxReader.ReadFirstSheet(new MemoryStream(ms.ToArray())))
                    : Lms.SharedKernel.Text.Csv.ParseWithHeader(System.Text.Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).TrimStart('\uFEFF'));
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
            {
                throw new Lms.SharedKernel.Errors.ValidationException("Không đọc được file. Dùng file Excel (.xlsx) hoặc CSV theo mẫu.");
            }
            var parsed = ExpenseImporter.Parse(records);
            if (parsed.Errors.Count > 0)
                throw new Lms.SharedKernel.Errors.ValidationException("Không nhập dòng nào vì file còn lỗi:\n" + string.Join("\n", parsed.Errors.Take(20)) + (parsed.Errors.Count > 20 ? $"\n… và {parsed.Errors.Count - 20} lỗi khác." : ""));
            var r = await plans.ImportExpensesAsync(Id, parsed.Rows, Ct);
            ImportResult = $"Đã nhập {r.Imported} khoản chi, tổng {PlanLabels.Money(r.Total)}.";
        }, "Đã nhập chi phí từ file.", () => Redirect($"?id={Id}#expenses"));

    public IActionResult OnGetExpenseTemplate()
    {
        var csv = Lms.SharedKernel.Text.Csv.Write(ExpenseImporter.Template, [
            ["2026-03-15", "Tên hạng mục (tuỳ chọn)", "Giảng viên", "Thù lao giảng viên", 5000000, "Công ty ABC", "HD-001", "Mã hoặc tên phòng ban (tuỳ chọn)"],
        ]);
        return File(csv, "text/csv; charset=utf-8", "mau-nhap-chi-phi.csv");
    }

    public async Task<IActionResult> OnGetXlsxAsync() =>
        File(exports.PlanXlsx(await plans.DetailAsync(Id, Ct)), ReportExports.XlsxMime, exports.FileName("ke-hoach-dao-tao", "xlsx"));

    public async Task<IActionResult> OnGetPdfAsync() =>
        File(exports.PlanPdf(await plans.DetailAsync(Id, Ct)), "application/pdf", exports.FileName("ke-hoach-dao-tao", "pdf"));

    private IActionResult Self() => RedirectToPage(new { id = Id });
    private Task<IActionResult> Act(Func<Task> action, string message) => RunAndRedirectAsync(action, message, Self);

    private async Task LoadAsync()
    {
        D = await plans.DetailAsync(Id, Ct);
        Departments = await directory.DepartmentsAsync(Ct);
        AllocationOptions = await plans.AllocationOptionsAsync(Id, Ct);
    }
}
