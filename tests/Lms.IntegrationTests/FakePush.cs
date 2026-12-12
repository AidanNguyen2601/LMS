using Lms.SharedKernel.Abstractions;

namespace Lms.IntegrationTests;

/// <summary>Push giả: hàng đợi ghi lại tin; bộ gửi ghi lại lần gửi và trả về các token được coi là hết hiệu lực.</summary>
public sealed class FakePush : IPushQueue, IPushSender
{
    public static readonly FakePush Instance = new();
    public bool Enabled => true;
    public bool IsConfigured => true;
    public List<PushMessage> Queued { get; } = [];
    public List<(IReadOnlyList<PushDevice> Devices, string Title, string? Link)> Sent { get; } = [];
    public HashSet<string> InvalidTokens { get; } = [];
    public void Enqueue(PushMessage message) { lock (Queued) Queued.Add(message); }
    public Task<PushSendResult> SendAsync(IReadOnlyList<PushDevice> devices, string title, string body, string? link, CancellationToken ct = default)
    {
        Sent.Add((devices, title, link));
        var bad = devices.Where(d => InvalidTokens.Contains(d.Token)).Select(d => d.Token).ToList();
        return Task.FromResult(new PushSendResult(devices.Count - bad.Count, bad));
    }
}
