using System.Security.Cryptography;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Paging;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

/// <summary>Dữ liệu in lên chứng chỉ PDF.</summary>
/// <summary>IsPath: chứng chỉ lộ trình (khác khoá học). Language: ngôn ngữ ưa thích của người nhận ("en" → nhãn tiếng Anh).</summary>
public sealed record CertificateDocument(string OrganizationName, string AccentColor, string Title, string RecipientName, string Code,
    DateTime IssuedAtLocal, DateTime? ExpiresAtLocal, decimal? Score, string VerifyUrl, string? SignerName, string? SignerTitle, bool IsPath,
    bool Revoked = false, string? Language = null);

/// <summary>Vẽ chứng chỉ ra PDF. Bản cài sẵn ở Infrastructure/Pdf (không phụ thuộc thư viện có bản quyền).</summary>
public interface ICertificateRenderer
{
    byte[] Render(CertificateDocument document);
}

public sealed class CertificateService(DbContext db, IClock clock, UserDirectory directory, ITenantSettings settings, IAppUrls urls,
    ICertificateRenderer renderer, INotificationService notifications, IEventBus events, ITenantContext tenant)
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string GenerateCode(DateTime issuedAt) =>
        $"CERT-{issuedAt:yyyy}-" + new string(Enumerable.Range(0, 8).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

    /// <summary>Cấp chứng chỉ (không cấp trùng cho cùng một lần hoàn thành).</summary>
    public async Task<Certificate> IssueAsync(Guid userId, CertificateSource source, Guid sourceId, Guid referenceId, string title, decimal? score,
        DateTime? expiresAt, CancellationToken ct = default)
    {
        var existing = await db.Set<Certificate>().FirstOrDefaultAsync(c => c.ReferenceId == referenceId, ct);
        if (existing is not null) return existing;
        var user = await directory.GetAsync(userId, ct) ?? throw new NotFoundException("người dùng");
        var now = clock.UtcNow;
        var cert = new Certificate
        {
            UserId = userId, SourceType = source, SourceId = sourceId, ReferenceId = referenceId, Title = title, RecipientName = user.FullName,
            IssuedAt = now, ExpiresAt = expiresAt, Score = score, Code = GenerateCode(now),
        };
        while (await db.Set<Certificate>().IgnoreQueryFilters().AnyAsync(c => c.Code == cert.Code, ct)) cert.Code = GenerateCode(now);
        db.Add(cert);
        var issued = new CertificateIssued(tenant.TenantId!.Value,   // cert.TenantId chỉ được gán lúc lưu
             userId, cert.Id, cert.Code, title, cert.IssuedAt, cert.ExpiresAt);
        events.Stage(issued);
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(userId, "Bạn đã nhận chứng chỉ mới", $"Chứng chỉ \"{title}\" (mã {cert.Code}).", $"/Learn/MyLearning?tab=certificates", true,
            new EmailTemplateData(EmailKinds.CertificateIssued, new Dictionary<string, string?> { ["ChungChi"] = title, ["MaChungChi"] = cert.Code }), ct);
        await events.PublishAsync(issued, ct);
        return cert;
    }

    public Task<List<Certificate>> MyCertificatesAsync(Guid userId, CancellationToken ct = default) =>
        db.Set<Certificate>().AsNoTracking().Where(c => c.UserId == userId).OrderByDescending(c => c.IssuedAt).ToListAsync(ct);

    public async Task<Certificate> GetAsync(Guid id, Guid requesterId, bool canViewAll, CancellationToken ct = default)
    {
        var cert = await db.Set<Certificate>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("chứng chỉ");
        if (cert.UserId != requesterId && !canViewAll) throw new ForbiddenException();
        return cert;
    }

    /// <summary>Tra cứu công khai theo mã (trang /verify) — bỏ lọc tenant có chủ đích.</summary>
    public async Task<(Certificate Cert, string OrganizationName)?> VerifyAsync(string code, CancellationToken ct = default)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (c.Length is < 10 or > 40) return null;
        var cert = await db.Set<Certificate>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Code == c, ct);
        if (cert is null) return null;
        var tenant = await db.Set<Tenant>().AsNoTracking().FirstAsync(t => t.Id == cert.TenantId, ct);
        return (cert, tenant.Name);
    }

    public async Task<byte[]> RenderPdfAsync(Certificate cert, CancellationToken ct = default)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking().FirstAsync(t => t.Id == cert.TenantId, ct);
        var tz = FindZone(tenant.TimeZoneId);
        var doc = new CertificateDocument(tenant.Name, tenant.PrimaryColor, cert.Title, cert.RecipientName, cert.Code,
            TimeZoneInfo.ConvertTimeFromUtc(cert.IssuedAt, tz), cert.ExpiresAt is { } e ? TimeZoneInfo.ConvertTimeFromUtc(e, tz) : null, cert.Score,
            urls.Absolute($"/Verify?code={cert.Code}"), await settings.GetAsync(SettingKeys.CertificateSignerName, ct),
            await settings.GetAsync(SettingKeys.CertificateSignerTitle, ct),
            cert.SourceType != CertificateSource.Course, cert.Revoked,
            // Ngôn ngữ người nhận (trang tra cứu công khai không có tenant → tự lọc theo TenantId của chứng chỉ)
            await db.Set<User>().IgnoreQueryFilters().Where(u => u.Id == cert.UserId && u.TenantId == cert.TenantId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync(ct));
        return renderer.Render(doc);
    }

    /// <summary>Danh sách chứng chỉ cho quản trị: tìm theo mã, tên người nhận, tên chứng chỉ.</summary>
    public async Task<PagedResult<Certificate>> SearchAsync(string? q, bool? revoked, int page, CancellationToken ct = default, int? expiringInDays = null)
    {
        var query = db.Set<Certificate>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var p = $"%{q.Trim()}%";
            query = query.Where(c => EF.Functions.ILike(c.Code, p) || EF.Functions.ILike(c.RecipientName, p) || EF.Functions.ILike(c.Title, p));
        }
        if (revoked is { } r) query = query.Where(c => c.Revoked == r);
        if (expiringInDays is { } d) { var lim = clock.UtcNow.AddDays(d); query = query.Where(c => !c.Revoked && c.ExpiresAt != null && c.ExpiresAt <= lim).OrderBy(c => c.ExpiresAt); return await query.ToPagedAsync(page, 30, ct); }
        return await query.OrderByDescending(c => c.IssuedAt).ToPagedAsync(page, 30, ct);
    }

    /// <summary>Thu hồi (không xoá — giữ lịch sử). Trang tra cứu công khai và file PDF sẽ ghi "đã thu hồi".</summary>
    public async Task RevokeAsync(Guid id, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Nhập lý do thu hồi.");
        var cert = await db.Set<Certificate>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("chứng chỉ");
        if (cert.Revoked) throw new ValidationException("Chứng chỉ đã bị thu hồi trước đó.");
        cert.Revoked = true;
        cert.RevokedReason = reason.Trim().Length > 500 ? reason.Trim()[..500] : reason.Trim();
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(cert.UserId, "Chứng chỉ đã bị thu hồi", $"Chứng chỉ \"{cert.Title}\" (mã {cert.Code}) đã bị thu hồi. Lý do: {cert.RevokedReason}",
            "/Learn/MyLearning?tab=certificates", true, new EmailTemplateData(EmailKinds.CertificateRevoked,
                new Dictionary<string, string?> { ["ChungChi"] = cert.Title, ["MaChungChi"] = cert.Code, ["LyDo"] = cert.RevokedReason }), ct);
    }

    /// <summary>
    /// Nhắc chứng chỉ sắp hết hạn (30 ngày, 7 ngày) và đã hết hạn: báo người nhận và quản lý trực tiếp, mỗi mức một lần.
    /// Bỏ qua chứng chỉ đã thu hồi hoặc đã có chứng chỉ mới hơn cùng nguồn (đã đào tạo lại).
    /// </summary>
    public async Task<int> NotifyExpiringAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var horizon = now.AddDays(CertificateExpiryRules.FirstWarningDays);
        var list = await db.Set<Certificate>().Where(c => !c.Revoked && c.ExpiresAt != null && c.ExpiresAt <= horizon && c.ExpiryNoticeLevel < 3).ToListAsync(ct);
        var tz = list.Count == 0 ? TimeZoneInfo.Utc : FindZone((await db.Set<Tenant>().AsNoTracking().FirstAsync(t => t.Id == list[0].TenantId, ct)).TimeZoneId);
        var sent = 0;
        foreach (var c in list)
        {
            var level = CertificateExpiryRules.LevelDue(c.ExpiresAt, now);
            if (level <= c.ExpiryNoticeLevel) continue;
            c.ExpiryNoticeLevel = level;
            var renewed = await db.Set<Certificate>().AnyAsync(x => x.UserId == c.UserId && x.SourceType == c.SourceType && x.SourceId == c.SourceId && !x.Revoked && x.IssuedAt > c.IssuedAt, ct);
            if (renewed) continue;
            var han = TimeZoneInfo.ConvertTimeFromUtc(c.ExpiresAt!.Value, tz).ToString("dd/MM/yyyy");
            var vals = new Dictionary<string, string?> { ["ChungChi"] = c.Title, ["MaChungChi"] = c.Code, ["Han"] = han };
            var expired = level == 3;
            await notifications.NotifyAsync(c.UserId, expired ? "Chứng chỉ đã hết hạn" : "Chứng chỉ sắp hết hạn",
                expired ? $"Chứng chỉ \"{c.Title}\" đã hết hạn ngày {han}. Hãy hoàn thành lại khoá học để được cấp mới."
                        : $"Chứng chỉ \"{c.Title}\" sẽ hết hạn ngày {han}. Hãy học lại trước hạn để không bị gián đoạn.",
                "/Learn/MyLearning?tab=certificates", true, new EmailTemplateData(EmailKinds.CertificateExpiring, vals), ct);
            var user = await directory.GetAsync(c.UserId, ct);
            if (user?.ManagerId is { } m)
                await notifications.NotifyAsync(m, "Chứng chỉ của nhân viên sắp hết hạn",
                    $"{c.RecipientName}: chứng chỉ \"{c.Title}\" {(expired ? "đã hết hạn" : "sẽ hết hạn")} ngày {han}.", "/Manager", true,
                    new EmailTemplateData(EmailKinds.CertificateManagerExpiring, new Dictionary<string, string?> { ["NhanVien"] = c.RecipientName, ["ChungChi"] = c.Title, ["Han"] = han }), ct);
            sent++;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>Khôi phục chứng chỉ thu hồi nhầm.</summary>
    public async Task RestoreAsync(Guid id, CancellationToken ct = default)
    {
        var cert = await db.Set<Certificate>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("chứng chỉ");
        if (!cert.Revoked) return;
        cert.Revoked = false;
        cert.RevokedReason = null;
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(cert.UserId, "Chứng chỉ đã được khôi phục", $"Chứng chỉ \"{cert.Title}\" (mã {cert.Code}) có hiệu lực trở lại.",
            "/Learn/MyLearning?tab=certificates", false, ct);
    }

    private static TimeZoneInfo FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { return TimeZoneInfo.Utc; }
    }
}

internal sealed class CourseCertificateHandler(DbContext db, CertificateService certificates) : IEventHandler<CourseCompleted>
{
    public async Task HandleAsync(CourseCompleted e, CancellationToken ct)
    {
        var course = await db.Set<Course>().FirstOrDefaultAsync(c => c.Id == e.CourseId, ct);
        if (course is not { CertificateEnabled: true }) return;
        var completion = await db.Set<CourseCompletion>().FirstOrDefaultAsync(c => c.Id == e.CompletionId, ct);
        var cert = await certificates.IssueAsync(e.UserId, CertificateSource.Course, course.Id, e.CompletionId, course.Title, e.Score, completion?.ExpiresAt, ct);
        if (completion is not null) { completion.CertificateId = cert.Id; await db.SaveChangesAsync(ct); }
    }
}

public sealed class PathCertificateHandler(DbContext db, CertificateService certificates) : IEventHandler<LearningPathCompleted>
{
    public async Task HandleAsync(LearningPathCompleted e, CancellationToken ct)
    {
        var path = await db.Set<LearningPath>().FirstOrDefaultAsync(p => p.Id == e.LearningPathId, ct);
        if (path is not { CertificateEnabled: true }) return;
        // Mỗi lần hoàn thành (mỗi chu kỳ đào tạo lại) một chứng chỉ; xử lý lặp cùng một lần hoàn thành không cấp trùng
        await certificates.IssueAsync(e.UserId, CertificateSource.LearningPath, path.Id, CompletionReference(e.PathEnrollmentId, e.CompletedAt), path.Title, null, null, ct);
    }

    /// <summary>Mã tham chiếu cố định cho (ghi danh lộ trình, thời điểm hoàn thành).</summary>
    public static Guid CompletionReference(Guid pathEnrollmentId, DateTime completedAt)
    {
        var bytes = new byte[24];
        pathEnrollmentId.TryWriteBytes(bytes);
        BitConverter.TryWriteBytes(bytes.AsSpan(16), completedAt.Ticks);
        return new Guid(MD5.HashData(bytes));
    }
}
