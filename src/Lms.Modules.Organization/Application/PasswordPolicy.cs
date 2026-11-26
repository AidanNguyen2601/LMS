namespace Lms.Modules.Organization.Application;

/// <summary>Chính sách mật khẩu: tối thiểu 8 ký tự, có chữ hoa, chữ thường, chữ số.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    public static IReadOnlyList<string> Validate(string? password)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password) || password.Length < MinLength) errors.Add($"Mật khẩu tối thiểu {MinLength} ký tự.");
        if (password is not null)
        {
            if (!password.Any(char.IsUpper)) errors.Add("Mật khẩu cần ít nhất một chữ hoa.");
            if (!password.Any(char.IsLower)) errors.Add("Mật khẩu cần ít nhất một chữ thường.");
            if (!password.Any(char.IsDigit)) errors.Add("Mật khẩu cần ít nhất một chữ số.");
        }
        return errors;
    }

    /// <summary>Sinh mật khẩu tạm đạt chính sách (dùng khi đặt lại mật khẩu).</summary>
    public static string GenerateTemporary()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnpqrstuvwxyz", digits = "23456789";
        Func<int, int> rnd = System.Security.Cryptography.RandomNumberGenerator.GetInt32;
        var chars = new List<char>
        {
            upper[rnd(upper.Length)], lower[rnd(lower.Length)], digits[rnd(digits.Length)],
        };
        var all = upper + lower + digits;
        while (chars.Count < 12) chars.Add(all[rnd(all.Length)]);
        return new string(chars.OrderBy(_ => rnd(1000)).ToArray());
    }
}
