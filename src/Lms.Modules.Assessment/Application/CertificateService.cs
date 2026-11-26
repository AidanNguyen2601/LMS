using System.Security.Cryptography;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Lms.SharedKernel.Events;
using Lms.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

/// <summary>Dữ liệu in lên chứng chỉ PDF.</summary>
public sealed record CertificateDocument(string OrganizationName, string AccentColor, string Title, string RecipientName, string Code,
    DateTime IssuedAtLocal, DateTime? ExpiresAtLocal, decimal? Score, string VerifyUrl, string? SignerName, string? SignerTitle, string SourceLabel);

/// <summary>Vẽ chứng chỉ ra PDF. Bản cài sẵn ở Infrastructure/Pdf (không phụ thuộc thư viện có bản quyền).</summary>
public interface ICertificateRenderer
{
    byte[] Render(CertificateDocument document);
}

public sealed class CertificateService(DbContext db, IClock clock, UserDirectory directory, ITenantSettings settings, IAppUrls urls,
    ICertificateRenderer renderer, INotificationService notifications)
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
        await db.SaveChangesAsync(ct);
        await notifications.NotifyAsync(userId, "Bạn đã nhận chứng chỉ mới", $"Chứng chỉ \"{title}\" (mã {cert.Code}).", $"/Learn/MyLearning?tab=certificates", true, ct);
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
            cert.SourceType == CertificateSource.Course ? "đã hoàn thành khoá học" : "đã hoàn thành lộ trình đào tạo");
        return renderer.Render(doc);
    }

    public async Task RevokeAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var cert = await db.Set<Certificate>().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("chứng chỉ");
        cert.Revoked = true;
        cert.RevokedReason = reason;
        await db.SaveChangesAsync(ct);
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

internal sealed class PathCertificateHandler(DbContext db, CertificateService certificates) : IEventHandler<LearningPathCompleted>
{
    public async Task HandleAsync(LearningPathCompleted e, CancellationToken ct)
    {
        var path = await db.Set<LearningPath>().FirstOrDefaultAsync(p => p.Id == e.LearningPathId, ct);
        if (path is not { CertificateEnabled: true }) return;
        await certificates.IssueAsync(e.UserId, CertificateSource.LearningPath, path.Id, e.PathEnrollmentId, path.Title, null, null, ct);
    }
}
