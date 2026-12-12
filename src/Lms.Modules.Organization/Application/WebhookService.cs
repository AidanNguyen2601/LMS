using System.Text.Json;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Organization.Application;

/// <summary>Gửi một yêu cầu POST webhook (cài ở Infrastructure bằng HttpClient, không theo chuyển hướng, giới hạn thời gian).</summary>
public interface IWebhookTransport
{
    Task<(int? StatusCode, string? Error)> PostAsync(string url, IReadOnlyDictionary<string, string> headers, string body, CancellationToken ct);
}

public sealed record WebhookInput(string Name, string Url, IEnumerable<string>? Events);

/// <summary>Quản lý địa chỉ nhận webhook, xếp hàng và gửi sự kiện (ký HMAC, thử lại lùi dần).</summary>
public sealed class WebhookService(DbContext db, IClock clock, ITenantContext tenant, IWebhookTransport transport, ILogger<WebhookService> logger)
{
    public Task<List<WebhookEndpoint>> ListAsync(CancellationToken ct = default) =>
        db.Set<WebhookEndpoint>().AsNoTracking().OrderBy(e => e.Name).ToListAsync(ct);

    /// <summary>Tạo địa chỉ nhận; trả về khoá ký (chỉ lộ ra lúc này).</summary>
    public async Task<(WebhookEndpoint Endpoint, string Secret)> CreateAsync(WebhookInput input, CancellationToken ct = default)
    {
        Validate(input);
        if (await db.Set<WebhookEndpoint>().CountAsync(ct) >= 20) throw new ValidationException("Tối đa 20 địa chỉ nhận webhook.");
        var e = new WebhookEndpoint { Name = input.Name.Trim(), Url = input.Url.Trim(), Events = WebhookRules.NormalizeEvents(input.Events), Secret = WebhookRules.NewSecret() };
        db.Add(e);
        await db.SaveChangesAsync(ct);
        return (e, e.Secret);
    }

    public async Task SetActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        var e = await db.Set<WebhookEndpoint>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("địa chỉ nhận webhook");
        e.IsActive = active; e.ConsecutiveFailures = 0; e.DisabledReason = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> RotateSecretAsync(Guid id, CancellationToken ct = default)
    {
        var e = await db.Set<WebhookEndpoint>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("địa chỉ nhận webhook");
        e.Secret = WebhookRules.NewSecret();
        await db.SaveChangesAsync(ct);
        return e.Secret;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var e = await db.Set<WebhookEndpoint>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("địa chỉ nhận webhook");
        db.RemoveRange(await db.Set<WebhookDelivery>().Where(d => d.EndpointId == id).ToListAsync(ct));
        db.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<WebhookDelivery>> RecentAsync(Guid endpointId, int take = 20, CancellationToken ct = default) =>
        db.Set<WebhookDelivery>().AsNoTracking().Where(d => d.EndpointId == endpointId).OrderByDescending(d => d.CreatedAt).Take(take).ToListAsync(ct);

    /// <summary>Xếp sự kiện vào hàng đợi của mọi địa chỉ đang bật và đăng ký sự kiện này.</summary>
    public async Task<int> EnqueueAsync(string eventType, object data, CancellationToken ct = default)
    {
        var endpoints = (await db.Set<WebhookEndpoint>().Where(e => e.IsActive).ToListAsync(ct)).Where(e => WebhookRules.Matches(e.Events, eventType)).ToList();
        if (endpoints.Count == 0) return 0;
        var now = clock.UtcNow;
        foreach (var ep in endpoints) db.Add(NewDelivery(ep.Id, eventType, data, now));
        await db.SaveChangesAsync(ct);
        return endpoints.Count;
    }

    private WebhookDelivery NewDelivery(Guid endpointId, string eventType, object data, DateTime now)
    {
        var id = Guid.CreateVersion7();
        var payload = JsonSerializer.Serialize(new { id, type = eventType, tenantId = tenant.TenantId, occurredAt = now, data }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return new WebhookDelivery { Id = id, EndpointId = endpointId, EventType = eventType, Payload = payload, NextAttemptAt = now };
    }

    /// <summary>Gửi thử một sự kiện "webhook.ping" ngay, trả về kết quả để hiện cho quản trị viên.</summary>
    public async Task<WebhookDelivery> PingAsync(Guid id, CancellationToken ct = default)
    {
        var ep = await db.Set<WebhookEndpoint>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("địa chỉ nhận webhook");
        var d = NewDelivery(ep.Id, WebhookRules.Ping, new { message = "Kiểm tra kết nối webhook từ LMS" }, clock.UtcNow);
        db.Add(d);
        await db.SaveChangesAsync(ct);
        await SendAsync(ep, d, ct);
        await db.SaveChangesAsync(ct);
        return d;
    }

    /// <summary>Gửi các lượt đến hạn của doanh nghiệp hiện tại (job nền gọi định kỳ). Trả về số lượt đã xử lý.</summary>
    public async Task<int> DeliverDueAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var due = await db.Set<WebhookDelivery>().Where(d => d.Status == WebhookDeliveryStatus.Pending && d.NextAttemptAt <= now).OrderBy(d => d.NextAttemptAt).Take(50).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var ids = due.Select(d => d.EndpointId).Distinct().ToList();
        var endpoints = await db.Set<WebhookEndpoint>().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        foreach (var d in due)
        {
            if (!endpoints.TryGetValue(d.EndpointId, out var ep) || !ep.IsActive) { d.Status = WebhookDeliveryStatus.Failed; d.LastError = "Địa chỉ nhận đã bị xoá hoặc tắt."; continue; }
            await SendAsync(ep, d, ct);
            await db.SaveChangesAsync(ct);   // lưu từng lượt để không gửi lặp nếu tiến trình dừng giữa chừng
        }
        await db.SaveChangesAsync(ct);
        return due.Count;
    }

    private async Task SendAsync(WebhookEndpoint ep, WebhookDelivery d, CancellationToken ct)
    {
        var ts = new DateTimeOffset(clock.UtcNow).ToUnixTimeSeconds();
        var headers = new Dictionary<string, string>
        {
            ["X-Lms-Event"] = d.EventType, ["X-Lms-Delivery"] = d.Id.ToString(), ["X-Lms-Timestamp"] = ts.ToString(),
            ["X-Lms-Signature"] = WebhookRules.Sign(ep.Secret, ts, d.Payload),
        };
        d.Attempts++;
        var (status, error) = await transport.PostAsync(ep.Url, headers, d.Payload, ct);
        d.LastStatusCode = status;
        if (status is >= 200 and < 300)
        {
            d.Status = WebhookDeliveryStatus.Delivered; d.DeliveredAt = clock.UtcNow; d.LastError = null; ep.ConsecutiveFailures = 0;
            return;
        }
        d.LastError = Trim(error ?? $"Máy chủ nhận trả mã {status}");
        if (WebhookRules.NextAttempt(d.Attempts, clock.UtcNow) is { } next) d.NextAttemptAt = next;
        else
        {
            d.Status = WebhookDeliveryStatus.Failed;
            if (++ep.ConsecutiveFailures >= WebhookRules.DisableAfterFailures) { ep.IsActive = false; ep.DisabledReason = "Tự tắt do gửi thất bại liên tiếp."; logger.LogWarning("Tắt webhook {Id} do lỗi liên tiếp", ep.Id); }
        }
    }

    /// <summary>Đặt lại một lượt thất bại về hàng đợi để gửi lại.</summary>
    public async Task RetryAsync(Guid deliveryId, CancellationToken ct = default)
    {
        var d = await db.Set<WebhookDelivery>().FirstOrDefaultAsync(x => x.Id == deliveryId, ct) ?? throw new NotFoundException("lượt gửi");
        if (d.Status == WebhookDeliveryStatus.Delivered) throw new ValidationException("Lượt gửi này đã thành công.");
        d.Status = WebhookDeliveryStatus.Pending; d.Attempts = 0; d.NextAttemptAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static string Trim(string s) => s.Length > 480 ? s[..480] : s;

    private static void Validate(WebhookInput input)
    {
        var g = new Guard().NotEmpty(input.Name, "Name", "Tên").MaxLength(input.Name, 200, "Name", "Tên");
        if (WebhookRules.ValidateUrl(input.Url) is { } err) g.Require(false, "Url", err);
        g.ThrowIfInvalid();
    }
}

// ---------- Nhận sự kiện hệ thống → xếp hàng webhook ----------

internal sealed class WebhookUserCreatedHandler(WebhookService webhooks, UserDirectory directory) : IEventHandler<UserCreated>
{
    public async Task HandleAsync(UserCreated e, CancellationToken ct)
    {
        var u = await directory.GetAsync(e.UserId, ct);
        await webhooks.EnqueueAsync(WebhookRules.UserCreated, new { userId = e.UserId, email = u?.Email, fullName = u?.FullName, employeeCode = u?.EmployeeCode }, ct);
    }
}

internal sealed class WebhookCourseCompletedHandler(WebhookService webhooks, UserDirectory directory) : IEventHandler<CourseCompleted>
{
    public async Task HandleAsync(CourseCompleted e, CancellationToken ct)
    {
        var u = await directory.GetAsync(e.UserId, ct);
        await webhooks.EnqueueAsync(WebhookRules.CourseCompleted, new { userId = e.UserId, email = u?.Email, employeeCode = u?.EmployeeCode, courseId = e.CourseId, completedAt = e.CompletedAt, score = e.Score }, ct);
    }
}

internal sealed class WebhookPathCompletedHandler(WebhookService webhooks, UserDirectory directory) : IEventHandler<LearningPathCompleted>
{
    public async Task HandleAsync(LearningPathCompleted e, CancellationToken ct)
    {
        var u = await directory.GetAsync(e.UserId, ct);
        await webhooks.EnqueueAsync(WebhookRules.PathCompleted, new { userId = e.UserId, email = u?.Email, employeeCode = u?.EmployeeCode, learningPathId = e.LearningPathId, completedAt = e.CompletedAt }, ct);
    }
}

internal sealed class WebhookExamPassedHandler(WebhookService webhooks, UserDirectory directory) : IEventHandler<ExamPassed>
{
    public async Task HandleAsync(ExamPassed e, CancellationToken ct)
    {
        var u = await directory.GetAsync(e.UserId, ct);
        await webhooks.EnqueueAsync(WebhookRules.ExamPassed, new { userId = e.UserId, email = u?.Email, employeeCode = u?.EmployeeCode, examId = e.ExamId, attemptId = e.AttemptId, scorePercent = e.ScorePercent }, ct);
    }
}

internal sealed class WebhookCertificateIssuedHandler(WebhookService webhooks, UserDirectory directory) : IEventHandler<CertificateIssued>
{
    public async Task HandleAsync(CertificateIssued e, CancellationToken ct)
    {
        var u = await directory.GetAsync(e.UserId, ct);
        await webhooks.EnqueueAsync(WebhookRules.CertificateIssued, new { userId = e.UserId, email = u?.Email, employeeCode = u?.EmployeeCode, certificateId = e.CertificateId, code = e.Code, title = e.Title, issuedAt = e.IssuedAt, expiresAt = e.ExpiresAt }, ct);
    }
}
