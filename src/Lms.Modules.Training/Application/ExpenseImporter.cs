using System.Globalization;
using Lms.Modules.Training.Domain;

namespace Lms.Modules.Training.Application;

public sealed record ExpenseImportRow(int Line, DateOnly SpentOn, string? ItemTitle, ExpenseCategory Category, string Description, decimal Amount,
    string? Vendor, string? InvoiceNo, string? Department);

public sealed record ExpenseParseResult(IReadOnlyList<ExpenseImportRow> Rows, IReadOnlyList<string> Errors);

/// <summary>
/// Đọc bảng chi phí (CSV hoặc Excel đã chuyển thành từ điển theo tiêu đề). Cột: NgayChi, HangMuc, Loai, NoiDung, SoTien, NhaCungCap, SoHoaDon, PhongBan
/// (hoặc tên tiếng Anh SpentOn, Item, Category, Description, Amount, Vendor, InvoiceNo, Department). Tất cả hợp lệ mới nhập (không nhập một phần).
/// </summary>
public static class ExpenseImporter
{
    public const int MaxRows = 2000;
    public static readonly string[] Template = ["NgayChi", "HangMuc", "Loai", "NoiDung", "SoTien", "NhaCungCap", "SoHoaDon", "PhongBan"];

    private static readonly (string[] Names, ExpenseCategory Value)[] CategoryNames =
    [
        (["giảng viên", "giang vien", "instructor"], ExpenseCategory.Instructor),
        (["địa điểm", "dia diem", "venue", "hội trường"], ExpenseCategory.Venue),
        (["tài liệu", "tai lieu", "material"], ExpenseCategory.Material),
        (["đi lại, lưu trú", "đi lại", "lưu trú", "di lai", "travel"], ExpenseCategory.Travel),
        (["khoá học bên ngoài", "khóa học bên ngoài", "khoá học ngoài", "khóa học ngoài", "externalcourse", "external"], ExpenseCategory.ExternalCourse),
        (["nền tảng, bản quyền", "nền tảng", "bản quyền", "nen tang", "platform"], ExpenseCategory.Platform),
        (["khác", "khac", "other"], ExpenseCategory.Other),
    ];

    public static ExpenseParseResult Parse(IReadOnlyList<Dictionary<string, string>> records)
    {
        var rows = new List<ExpenseImportRow>();
        var errors = new List<string>();
        if (records.Count == 0) return new(rows, ["File trống hoặc thiếu dòng tiêu đề."]);
        if (records.Count > MaxRows) return new(rows, [$"File có {records.Count} dòng, tối đa {MaxRows} dòng mỗi lần nhập."]);
        var line = 1;
        foreach (var r in records)
        {
            line++;
            string Get(params string[] names) => names.Select(n => r.TryGetValue(n, out var v) ? v : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";
            var desc = Get("NoiDung", "Description");
            var amountText = Get("SoTien", "Amount");
            var dateText = Get("NgayChi", "SpentOn");
            if (desc.Length == 0 && amountText.Length == 0 && dateText.Length == 0) continue;   // dòng trống
            var lineErrors = new List<string>();
            if (desc.Length == 0) lineErrors.Add("thiếu nội dung chi");
            else if (desc.Length > 500) lineErrors.Add("nội dung chi quá 500 ký tự");
            if (!TryParseMoney(amountText, out var amount) || amount <= 0) lineErrors.Add($"số tiền '{amountText}' không hợp lệ (phải lớn hơn 0)");
            if (!TryParseDate(dateText, out var date)) lineErrors.Add($"ngày chi '{dateText}' không đúng định dạng (yyyy-MM-dd hoặc dd/MM/yyyy)");
            var catText = Get("Loai", "Category");
            var cat = ExpenseCategory.Other;
            if (catText.Length > 0 && !TryParseCategory(catText, out cat)) lineErrors.Add($"loại chi '{catText}' không nhận ra");
            var vendor = Get("NhaCungCap", "Vendor"); var invoice = Get("SoHoaDon", "InvoiceNo");
            if (vendor.Length > 200) lineErrors.Add("nhà cung cấp quá 200 ký tự");
            if (invoice.Length > 100) lineErrors.Add("số hoá đơn quá 100 ký tự");
            if (lineErrors.Count > 0) { errors.Add($"Dòng {line}: {string.Join("; ", lineErrors)}."); continue; }
            rows.Add(new ExpenseImportRow(line, date, NullIfEmpty(Get("HangMuc", "Item")), cat, desc, amount, NullIfEmpty(vendor), NullIfEmpty(invoice), NullIfEmpty(Get("PhongBan", "Department"))));
        }
        if (rows.Count == 0 && errors.Count == 0) errors.Add("Không có dòng chi phí nào.");
        return new(rows, errors);
    }

    public static bool TryParseCategory(string text, out ExpenseCategory cat)
    {
        var t = text.Trim().ToLowerInvariant();
        foreach (var (names, value) in CategoryNames)
            if (names.Contains(t)) { cat = value; return true; }
        cat = ExpenseCategory.Other;
        return false;
    }

    public static bool TryParseDate(string text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (DateOnly.TryParseExact(text.Trim(), ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return true;
        // Ô ngày của Excel được lưu là số serial (ngày kể từ 1900)
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000)
        {
            date = DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial)));
            return true;
        }
        return false;
    }

    /// <summary>Số tiền: 1500000, 1.500.000, 1,500,000, 1.500.000,50, "1 500 000 đ"...</summary>
    public static bool TryParseMoney(string text, out decimal amount)
    {
        amount = 0;
        var s = new string((text ?? "").Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray());
        if (s.Length == 0 || s.Contains('-')) return false;
        var lastDot = s.LastIndexOf('.'); var lastComma = s.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
        {
            var dec = lastDot > lastComma ? '.' : ',';
            var thousands = dec == '.' ? ',' : '.';
            s = s.Replace(thousands.ToString(), "").Replace(dec, '.');
        }
        else if (lastDot >= 0 || lastComma >= 0)
        {
            var sep = lastDot >= 0 ? '.' : ',';
            var count = s.Count(c => c == sep);
            var after = s.Length - s.LastIndexOf(sep) - 1;
            // Nhiều dấu, hoặc đúng 3 chữ số sau dấu → dấu phân cách hàng nghìn; còn lại là dấu thập phân
            s = count > 1 || after == 3 ? s.Replace(sep.ToString(), "") : s.Replace(sep, '.');
        }
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount) && amount < 1_000_000_000_000m;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Phân bổ ngân sách kế hoạch cho các phòng ban con và theo dõi thực chi theo phòng ban (tính thuần để dễ kiểm thử).</summary>
public static class AllocationCalculator
{
    public sealed record Allocation(Guid DepartmentId, decimal Amount);
    public sealed record Row(Guid DepartmentId, decimal Allocated, decimal Spent, decimal Remaining, decimal UsedPercent, bool Over);
    public sealed record Summary(IReadOnlyList<Row> Rows, decimal TotalAllocated, decimal Unallocated, decimal UnattributedSpent);

    /// <summary>Lỗi phân bổ (rỗng = hợp lệ): số tiền không âm, mỗi phòng ban một lần, thuộc phạm vi cho phép, tổng không vượt ngân sách.</summary>
    public static List<string> Validate(decimal budget, IReadOnlyList<Allocation> allocations, IReadOnlySet<Guid> allowedDepartments)
    {
        var errors = new List<string>();
        if (allocations.Any(a => a.Amount < 0)) errors.Add("Số tiền phân bổ không được âm.");
        if (allocations.GroupBy(a => a.DepartmentId).Any(g => g.Count() > 1)) errors.Add("Một phòng ban chỉ được phân bổ một lần.");
        if (allocations.Any(a => !allowedDepartments.Contains(a.DepartmentId))) errors.Add("Chỉ phân bổ cho phòng ban con thuộc phạm vi kế hoạch.");
        var total = allocations.Sum(a => a.Amount);
        if (total > budget) errors.Add($"Tổng phân bổ ({total:N0} đ) vượt ngân sách kế hoạch ({budget:N0} đ).");
        return errors;
    }

    public static Summary Summarize(decimal budget, IReadOnlyList<Allocation> allocations, IReadOnlyDictionary<Guid, decimal> spentByDepartment, decimal totalSpent)
    {
        var rows = allocations.Where(a => a.Amount > 0 || spentByDepartment.GetValueOrDefault(a.DepartmentId) > 0).Select(a =>
        {
            var spent = spentByDepartment.GetValueOrDefault(a.DepartmentId);
            return new Row(a.DepartmentId, a.Amount, spent, a.Amount - spent, a.Amount > 0 ? Math.Round(spent / a.Amount * 100, 1) : (spent > 0 ? 100 : 0), spent > a.Amount);
        }).ToList();
        var attributed = rows.Sum(r => r.Spent);
        return new Summary(rows, allocations.Sum(a => a.Amount), budget - allocations.Sum(a => a.Amount), totalSpent - attributed);
    }
}
