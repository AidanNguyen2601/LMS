using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lms.SharedKernel.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Push;

/// <summary>
/// Gửi push qua Firebase Cloud Messaging HTTP v1 (Android, iOS và web đều đi qua FCM; iOS cần tải khoá APNs lên Firebase).
/// Cấu hình: Push:Fcm:ServiceAccountJson (chuỗi JSON) hoặc Push:Fcm:ServiceAccountFile (đường dẫn file). Bỏ trống = tắt push.
/// </summary>
public sealed class FcmPushSender(IConfiguration config, IHttpClientFactory http, ILogger<FcmPushSender> logger) : IPushSender
{
    private static string? _accessToken;
    private static DateTime _expires;
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private readonly Lazy<FcmProtocol.ServiceAccount?> _account = new(() =>
    {
        var json = config["Push:Fcm:ServiceAccountJson"];
        if (string.IsNullOrWhiteSpace(json) && config["Push:Fcm:ServiceAccountFile"] is { Length: > 0 } file && File.Exists(file)) json = File.ReadAllText(file);
        return FcmProtocol.ParseServiceAccount(json);
    });

    public bool IsConfigured => _account.Value is not null;

    public async Task<PushSendResult> SendAsync(IReadOnlyList<PushDevice> devices, string title, string body, string? link, CancellationToken ct = default)
    {
        var acc = _account.Value ?? throw new InvalidOperationException("Chưa cấu hình FCM.");
        var client = http.CreateClient("fcm");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(acc, ct));
        var apiBase = (config["Push:Fcm:ApiBase"] is { Length: > 0 } b ? b : "https://fcm.googleapis.com").TrimEnd('/');   // đổi được để kiểm thử với máy chủ giả
        var url = $"{apiBase}/v1/projects/{Uri.EscapeDataString(acc.ProjectId)}/messages:send";
        int sent = 0;
        var invalid = new List<string>();
        foreach (var d in devices)
        {
            using var content = new StringContent(FcmProtocol.BuildMessage(d.Token, title, body, link), Encoding.UTF8, "application/json");
            using var res = await client.PostAsync(url, content, ct);
            if (res.IsSuccessStatusCode) { sent++; continue; }
            var text = await res.Content.ReadAsStringAsync(ct);
            if (FcmProtocol.IsUnregistered((int)res.StatusCode, text)) invalid.Add(d.Token);
            else logger.LogWarning("FCM từ chối gửi ({Status}): {Body}", (int)res.StatusCode, text.Length > 300 ? text[..300] : text);
        }
        return new PushSendResult(sent, invalid);
    }

    private async Task<string> AccessTokenAsync(FcmProtocol.ServiceAccount acc, CancellationToken ct)
    {
        await Lock.WaitAsync(ct);
        try
        {
            if (_accessToken is not null && _expires > DateTime.UtcNow.AddMinutes(2)) return _accessToken;
            using var rsa = RSA.Create();
            rsa.ImportFromPem(acc.PrivateKeyPem);
            var jwt = FcmProtocol.BuildJwt(acc.ClientEmail, acc.TokenUri, rsa, DateTime.UtcNow);
            using var res = await http.CreateClient("fcm").PostAsync(acc.TokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
                { ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = jwt }), ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Không lấy được token Google: {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(json);
            _accessToken = doc.RootElement.GetProperty("access_token").GetString()!;
            _expires = DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32());
            return _accessToken;
        }
        finally { Lock.Release(); }
    }
}
