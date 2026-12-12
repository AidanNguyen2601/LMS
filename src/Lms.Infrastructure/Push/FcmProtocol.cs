using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lms.Infrastructure.Push;

/// <summary>Phần thuần của giao thức FCM HTTP v1 và OAuth2 service account (xem tests).</summary>
public static class FcmProtocol
{
    public const string Scope = "https://www.googleapis.com/auth/firebase.messaging";

    /// <summary>Thân yêu cầu POST /v1/projects/{id}/messages:send. data chỉ chứa chuỗi; link là đường dẫn tương đối để app mở đúng màn hình.</summary>
    public static string BuildMessage(string token, string title, string body, string? link)
    {
        static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
        var data = new Dictionary<string, string>();
        if (!string.IsNullOrEmpty(link)) data["link"] = link;
        return JsonSerializer.Serialize(new
        {
            message = new
            {
                token,
                notification = new { title = Cut(title, 120), body = Cut(body, 500) },
                data,
                android = new { priority = "HIGH" },
                apns = new { headers = new Dictionary<string, string> { ["apns-priority"] = "10" } },
            },
        });
    }

    /// <summary>Token đã hết hiệu lực (gỡ app, đổi máy): FCM trả 404 NOT_FOUND/UNREGISTERED hoặc 400 báo token không hợp lệ → nên xoá khỏi hệ thống.</summary>
    public static bool IsUnregistered(int statusCode, string responseBody)
    {
        if (statusCode == 404) return true;
        if (statusCode is not (400 or 403)) return false;
        return responseBody.Contains("UNREGISTERED", StringComparison.Ordinal)
               || (responseBody.Contains("INVALID_ARGUMENT", StringComparison.Ordinal) && responseBody.Contains("registration token", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>JWT RS256 để đổi lấy access token (luồng "jwt-bearer" của Google). Hiệu lực 1 giờ.</summary>
    public static string BuildJwt(string clientEmail, string tokenUri, RSA key, DateTime nowUtc)
    {
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var iat = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)).ToUnixTimeSeconds();
        var header = B64(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
        var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["iss"] = clientEmail, ["scope"] = Scope, ["aud"] = tokenUri, ["iat"] = iat, ["exp"] = iat + 3600 }));
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{header}.{claims}.{B64(signature)}";
    }

    public sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKeyPem, string TokenUri);

    /// <summary>Đọc file JSON service account tải từ Firebase Console (Project settings → Service accounts). Null nếu thiếu trường.</summary>
    public static ServiceAccount? ParseServiceAccount(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? Get(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var (pid, email, key) = (Get("project_id"), Get("client_email"), Get("private_key"));
            return pid is null || email is null || key is null ? null : new ServiceAccount(pid, email, key, Get("token_uri") ?? "https://oauth2.googleapis.com/token");
        }
        catch (JsonException) { return null; }
    }
}
