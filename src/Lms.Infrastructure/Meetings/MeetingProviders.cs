using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Microsoft.Extensions.Configuration;

namespace Lms.Infrastructure.Meetings;

/// <summary>Zoom Server-to-Server OAuth: tạo app tại marketplace.zoom.us, scope meeting:write:meeting:admin. Cấu hình Zoom:AccountId/ClientId/ClientSecret.</summary>
public sealed class ZoomMeetingProvider(IHttpClientFactory http, IConfiguration config) : IVirtualMeetingProvider
{
    private static (string Token, DateTime Expires)? _token;
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private string? AccountId => config["Zoom:AccountId"];
    private string? ClientId => config["Zoom:ClientId"];
    private string? ClientSecret => config["Zoom:ClientSecret"];

    public SessionProvider Provider => SessionProvider.Zoom;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public async Task<MeetingInfo> CreateMeetingAsync(MeetingRequest request, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var body = new
        {
            topic = request.Topic, type = 2, start_time = request.StartUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"), duration = request.DurationMinutes,
            timezone = "UTC", agenda = request.Agenda ?? "", settings = new { join_before_host = false, waiting_room = true, auto_recording = "none" },
        };
        using var res = await client.PostAsJsonAsync("https://api.zoom.us/v2/users/me/meetings", body, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Zoom từ chối tạo phòng: {(int)res.StatusCode} {json}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new MeetingInfo(root.GetProperty("id").ToString(), root.GetProperty("join_url").GetString()!, root.TryGetProperty("start_url", out var s) ? s.GetString() : null);
    }

    public async Task CancelMeetingAsync(string externalId, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        using var res = await client.DeleteAsync($"https://api.zoom.us/v2/meetings/{Uri.EscapeDataString(externalId)}", ct);
    }

    /// <summary>
    /// Báo cáo người tham dự (cần thêm scope report:read:admin cho app Server-to-Server; tài khoản Zoom Pro trở lên). Có phân trang next_page_token.
    /// 404/3001 = họp chưa kết thúc hoặc chưa có báo cáo → null.
    /// </summary>
    public async Task<IReadOnlyList<ParticipantRecord>?> GetParticipantsAsync(string externalId, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var all = new List<ParticipantRecord>();
        string? next = null;
        do
        {
            var url = $"https://api.zoom.us/v2/report/meetings/{Uri.EscapeDataString(externalId)}/participants?page_size=300" + (string.IsNullOrEmpty(next) ? "" : $"&next_page_token={Uri.EscapeDataString(next)}");
            using var res = await client.GetAsync(url, ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Zoom từ chối trả báo cáo tham dự: {(int)res.StatusCode} {json}. Kiểm tra app đã có scope report:read:admin.");
            all.AddRange(MeetingParsers.ZoomParticipants(json, out next));
        } while (!string.IsNullOrEmpty(next));
        return all;
    }

    private async Task<HttpClient> ClientAsync(CancellationToken ct)
    {
        var client = http.CreateClient("zoom");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        return client;
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        await Lock.WaitAsync(ct);
        try
        {
            if (_token is { } t && t.Expires > DateTime.UtcNow.AddMinutes(1)) return t.Token;
            var client = http.CreateClient("zoom");
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ClientId}:{ClientSecret}"));
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://zoom.us/oauth/token?grant_type=account_credentials&account_id={Uri.EscapeDataString(AccountId!)}");
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            using var res = await client.SendAsync(req, ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Không lấy được token Zoom: {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(json);
            var token = doc.RootElement.GetProperty("access_token").GetString()!;
            _token = (token, DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32()));
            return token;
        }
        finally { Lock.Release(); }
    }
}

/// <summary>
/// Microsoft Teams qua Graph API (client credentials). App Entra ID cần quyền ứng dụng OnlineMeetings.ReadWrite.All
/// và Application Access Policy cho tài khoản tổ chức họp (Teams:OrganizerUserId).
/// </summary>
public sealed class TeamsMeetingProvider(IHttpClientFactory http, IConfiguration config) : IVirtualMeetingProvider
{
    private static (string Token, DateTime Expires)? _token;
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private string? TenantId => config["Teams:TenantId"];
    private string? ClientId => config["Teams:ClientId"];
    private string? ClientSecret => config["Teams:ClientSecret"];
    private string? Organizer => config["Teams:OrganizerUserId"];

    public SessionProvider Provider => SessionProvider.Teams;
    public bool IsConfigured => new[] { TenantId, ClientId, ClientSecret, Organizer }.All(v => !string.IsNullOrWhiteSpace(v));

    public async Task<MeetingInfo> CreateMeetingAsync(MeetingRequest request, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var body = new
        {
            subject = request.Topic, startDateTime = request.StartUtc.ToString("o"),
            endDateTime = request.StartUtc.AddMinutes(request.DurationMinutes).ToString("o"),
        };
        using var res = await client.PostAsJsonAsync($"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(Organizer!)}/onlineMeetings", body, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Teams từ chối tạo cuộc họp: {(int)res.StatusCode} {json}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var join = root.TryGetProperty("joinWebUrl", out var j) ? j.GetString() : root.GetProperty("joinUrl").GetString();
        return new MeetingInfo(root.GetProperty("id").GetString()!, join!, null);
    }

    public async Task CancelMeetingAsync(string externalId, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        using var res = await client.DeleteAsync($"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(Organizer!)}/onlineMeetings/{Uri.EscapeDataString(externalId)}", ct);
    }

    /// <summary>
    /// Báo cáo tham dự của Teams (quyền ứng dụng OnlineMeetingArtifact.Read.All + Application Access Policy). Họp có thể có nhiều báo cáo (họp lại) → gộp.
    /// Chưa có báo cáo → null.
    /// </summary>
    public async Task<IReadOnlyList<ParticipantRecord>?> GetParticipantsAsync(string externalId, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var baseUrl = $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(Organizer!)}/onlineMeetings/{Uri.EscapeDataString(externalId)}/attendanceReports";
        using var list = await client.GetAsync(baseUrl, ct);
        var listJson = await list.Content.ReadAsStringAsync(ct);
        if (list.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!list.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Teams từ chối trả báo cáo tham dự: {(int)list.StatusCode} {listJson}. Kiểm tra app đã có quyền OnlineMeetingArtifact.Read.All.");
        var ids = MeetingParsers.TeamsReportIds(listJson);
        if (ids.Count == 0) return null;
        var all = new List<ParticipantRecord>();
        foreach (var id in ids)
        {
            using var res = await client.GetAsync($"{baseUrl}/{Uri.EscapeDataString(id)}?$expand=attendanceRecords", ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Teams không trả chi tiết báo cáo tham dự: {(int)res.StatusCode}");
            all.AddRange(MeetingParsers.TeamsAttendance(json));
        }
        return all;
    }

    private async Task<HttpClient> ClientAsync(CancellationToken ct)
    {
        var client = http.CreateClient("graph");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        return client;
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        await Lock.WaitAsync(ct);
        try
        {
            if (_token is { } t && t.Expires > DateTime.UtcNow.AddMinutes(1)) return t.Token;
            var client = http.CreateClient("graph");
            using var res = await client.PostAsync($"https://login.microsoftonline.com/{Uri.EscapeDataString(TenantId!)}/oauth2/v2.0/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials", ["client_id"] = ClientId!, ["client_secret"] = ClientSecret!,
                    ["scope"] = "https://graph.microsoft.com/.default",
                }), ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new SharedKernel.Errors.AppException($"Không lấy được token Microsoft Graph: {(int)res.StatusCode}");
            using var doc = JsonDocument.Parse(json);
            var token = doc.RootElement.GetProperty("access_token").GetString()!;
            _token = (token, DateTime.UtcNow.AddSeconds(doc.RootElement.GetProperty("expires_in").GetInt32()));
            return token;
        }
        finally { Lock.Release(); }
    }
}

/// <summary>Thủ công: người quản lý dán link Zoom/Teams/Google Meet có sẵn.</summary>
public sealed class ManualMeetingProvider : IVirtualMeetingProvider
{
    public SessionProvider Provider => SessionProvider.Manual;
    public bool IsConfigured => true;
    public Task<MeetingInfo> CreateMeetingAsync(MeetingRequest request, CancellationToken ct) =>
        throw new SharedKernel.Errors.ValidationException("Lớp thủ công: hãy dán link tham gia.");
    public Task CancelMeetingAsync(string externalId, CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<ParticipantRecord>?> GetParticipantsAsync(string externalId, CancellationToken ct) => Task.FromResult<IReadOnlyList<ParticipantRecord>?>(null);
}

/// <summary>Đọc JSON báo cáo tham dự của Zoom/Teams (thuần — xem tests, dựng theo tài liệu API của từng bên).</summary>
internal static class MeetingParsers
{
    /// <summary>Zoom GET /report/meetings/{id}/participants → participants[]: name, user_email, duration (giây); next_page_token.</summary>
    public static List<ParticipantRecord> ZoomParticipants(string json, out string? nextPageToken)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        nextPageToken = root.TryGetProperty("next_page_token", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var list = new List<ParticipantRecord>();
        if (!root.TryGetProperty("participants", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in arr.EnumerateArray())
            list.Add(new ParticipantRecord(Str(p, "user_email"), Str(p, "name"), p.TryGetProperty("duration", out var d) && d.TryGetInt32(out var sec) ? sec : 0));
        return list;
    }

    /// <summary>Graph GET .../attendanceReports → value[].id</summary>
    public static List<string> TeamsReportIds(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => Str(x, "id")).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList() : [];
    }

    /// <summary>Graph attendanceReport?$expand=attendanceRecords → attendanceRecords[]: emailAddress, totalAttendanceInSeconds, identity.displayName</summary>
    public static List<ParticipantRecord> TeamsAttendance(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<ParticipantRecord>();
        if (!doc.RootElement.TryGetProperty("attendanceRecords", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in arr.EnumerateArray())
        {
            var name = r.TryGetProperty("identity", out var id) && id.ValueKind == JsonValueKind.Object ? Str(id, "displayName") : null;
            list.Add(new ParticipantRecord(Str(r, "emailAddress"), name, r.TryGetProperty("totalAttendanceInSeconds", out var t) && t.TryGetInt32(out var sec) ? sec : 0));
        }
        return list;
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
