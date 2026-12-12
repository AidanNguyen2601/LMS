namespace Lms.SharedKernel.Errors;

/// <summary>Lỗi nghiệp vụ có thông báo hiển thị được cho người dùng (tiếng Việt).</summary>
public class AppException : Exception
{
    public AppException(string message) : base(message) { }
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string what) : base($"Không tìm thấy {what}.") { }
}

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này.") : base(message) { }
}

public sealed class ValidationException : AppException
{
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public ValidationException(string message) : base(message) =>
        Errors = new Dictionary<string, string[]> { [""] = [message] };

    public ValidationException(IDictionary<string, string[]> errors)
        : base(string.Join(" ", errors.SelectMany(e => e.Value))) =>
        Errors = new Dictionary<string, string[]>(errors);
}

/// <summary>Gom lỗi kiểm tra dữ liệu rồi ném một lần.</summary>
public sealed class Guard
{
    private readonly Dictionary<string, List<string>> _errors = new();

    public Guard Require(bool condition, string field, string message)
    {
        if (!condition)
        {
            if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = [];
            list.Add(message);
        }
        return this;
    }

    public Guard NotEmpty(string? value, string field, string label) =>
        Require(!string.IsNullOrWhiteSpace(value), field, $"{label} không được để trống.");

    public Guard MaxLength(string? value, int max, string field, string label) =>
        Require(value is null || value.Length <= max, field, $"{label} tối đa {max} ký tự.");

    public void ThrowIfInvalid()
    {
        if (_errors.Count > 0)
            throw new ValidationException(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
    }
}

/// <summary>Xung đột dữ liệu (HTTP 409): VD gửi lại statement xAPI cùng id nhưng nội dung khác.</summary>
public sealed class ConflictException(string message) : AppException(message);
