using System.Globalization;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Text;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Xuất báo cáo ra Excel (.xlsx) và PDF. Ngày giờ đổi sang giờ doanh nghiệp trước khi ghi (file không lưu múi giờ).
/// Dùng chung cho trang Tuân thủ, Nhân viên của tôi, Thống kê khoá học.
/// </summary>
public sealed class ReportExports(TenantTime time, IReportPdfRenderer pdf)
{
    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly string[] GroupHeaders = ["Nhóm", "Tổng", "Đúng hạn", "Trễ hạn", "Đang học", "Chưa học", "Quá hạn", "Miễn", "Tuân thủ %"];
    private static readonly string[] DetailHeaders =
        ["Đợt giao", "Họ tên", "Email", "Phòng ban", "Chu kỳ", "Ngày giao", "Hạn", "Hoàn thành lúc", "Tiến độ %", "Trạng thái", "Lý do miễn"];

    public string FileName(string stem, string ext) => $"{stem}-{time.ToLocal(DateTime.UtcNow):yyyyMMdd-HHmm}.{ext}";

    // ---------- Tuân thủ ----------
    public byte[] ComplianceXlsx(ComplianceReport r) => new XlsxWorkbook()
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
        return pdf.Render(new PdfReport(title, Subtitle(filterText),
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

    // ---------- Thống kê khoá học ----------
    private static readonly string[] CourseHeaders = ["Mã", "Khoá học", "Ghi danh", "Đang học", "Hoàn thành", "Tỷ lệ hoàn thành %", "Tiến độ TB %"];

    public byte[] CoursesXlsx(IEnumerable<CourseStat> items) => XlsxWorkbook.Single("Thống kê khoá học", CourseHeaders,
        items.Select(c => new object?[] { c.Code, c.Title, c.Enrolled, c.InProgress, c.Completed, c.CompletionRate, c.AvgProgress }));

    public byte[] CoursesPdf(IReadOnlyList<CourseStat> items) => pdf.Render(new PdfReport("Thống kê khoá học", Subtitle(null),
        [$"Số khoá học: {items.Count}  ·  Tổng lượt ghi danh: {items.Sum(c => c.Enrolled)}  ·  Tổng lượt hoàn thành: {items.Sum(c => c.Completed)}"],
        [
            new PdfTable(null,
                [new("Mã", 0.8), new("Khoá học", 3.2), new("Ghi danh", 0.8, true), new("Đang học", 0.8, true), new("Hoàn thành", 0.9, true),
                 new("Tỷ lệ hoàn thành", 1, true), new("Tiến độ TB", 0.8, true)],
                items.Select(c => (IReadOnlyList<string>)[c.Code, c.Title, N(c.Enrolled), N(c.InProgress), N(c.Completed), Pct(c.CompletionRate), $"{c.AvgProgress}%"]).ToList()),
        ], Accent));

    // ---------- Chung ----------
    private string Accent => time.Tenant?.PrimaryColor ?? "#0f6cbd";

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
