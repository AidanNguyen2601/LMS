using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace Lms.Web.Infrastructure;

/// <summary>
/// fetch URL của cmi5: mỗi lần khởi chạy AU cấp một mã dùng một lần (hết hạn sau 2 giờ). AU đổi mã lấy auth-token.
/// LRS của hệ thống xác thực bằng cookie phiên học (AU chạy cùng origin trong iframe) nên auth-token chỉ để AU đúng chuẩn hoạt động.
/// Lưu trong bộ nhớ máy chủ: nhiều máy chủ cần sticky session cho trang học cmi5.
/// </summary>
public static class Cmi5Fetch
{
    public static string Issue(IMemoryCache cache, Guid userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        cache.Set("cmi5:" + token, userId, TimeSpan.FromHours(2));
        return token;
    }

    /// <summary>Đúng người, chưa dùng → auth-token (Base64); dùng lại/hết hạn/người khác → null.</summary>
    public static string? Redeem(IMemoryCache cache, string? token, Guid userId)
    {
        if (string.IsNullOrEmpty(token) || !cache.TryGetValue("cmi5:" + token, out Guid owner) || owner != userId) return null;
        cache.Remove("cmi5:" + token);
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
    }
}
