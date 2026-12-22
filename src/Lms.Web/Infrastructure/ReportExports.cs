using System.Globalization;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Xuất báo cáo ra Excel (.xlsx) và PDF. Ngày giờ đổi sang giờ doanh nghiệp trước khi ghi (file không lưu múi giờ).
/// Dùng chung cho trang Tuân thủ, Nhân viên của tôi, Thống kê khoá học. Giao diện English → tiêu đề cột, tên sheet, nhãn được dịch.
/// </summary>
public sealed class ReportExports(TenantTime time, IReportPdfRenderer pdf)
{
    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly string[] GroupHeaders = ["Nhóm", "Tổng", "Đúng hạn", "Trễ hạn", "Đang học", "Chưa học", "Quá hạn", "Miễn", "Tuân thủ %"];
    private static readonly string[] DetailHeaders =
        ["Đợt giao", "Họ tên", "Email", "Phòng ban", "Chu kỳ", "Ngày giao", "Hạn", "Hoàn thành lúc", "Tiến độ %", "Trạng thái", "Lý do miễn"];

    public TimeZoneInfo Zone => time.Zone;

    public string FileName(string stem, string ext) => $"{stem}-{time.ToLocal(DateTime.UtcNow):yyyyMMdd-HHmm}.{ext}";

    // ---------- Tuân thủ ----------
    public byte[] ComplianceXlsx(ComplianceReport r) => new XlsxWorkbook(Loc.Lookup)
        .AddSheet("Theo phòng ban", GroupHeaders, r.ByDepartment.Append(r.Totals).Select(GroupRow))
        .AddSheet("Theo đợt giao", GroupHeaders, r.ByAssignment.Select(GroupRow))
        .AddSheet("Chi tiết", DetailHeaders, r.Rows.Select(x => new object?[]
        {
            x.AssignmentTitle, x.Target.FullName, x.Target.Email, x.Target.Department, x.Target.Cycle, time.ToLocal(x.Target.AssignedAt),
            time.ToLocal(x.Target.DueAt), time.ToLocal(x.Target.CompletedAt), x.Target.ProgressPercent, ComplianceCalculator.Label(x.Target.State), x.Target.ExemptReason,
        }))
        .ToBytes();

    public byte[] CompliancePdf(ComplianceReport r, string title, string? filterText)
    {
        var t = r.Totals;
        var detail = r.Rows.OrderBy(x => x.Target.Department).ThenBy(x => x.Target.FullName).Select(x => (IReadOnlyList<string>)
        [
            x.Target.FullName, x.Target.Department ?? "", x.AssignmentTitle, time.Date(x.Target.DueAt), x.Target.CompletedAt is null ? "" : time.Date(x.Target.CompletedAt),
            $"{x.Target.ProgressPercent}%", ComplianceCalculator.Label(x.Target.State),
        ]).ToList();
        return Render(new PdfReport(title, Subtitle(filterText),
            [
                $"Lượt được giao: {t.Total}  ·  Tỷ lệ tuân thủ: {Pct(t.Rate)}  ·  Hoàn thành: {t.CompletedOnTime + t.CompletedLate} (trễ hạn {t.CompletedLate})  ·  " +
                $"Quá hạn: {t.Overdue}  ·  Chưa hoàn thành, còn hạn: {t.InProgress + t.NotStarted}  ·  Miễn: {t.Exempt}",
            ],
            [
                new PdfTable("Theo phòng ban", GroupColumns("Phòng ban"), r.ByDepartment.Select(GroupCells).ToList()),
                new PdfTable("Theo đợt giao", GroupColumns("Đợt giao"), r.ByAssignment.Select(GroupCells).ToList()),
                new PdfTable("Chi tiết nhân viên",
                [
                    new("Nhân viên", 2), new("Phòng ban", 1.6), new("Đợt giao", 2.4), new("Hạn", 0.9), new("Hoàn thành", 0.9),
                    new("Tiến độ", 0.7, true), new("Trạng thái", 1.3),
                ], detail),
            ], Accent));
    }

    // ---------- Tuân thủ theo kỳ ----------
    private static readonly string[] HistoryHeaders =
        ["Kỳ", "Lượt được giao", "Đúng hạn", "Trễ hạn", "Quá hạn", "Chưa xong, còn hạn", "Miễn", "Hoàn thành trong kỳ", "Quá hạn mới trong kỳ", "Tuân thủ %"];

    public byte[] HistoryXlsx(IEnumerable<PeriodStat> items) => XlsxWorkbook.Single("Tuân thủ theo kỳ", HistoryHeaders,
        items.Select(p => new object?[] { p.Period.Label, p.Total, p.CompletedOnTime, p.CompletedLate, p.Overdue, p.Pending, p.Exempt, p.CompletedInPeriod, p.BecameOverdueInPeriod, p.Rate }), Loc.Lookup);

    public byte[] HistoryPdf(IReadOnlyList<PeriodStat> items, string? filterText) => Render(new PdfReport("Tuân thủ đào tạo theo kỳ", Subtitle(filterText),
        items.Count == 0 ? [] : [$"Kỳ gần nhất ({items[^1].Period.Label}): tuân thủ {Pct(items[^1].Rate)}, quá hạn {items[^1].Overdue} lượt  ·  Kỳ đầu ({items[0].Period.Label}): {Pct(items[0].Rate)}"],
        [
            new PdfTable(null,
                [new("Kỳ", 1), new("Được giao", 1, true), new("Đúng hạn", 1, true), new("Trễ hạn", 1, true), new("Quá hạn", 1, true), new("Chưa xong, còn hạn", 1.3, true),
                 new("Miễn", 0.7, true), new("Hoàn thành trong kỳ", 1.3, true), new("Quá hạn mới", 1, true), new("Tuân thủ", 1, true)],
                items.Select(p => (IReadOnlyList<string>)[p.Period.Label, N(p.Total), N(p.CompletedOnTime), N(p.CompletedLate), N(p.Overdue), N(p.Pending), N(p.Exempt),
                    N(p.CompletedInPeriod), N(p.BecameOverdueInPeriod), Pct(p.Rate)]).ToList()),
        ], Accent));

    // ---------- Kế hoạch & ngân sách ----------
    public byte[] PlanXlsx(PlanDetail d)
    {
        var s = d.Summary;
        return new XlsxWorkbook(Loc.Lookup)
            .AddSheet("Tổng hợp", ["Chỉ tiêu", "Giá trị"],
            [
                ["Kế hoạch", d.Plan.Title], ["Năm", d.Plan.Year], ["Phạm vi", d.DepartmentName ?? "Toàn doanh nghiệp"], ["Trạng thái", PlanLabels.Of(d.Plan.Status)],
                ["Ngân sách", s.Budget], ["Dự toán", s.Estimated], ["Chưa phân bổ", s.Unallocated], ["Đã chi", s.Actual], ["Còn lại", s.Remaining],
                ["% sử dụng ngân sách", s.UsedPercent], ["Học viên mục tiêu", d.TotalTarget], ["Học viên hoàn thành", d.TotalCompleted], ["Chi phí / người hoàn thành", d.CostPerCompletion],
            ])
            .AddSheet("Hạng mục", ["Tháng", "Hạng mục", "Chương trình", "Hình thức", "Nhà cung cấp", "HV mục tiêu", "Dự toán", "Thực chi", "Chênh lệch", "Đợt giao", "Được giao", "Hoàn thành", "Chi phí/người", "Trạng thái"],
                d.Items.Select(r => new object?[]
                {
                    r.Item.PlannedMonth, r.Item.Title, r.ProgramName, PlanLabels.Of(r.Item.Delivery), r.Item.Provider, r.Item.TargetLearners, r.Item.EstimatedCost, r.Actual,
                    r.Item.EstimatedCost - r.Actual, r.AssignmentTitle, r.Assigned, r.Completed, r.CostPerCompletion, PlanLabels.Of(r.Item.Status),
                }))
            .AddSheet("Theo quý", ["Quý", "Dự toán", "Thực chi"], s.ByQuarter.Select(q => new object?[] { $"Quý {q.Quarter}", q.Estimated, q.Actual }))
            .AddSheet("Phân bổ phòng ban", ["Phòng ban", "Phân bổ", "Đã chi", "Còn lại", "% sử dụng"],
                (d.Allocations ?? []).Select(a => new object?[] { a.DepartmentName, a.Allocated, a.Spent, a.Remaining, a.UsedPercent })
                    .Append(["(Chưa phân bổ)", d.Unallocated, null, null, null]).Append(["(Chi phí không gắn phòng ban)", null, d.UnattributedSpent, null, null]))
            .AddSheet("Chi phí", ["Ngày", "Nội dung", "Hạng mục", "Phòng ban", "Loại", "Nhà cung cấp", "Số hoá đơn", "Số tiền"],
                d.Expenses.OrderBy(e => e.SpentOn).Select(e => new object?[]
                {
                    e.SpentOn, e.Description, d.Items.FirstOrDefault(r => r.Item.Id == e.ItemId)?.Item.Title ?? "(chung)", (d.Allocations ?? []).FirstOrDefault(a => a.DepartmentId == e.DepartmentId)?.DepartmentName, PlanLabels.Of(e.Category), e.Vendor, e.InvoiceNo, e.Amount,
                }))
            .ToBytes();
    }

    public byte[] PlanPdf(PlanDetail d)
    {
        var s = d.Summary;
        string M(decimal v) => PlanLabels.Money(v);
        return Render(new PdfReport($"{d.Plan.Title} ({d.Plan.Year})", Subtitle($"{d.DepartmentName ?? "Toàn doanh nghiệp"}  ·  {PlanLabels.Of(d.Plan.Status)}"),
            [
                $"Ngân sách: {M(s.Budget)}  ·  Dự toán: {M(s.Estimated)}  ·  Đã chi: {M(s.Actual)} ({s.UsedPercent.ToString("0.#", Vi)}%)  ·  Còn lại: {M(s.Remaining)}",
                $"Học viên hoàn thành / mục tiêu: {d.TotalCompleted}/{d.TotalTarget}" + (d.CostPerCompletion is { } c ? $"  ·  Chi phí bình quân: {M(c)}/người" : "")
                    + (s.OverBudget ? "  ·  VƯỢT NGÂN SÁCH" : s.EstimateOverBudget ? "  ·  Dự toán vượt ngân sách" : ""),
            ],
            [
                new PdfTable("Hạng mục đào tạo",
                    [new("Tháng", 0.6), new("Hạng mục", 3), new("Hình thức", 1), new("HV", 0.6, true), new("Dự toán", 1.3, true), new("Thực chi", 1.3, true),
                     new("Hoàn thành", 1, true), new("Trạng thái", 1.1)],
                    d.Items.Select(r => (IReadOnlyList<string>)[$"T{r.Item.PlannedMonth}", r.Item.Title + (r.ProgramName is null ? "" : $" — {r.ProgramName}"), PlanLabels.Of(r.Item.Delivery),
                        N(r.Item.TargetLearners), M(r.Item.EstimatedCost), M(r.Actual) + (r.Overrun ? " (!)" : ""), r.AssignmentTitle is null ? "" : $"{r.Completed}/{r.Assigned}",
                        PlanLabels.Of(r.Item.Status)]).ToList()),
                new PdfTable("Theo quý", [new("Quý", 1), new("Dự toán", 2, true), new("Thực chi", 2, true), new("Chênh lệch", 2, true)],
                    s.ByQuarter.Select(q => (IReadOnlyList<string>)[$"Quý {q.Quarter}", M(q.Estimated), M(q.Actual), M(q.Estimated - q.Actual)]).ToList()),
                new PdfTable("Thực chi theo loại", [new("Loại chi phí", 3), new("Số tiền", 2, true), new("Tỷ trọng", 1, true)],
                    s.ByCategory.Select(kv => (IReadOnlyList<string>)[PlanLabels.Of(kv.Key), M(kv.Value), s.Actual == 0 ? "" : Pct(Math.Round(kv.Value * 100m / s.Actual, 1))]).ToList()),
                .. (d.Allocations is { Count: > 0 } al
                    ? new[] { new PdfTable("Phân bổ ngân sách theo phòng ban", [new("Phòng ban", 3), new("Phân bổ", 2, true), new("Đã chi", 2, true), new("Còn lại", 2, true), new("Sử dụng", 1, true)],
                        al.Select(a => (IReadOnlyList<string>)[a.DepartmentName, M(a.Allocated), M(a.Spent), M(a.Remaining), Pct(a.UsedPercent)]).ToList()) }
                    : Array.Empty<PdfTable>()),
            ], Accent));
    }

    // ---------- Thống kê khoá học ----------
    private static readonly string[] CourseHeaders = ["Mã", "Khoá học", "Ghi danh", "Đang học", "Hoàn thành", "Tỷ lệ hoàn thành %", "Tiến độ TB %"];

    public byte[] CoursesXlsx(IEnumerable<CourseStat> items) => XlsxWorkbook.Single("Thống kê khoá học", CourseHeaders,
        items.Select(c => new object?[] { c.Code, c.Title, c.Enrolled, c.InProgress, c.Completed, c.CompletionRate, c.AvgProgress }), Loc.Lookup);

    public byte[] CoursesPdf(IReadOnlyList<CourseStat> items) => Render(new PdfReport("Thống kê khoá học", Subtitle(null),
        [$"Số khoá học: {items.Count}  ·  Tổng lượt ghi danh: {items.Sum(c => c.Enrolled)}  ·  Tổng lượt hoàn thành: {items.Sum(c => c.Completed)}"],
        [
            new PdfTable(null,
                [new("Mã", 0.8), new("Khoá học", 3.2), new("Ghi danh", 0.8, true), new("Đang học", 0.8, true), new("Hoàn thành", 0.9, true),
                 new("Tỷ lệ hoàn thành", 1, true), new("Tiến độ TB", 0.8, true)],
                items.Select(c => (IReadOnlyList<string>)[c.Code, c.Title, N(c.Enrolled), N(c.InProgress), N(c.Completed), Pct(c.CompletionRate), $"{c.AvgProgress}%"]).ToList()),
        ], Accent));

    // ---------- Chung ----------
    private string Accent => time.Tenant?.PrimaryColor ?? "#0f6cbd";

    /// <summary>PDF theo ngôn ngữ người tải (giao diện English → dịch tiêu đề, cột, nhãn theo từ điển).</summary>
    private byte[] Render(PdfReport report) => pdf.Render(Loc.IsEnglish ? report.Translate(Loc.Lookup) : report);

    private string Subtitle(string? filterText) =>
        $"{time.Tenant?.Name}  ·  Xuất lúc {time.Format(DateTime.UtcNow)}" + (string.IsNullOrWhiteSpace(filterText) ? "" : $"  ·  {filterText}");

    private static object?[] GroupRow(ComplianceGroup g) =>
        [g.Name, g.Total, g.CompletedOnTime, g.CompletedLate, g.InProgress, g.NotStarted, g.Overdue, g.Exempt, g.Rate];

    private static IReadOnlyList<PdfColumn> GroupColumns(string first) =>
    [
        new(first, 3), new("Tổng", 0.7, true), new("Đúng hạn", 0.8, true), new("Trễ hạn", 0.8, true), new("Đang học", 0.8, true),
        new("Chưa học", 0.8, true), new("Quá hạn", 0.8, true), new("Miễn", 0.6, true), new("Tuân thủ", 0.9, true),
    ];

    private static IReadOnlyList<string> GroupCells(ComplianceGroup g) =>
        [g.Name, N(g.Total), N(g.CompletedOnTime), N(g.CompletedLate), N(g.InProgress), N(g.NotStarted), N(g.Overdue), N(g.Exempt), Pct(g.Rate)];

    private static string N(int v) => v.ToString("#,0", Vi);
    private static string Pct(decimal v) => v.ToString("0.#", Vi) + "%";
}
