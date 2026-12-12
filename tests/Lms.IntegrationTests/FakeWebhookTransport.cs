using Lms.Modules.Organization.Application;

namespace Lms.IntegrationTests;

/// <summary>Webhook giả: ghi lại các lần gửi, trả về mã cấu hình sẵn (200 mặc định).</summary>
public sealed class FakeWebhookTransport : IWebhookTransport
{
    public static readonly FakeWebhookTransport Instance = new();
    public int StatusCode { get; set; } = 200;
    public List<(string Url, IReadOnlyDictionary<string, string> Headers, string Body)> Sent { get; } = [];
    public Task<(int? StatusCode, string? Error)> PostAsync(string url, IReadOnlyDictionary<string, string> headers, string body, CancellationToken ct)
    {
        lock (Sent) Sent.Add((url, headers, body));
        return Task.FromResult<(int?, string?)>((StatusCode, null));
    }
}
