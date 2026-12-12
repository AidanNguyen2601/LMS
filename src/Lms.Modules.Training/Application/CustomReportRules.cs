using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

public sealed record ReportColumn(string Key, string Label);

/// <summary>Một dòng dữ liệu thô của báo cáo tự dựng.</summary>
public sealed record ReportRecord(IReadOnlyDictionary<string, object?> Values, string Status, bool Completed, bool Exempt, int Progress);

public sealed record ReportTable(IReadOnlyList<string> Headers, IReadOnlyList<object?[]> Rows);

/// <summary>Danh mục cột, bộ lọc và gộp nhóm của báo cáo tự dựng (logic thuần).</summary>
public static class CustomReportRules
{
    private static readonly ReportColumn[] Person =
    [
        new("name", "Họ tên"), new("email", "Email"), new("department", "Phòng ban"),
    ];

    public static IReadOnlyList<ReportColumn> Columns(ReportDataset dataset) => dataset == ReportDataset.Assignments
        ? [new("title", "Đợt giao"), .. Person, new("status", "Trạng thái"), new("progress", "Tiến độ %"), new("start", "Ngày giao"), new("due", "Hạn"), new("done", "Hoàn thành lúc")]
        : [new("title", "Khoá học"), new("code", "Mã khoá"), .. Person, new("status", "Trạng thái"), new("progress", "Tiến độ %"), new("start", "Ngày ghi danh"), new("due", "Hạn"), new("done", "Hoàn thành lúc")];

    public static IReadOnlyList<ReportColumn> Statuses(ReportDataset dataset) => dataset == ReportDataset.Assignments
        ? Enum.GetValues<ComplianceState>().Select(s => new ReportColumn(s.ToString(), ComplianceCalculator.Label(s))).ToList()
        : [new("NotStarted", "Chưa học"), new("InProgress", "Đang học"), new("Completed", "Hoàn thành")];

    public static IReadOnlyList<ReportColumn> Groups(ReportDataset dataset) =>
        Columns(dataset).Where(c => c.Key is "title" or "department" or "status").ToList();

    /// <summary>Cột hợp lệ theo thứ tự trong danh mục; bỏ khoá lạ. Không chọn cột nào → lấy tất cả.</summary>
    public static List<ReportColumn> Selected(ReportDataset dataset, string? columns)
    {
        var keys = (columns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var all = Columns(dataset);
        var picked = all.Where(c => keys.Contains(c.Key)).ToList();
        return picked.Count > 0 ? picked : all.ToList();
    }

    public static ReportTable Build(ReportDataset dataset, IEnumerable<ReportRecord> records, string? columns, string? status, string? groupBy)
    {
        var list = records.Where(r => string.IsNullOrEmpty(status) || r.Status == status).ToList();
        var group = Groups(dataset).FirstOrDefault(c => c.Key == groupBy);
        if (group is null)
        {
            var cols = Selected(dataset, columns);
            return new ReportTable(cols.Select(c => c.Label).ToList(),
                list.Select(r => cols.Select(c => r.Values.GetValueOrDefault(c.Key)).ToArray()).ToList());
        }
        var rows = list.GroupBy(r => r.Values.GetValueOrDefault(group.Key)?.ToString() is { Length: > 0 } k ? k : "(Chưa có)")
            .OrderBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g =>
            {
                var counted = g.Count(r => !r.Exempt);   // người được miễn không tính vào tỷ lệ
                var done = g.Count(r => r.Completed);
                return new object?[] { g.Key, g.Count(), done, counted == 0 ? 0m : Math.Round(done * 100m / counted, 1), (int)Math.Round(g.Average(r => r.Progress)) };
            }).ToList();
        return new ReportTable([group.Label, "Số dòng", "Đã hoàn thành", "Tỷ lệ hoàn thành %", "Tiến độ TB %"], rows);
    }
}
