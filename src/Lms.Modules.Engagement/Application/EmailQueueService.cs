using Lms.Modules.Engagement.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lms.Modules.Engagement.Application;

/// <summary>Lịch gửi lại email lỗi (thuần C#, có unit test): sau 1, 5, 15, 60, 180 phút; quá 6 lần thì dừng.</summary>
public static class EmailRetryPolicy
{
    public const int MaxAttempts = 6;
    private static readonly int[] DelayMinutes = [1, 5, 15, 60, 180];

    /// <summary>Thời điểm thử lại sau lần thất bại thứ <paramref name="attempts"/>; null = hết lượt, đánh dấu lỗi.</summary>
    public static DateTime? NextAttempt(int attempts, DateTime now) =>
        attempts >= MaxAttempts ? null : now.AddMinutes(DelayMinutes[Math.Clamp(attempts - 1, 0, DelayMinutes.Length - 1)]);
}

public sealed record EmailQueueStats(int Pending, int Failed24h, DateTime? OldestPendingAt);
public sealed record EmailBatchResult(int Sent, int Retrying, int Failed);

/// <summary>
/// Hàng đợi email của doanh nghiệp hiện tại: xếp hàng (NotificationService), gửi song song theo lô (worker nền), xem/gửi lại email lỗi (trang Sự kiện lỗi).
/// </summary>
public sealed class EmailQueueService(DbContext db, IEmailSender sender, IClock clock, IncidentService incidents, ILogger<EmailQueueService> logger)
{
    public const int RetentionDays = 30;

    public EmailMessage Enqueue(string to, string subject, string html, Guid? userId = null, Guid? notificationId = null, EmailAttachment? attachment = null)
    {
        var m = new EmailMessage
        {
            To = to, Subject = subject.Length > 500 ? subject[..500] : subject, HtmlBody = html, UserId = userId, NotificationId = notificationId,
            AttachmentName = attachment?.FileName, AttachmentType = attachment?.ContentType, AttachmentContent = attachment?.Content,
            Status = EmailStatus.Pending, NextAttemptAt = clock.UtcNow,
        };
        db.Add(m);
        return m;
    }

    /// <summary>Gửi các email đến hạn của doanh nghiệp hiện tại: tối đa <paramref name="take"/> email, <paramref name="parallelism"/> email cùng lúc.</summary>
    public async Task<EmailBatchResult> SendDueAsync(int take, int parallelism, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var batch = await db.Set<EmailMessage>().Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt).Take(take).ToListAsync(ct);
        if (batch.Count == 0 || !sender.IsConfigured) return new(0, 0, 0);

        // Gửi song song (sender dùng SmtpClient riêng cho mỗi email); DbContext chỉ cập nhật sau khi gửi xong (không dùng chung giữa luồng)
        var errors = new System.Collections.Concurrent.ConcurrentDictionary<Guid, string>();
        await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = ct }, async (m, token) =>
        {
            try
            {
                var att = m.AttachmentContent is { } bytes ? new EmailAttachment(m.AttachmentName ?? "file", bytes, m.AttachmentType ?? "application/octet-stream") : null;
                await sender.SendAsync(m.To, m.Subject, m.HtmlBody, token, att);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                errors[m.Id] = $"{ex.GetType().Name}: {ex.Message}";
            }
        });

        int sent = 0, retrying = 0, failed = 0;
        var done = clock.UtcNow;
        var sentNotifications = new List<Guid>();
        foreach (var m in batch)
        {
            m.Attempts++;
            if (!errors.TryGetValue(m.Id, out var error))
            {
                m.Status = EmailStatus.Sent; m.SentAt = done; m.LastError = null; m.AttachmentContent = null;
                if (m.NotificationId is { } nid) sentNotifications.Add(nid);
                sent++;
                continue;
            }
            m.LastError = error.Length > 1000 ? error[..1000] : error;
            if (EmailRetryPolicy.NextAttempt(m.Attempts, done) is { } next) { m.NextAttemptAt = next; retrying++; }
            else { m.Status = EmailStatus.Failed; failed++; }
        }
        if (sentNotifications.Count > 0)
            await db.Set<Notification>().Where(n => sentNotifications.Contains(n.Id)).ExecuteUpdateAsync(s => s.SetProperty(n => n.EmailSent, true), ct);
        await db.SaveChangesAsync(ct);

        if (errors.Count > 0)
        {
            logger.LogWarning("Hàng đợi email: {Errors}/{Total} email gửi lỗi (lỗi gần nhất: {Error})", errors.Count, batch.Count, errors.Values.First());
            try { await incidents.RecordAsync(IncidentKinds.EmailFailed, $"{errors.Count} email gửi lỗi ({failed} đã hết lượt thử lại): {errors.Values.First()}", ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Không ghi được sự cố gửi email"); }
        }
        return new(sent, retrying, failed);
    }

    public async Task<EmailQueueStats> StatsAsync(CancellationToken ct = default)
    {
        var since = clock.UtcNow.AddHours(-24);
        var pending = db.Set<EmailMessage>().Where(m => m.Status == EmailStatus.Pending);
        return new(await pending.CountAsync(ct),
            await db.Set<EmailMessage>().CountAsync(m => m.Status == EmailStatus.Failed && m.UpdatedAt >= since, ct),
            await pending.MinAsync(m => (DateTime?)m.CreatedAt, ct));
    }

    /// <summary>Email hết lượt gửi lại gần đây (không kèm nội dung).</summary>
    public Task<List<EmailMessage>> RecentFailedAsync(int take = 50, CancellationToken ct = default) =>
        db.Set<EmailMessage>().AsNoTracking().Where(m => m.Status == EmailStatus.Failed).OrderByDescending(m => m.UpdatedAt).Take(take)
            .Select(m => new EmailMessage { Id = m.Id, To = m.To, Subject = m.Subject, Attempts = m.Attempts, LastError = m.LastError, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt })
            .ToListAsync(ct);

    /// <summary>Gửi lại email lỗi (VD sau khi sửa cấu hình SMTP): đặt lại lượt thử, worker gửi trong vài giây.</summary>
    public async Task<int> RetryAsync(Guid? id, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var q = db.Set<EmailMessage>().Where(m => m.Status == EmailStatus.Failed && (id == null || m.Id == id));
        var n = await q.ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Pending).SetProperty(m => m.Attempts, 0)
            .SetProperty(m => m.NextAttemptAt, now).SetProperty(m => m.UpdatedAt, now), ct);
        if (id is not null && n == 0) throw new NotFoundException("email lỗi");
        return n;
    }

    /// <summary>Danh sách doanh nghiệp có email đến hạn (worker nền dùng; truy vấn toàn hệ thống, chỉ lấy mã doanh nghiệp).</summary>
    public static Task<List<Guid>> TenantsWithDueAsync(DbContext db, DateTime now, CancellationToken ct) =>
        db.Set<EmailMessage>().IgnoreQueryFilters().Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAt <= now)
            .Select(m => m.TenantId).Distinct().ToListAsync(ct);

    /// <summary>Xoá email đã gửi/lỗi quá 30 ngày của mọi doanh nghiệp (bảo trì nền tảng, không đụng email đang chờ).</summary>
    public static Task<int> PurgeAsync(DbContext db, DateTime now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-RetentionDays);
        return db.Set<EmailMessage>().IgnoreQueryFilters().Where(m => m.Status != EmailStatus.Pending && m.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}
