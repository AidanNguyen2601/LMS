using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

public sealed record ReportColumn(string Key, string Label);

/// <summary>
/// Một dòng dữ liệu thô của báo cáo tự dựng. Status: khoá trạng thái để lọc (hạng mục với chi phí). Completed: tính vào "đã hoàn thành/đạt/còn hiệu lực".
/// Exempt: không tính vào tỷ lệ. Progress: tiến độ hoặc điểm %. Amount: số tiền (chi phí).
/// </summary>
public sealed record ReportRecord(IReadOnlyDictionary<string, object?> Values, string Status, bool Completed, bool Exempt, decimal Progress, decimal Amount = 0);

public sealed record ReportTable(IReadOnlyList<string> Headers, IReadOnlyList<object?[]> Rows);

/// <summary>Điều kiện lấy dữ liệu: UserIds null = toàn doanh nghiệp; Since: chỉ lấy dữ liệu từ thời điểm này (UTC).</summary>
public sealed record ReportQuery(IReadOnlyCollection<Guid>? UserIds, Guid? DepartmentId, DateTime? Since, TimeZoneInfo Zone);

/// <summary>Nguồn dữ liệu báo cáo nằm ở module khác (VD kết quả thi, chứng chỉ) — cài ở Infrastructure để giữ ranh giới module.</summary>
public interface IReportRecordSource
{
    ReportDataset Dataset { get; }
    Task<List<ReportRecord>> LoadAsync(ReportQuery query, CancellationToken ct = default);
}

public static class ExpenseLabels
{
    public static string Of(ExpenseCategory c) => c switch
    {
        ExpenseCategory.Instructor => "Giảng viên", ExpenseCategory.Venue => "Địa điểm", ExpenseCategory.Material => "Tài liệu",
        ExpenseCategory.Travel => "Đi lại, lưu trú", ExpenseCategory.ExternalCourse => "Khoá học bên ngoài", ExpenseCategory.Platform => "Nền tảng, bản quyền", _ => "Khác",
    };
}

/// <summary>Danh mục nguồn dữ liệu, cột, bộ lọc và gộp nhóm của báo cáo tự dựng (logic thuần).</summary>
public static class CustomReportRules
{
    private static readonly ReportColumn[] Person =
    [
        new("name", "Họ tên"), new("email", "Email"), new("department", "Phòng ban"),
    ];

    public static string DatasetLabel(ReportDataset d) => d switch
    {
        ReportDataset.Assignments => "đào tạo được giao",
        ReportDataset.Enrollments => "ghi danh khoá học",
        ReportDataset.ExamAttempts => "kết quả thi",
        ReportDataset.Certificates => "chứng chỉ",
        ReportDataset.Expenses => "chi phí đào tạo",
        _ => d.ToString(),
    };

    /// <summary>Nguồn chỉ dành cho người xem được báo cáo toàn doanh nghiệp (không gắn với nhân viên cụ thể).</summary>
    public static bool RequiresOrgScope(ReportDataset d) => d == ReportDataset.Expenses;

    public static IReadOnlyList<ReportColumn> Columns(ReportDataset dataset) => dataset switch
    {
        ReportDataset.Assignments =>
            [new("title", "Đợt giao"), .. Person, new("status", "Trạng thái"), new("progress", "Tiến độ %"), new("start", "Ngày giao"), new("due", "Hạn"), new("done", "Hoàn thành lúc")],
        ReportDataset.Enrollments =>
            [new("title", "Khoá học"), new("code", "Mã khoá"), .. Person, new("status", "Trạng thái"), new("progress", "Tiến độ %"), new("start", "Ngày ghi danh"), new("due", "Hạn"), new("done", "Hoàn thành lúc")],
        ReportDataset.ExamAttempts =>
            [new("title", "Đề thi"), .. Person, new("attempt", "Lần thi"), new("status", "Trạng thái"), new("score", "Điểm %"), new("start", "Bắt đầu"), new("done", "Nộp lúc"), new("violations", "Vi phạm giám sát")],
        ReportDataset.Certificates =>
            [new("title", "Chứng chỉ"), new("code", "Mã chứng chỉ"), .. Person, new("status", "Trạng thái"), new("score", "Điểm"), new("start", "Ngày cấp"), new("due", "Hết hạn")],
        ReportDataset.Expenses =>
            [new("plan", "Kế hoạch"), new("year", "Năm"), new("status", "Hạng mục chi"), new("description", "Nội dung"), new("department", "Phòng ban"), new("amount", "Số tiền"),
             new("vendor", "Nhà cung cấp"), new("invoice", "Số hoá đơn"), new("start", "Ngày chi")],
        _ => [],
    };

    /// <summary>Giá trị lọc "Trạng thái" (với chi phí: hạng mục chi).</summary>
    public static IReadOnlyList<ReportColumn> Statuses(ReportDataset dataset) => dataset switch
    {
        ReportDataset.Assignments => Enum.GetValues<ComplianceState>().Select(s => new ReportColumn(s.ToString(), ComplianceCalculator.Label(s))).ToList(),
        ReportDataset.Enrollments => [new("NotStarted", "Chưa học"), new("InProgress", "Đang học"), new("Completed", "Hoàn thành")],
        ReportDataset.ExamAttempts => [new("Passed", "Đạt"), new("Failed", "Không đạt"), new("PendingReview", "Chờ chấm"), new("InProgress", "Đang làm")],
        ReportDataset.Certificates => [new("Valid", "Còn hiệu lực"), new("Expired", "Hết hạn"), new("Revoked", "Đã thu hồi")],
        ReportDataset.Expenses => Enum.GetValues<ExpenseCategory>().Select(c => new ReportColumn(c.ToString(), ExpenseLabels.Of(c))).ToList(),
        _ => [],
    };

    public static string StatusLabel(ReportDataset dataset) => dataset == ReportDataset.Expenses ? "Hạng mục chi" : "Trạng thái";

    public static IReadOnlyList<ReportColumn> Groups(ReportDataset dataset) =>
        Columns(dataset).Where(c => c.Key is "title" or "department" or "status" or "plan" or "year").ToList();

    /// <summary>Cột hợp lệ theo thứ tự trong danh mục; bỏ khoá lạ. Không chọn cột nào → lấy tất cả.</summary>
    public static List<ReportColumn> Selected(ReportDataset dataset, string? columns)
    {
        var keys = (columns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var all = Columns(dataset);
        var picked = all.Where(c => keys.Contains(c.Key)).ToList();
        return picked.Count > 0 ? picked : all.ToList();
    }

    /// <summary>Tiêu đề bảng khi gộp nhóm (sau cột tên nhóm).</summary>
    public static string[] GroupHeaders(ReportDataset dataset) => dataset switch
    {
        ReportDataset.ExamAttempts => ["Số lượt thi", "Đạt", "Tỷ lệ đạt %", "Điểm TB %"],
        ReportDataset.Certificates => ["Số chứng chỉ", "Còn hiệu lực", "Tỷ lệ còn hiệu lực %"],
        ReportDataset.Expenses => ["Số khoản chi", "Tổng chi phí"],
        _ => ["Số dòng", "Đã hoàn thành", "Tỷ lệ hoàn thành %", "Tiến độ TB %"],
    };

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
            .Select(g => Summarize(dataset, g.Key, g.ToList()))
            .ToList();
        return new ReportTable([group.Label, .. GroupHeaders(dataset)], rows);
    }

    private static object?[] Summarize(ReportDataset dataset, string key, List<ReportRecord> g)
    {
        if (dataset == ReportDataset.Expenses) return [key, g.Count, g.Sum(r => r.Amount)];
        var counted = g.Count(r => !r.Exempt);   // người được miễn không tính vào tỷ lệ
        var done = g.Count(r => r.Completed);
        var rate = counted == 0 ? 0m : Math.Round(done * 100m / counted, 1);
        if (dataset == ReportDataset.Certificates) return [key, g.Count, done, rate];
        return [key, g.Count, done, rate, (int)Math.Round(g.Average(r => r.Progress))];
    }
}
