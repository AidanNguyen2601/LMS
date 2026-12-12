using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;

namespace Lms.IntegrationTests;

/// <summary>Nhà cung cấp họp giả (đóng vai Zoom): tạo phòng cố định và trả báo cáo tham dự do test đặt.</summary>
public sealed class FakeMeetingProvider : IVirtualMeetingProvider
{
    public static readonly FakeMeetingProvider Instance = new();
    public SessionProvider Provider => SessionProvider.Zoom;
    public bool IsConfigured => true;
    public IReadOnlyList<ParticipantRecord>? Report { get; set; }
    public int Calls { get; set; }
    public Task<MeetingInfo> CreateMeetingAsync(MeetingRequest request, CancellationToken ct) => Task.FromResult(new MeetingInfo("123456789", "https://zoom.example/j/123456789", null));
    public Task CancelMeetingAsync(string externalId, CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<ParticipantRecord>?> GetParticipantsAsync(string externalId, CancellationToken ct) { Calls++; return Task.FromResult(Report); }
}
