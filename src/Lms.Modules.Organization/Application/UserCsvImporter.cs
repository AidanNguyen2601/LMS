using Lms.SharedKernel.Text;

namespace Lms.Modules.Organization.Application;

public sealed record UserImportRow(int Line, string? EmployeeCode, string FullName, string Email, string? DepartmentCode,
    string? JobTitleCode, string? ManagerEmail, DateOnly? HireDate, bool Active);

public sealed record UserImportParseResult(IReadOnlyList<UserImportRow> Rows, IReadOnlyList<string> Errors);

/// <summary>
/// Đọc file CSV nhân sự (xuất từ HRM). Cột: MaNV, HoTen, Email, MaPhongBan, MaChucDanh, EmailQuanLy, NgayVaoLam (yyyy-MM-dd), TrangThai (1/0).
/// Chấp nhận cả tên cột tiếng Anh: EmployeeCode, FullName, Email, DepartmentCode, JobTitleCode, ManagerEmail, HireDate, Active.
/// </summary>
public static class UserCsvImporter
{
    public static readonly string[] Template = ["MaNV", "HoTen", "Email", "MaPhongBan", "MaChucDanh", "EmailQuanLy", "NgayVaoLam", "TrangThai"];

    public static UserImportParseResult Parse(string csv)
    {
        var rows = new List<UserImportRow>();
        var errors = new List<string>();
        var records = Csv.ParseWithHeader(csv);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var line = 1;
        foreach (var r in records)
        {
            line++;
            string Get(params string[] names) => names.Select(n => r.TryGetValue(n, out var v) ? v : null).FirstOrDefault(v => v is not null) ?? "";
            var email = Get("Email").Trim();
            var name = Get("HoTen", "FullName").Trim();
            if (!TextUtil.IsValidEmail(email)) { errors.Add($"Dòng {line}: email '{email}' không hợp lệ."); continue; }
            if (string.IsNullOrWhiteSpace(name)) { errors.Add($"Dòng {line}: thiếu họ tên."); continue; }
            if (!seen.Add(email)) { errors.Add($"Dòng {line}: email {email} bị trùng trong file."); continue; }

            DateOnly? hire = null;
            var hireText = Get("NgayVaoLam", "HireDate");
            if (!string.IsNullOrWhiteSpace(hireText))
            {
                if (DateOnly.TryParseExact(hireText, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], out var d)) hire = d;
                else errors.Add($"Dòng {line}: ngày vào làm '{hireText}' không đúng định dạng (yyyy-MM-dd hoặc dd/MM/yyyy), đã bỏ qua ngày.");
            }
            var status = Get("TrangThai", "Active").Trim().ToLowerInvariant();
            var active = status is "" or "1" or "true" or "active" or "đang làm" or "dang lam";
            rows.Add(new UserImportRow(line, NullIfEmpty(Get("MaNV", "EmployeeCode")), name, email,
                NullIfEmpty(Get("MaPhongBan", "DepartmentCode")), NullIfEmpty(Get("MaChucDanh", "JobTitleCode")),
                NullIfEmpty(Get("EmailQuanLy", "ManagerEmail")), hire, active));
        }
        if (records.Count == 0) errors.Add("File trống hoặc thiếu dòng tiêu đề.");
        return new UserImportParseResult(rows, errors);
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
