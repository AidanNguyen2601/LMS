using Lms.Modules.Assessment.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Infrastructure.Reports;

/// <summary>
/// Nguồn dữ liệu báo cáo tự dựng từ module Thi (Training không tham chiếu Assessment nên cài ở đây).
/// Phạm vi theo người xem: UserIds null = toàn doanh nghiệp.
/// </summary>
public sealed class ExamAttemptReportSource(DbContext db, UserDirectory directory) : IReportRecordSource
{
    public ReportDataset Dataset => ReportDataset.ExamAttempts;

    public async Task<List<ReportRecord>> LoadAsync(ReportQuery q, CancellationToken ct = default)
    {
        var attempts = db.Set<ExamAttempt>().AsNoTracking().AsQueryable();
        if (q.UserIds is { } ids) { var list = ids.ToList(); attempts = attempts.Where(a => list.Contains(a.UserId)); }
        if (q.Since is { } s) attempts = attempts.Where(a => a.StartedAt >= s);
        var rows = await (from a in attempts join e in db.Set<Exam>() on a.ExamId equals e.Id orderby e.Title, a.StartedAt
                          select new { a.UserId, e.Title, a.AttemptNo, a.Status, a.ScorePercent, a.Passed, a.StartedAt, a.SubmittedAt, a.ViolationCount }).ToListAsync(ct);
        var people = await CustomReportService.PeopleAsync(directory, rows.Select(r => r.UserId), q.DepartmentId, ct);
        var labels = CustomReportRules.Statuses(Dataset).ToDictionary(x => x.Key, x => x.Label);
        return rows.Where(r => people.ContainsKey(r.UserId)).Select(r =>
        {
            var u = people[r.UserId];
            var status = r.Status switch
            {
                AttemptStatus.InProgress => "InProgress",
                AttemptStatus.PendingReview => "PendingReview",
                _ => r.Passed ? "Passed" : "Failed",
            };
            var finished = status is "Passed" or "Failed";
            return new ReportRecord(new Dictionary<string, object?>
            {
                ["title"] = r.Title, ["name"] = u.FullName, ["email"] = u.Email, ["department"] = u.DepartmentName, ["attempt"] = r.AttemptNo,
                ["status"] = labels[status], ["score"] = finished ? r.ScorePercent : null, ["start"] = TenantZones.ToLocal(r.StartedAt, q.Zone),
                ["done"] = TenantZones.ToLocal(r.SubmittedAt, q.Zone), ["violations"] = r.ViolationCount,
            }, status, status == "Passed", !finished, finished ? r.ScorePercent : 0);   // lượt chưa xong không tính vào tỷ lệ đạt
        }).ToList();
    }
}

public sealed class CertificateReportSource(DbContext db, UserDirectory directory, IClock clock) : IReportRecordSource
{
    public ReportDataset Dataset => ReportDataset.Certificates;

    public async Task<List<ReportRecord>> LoadAsync(ReportQuery q, CancellationToken ct = default)
    {
        var certs = db.Set<Certificate>().AsNoTracking().AsQueryable();
        if (q.UserIds is { } ids) { var list = ids.ToList(); certs = certs.Where(c => list.Contains(c.UserId)); }
        if (q.Since is { } s) certs = certs.Where(c => c.IssuedAt >= s);
        var rows = await certs.OrderBy(c => c.Title).ThenBy(c => c.IssuedAt)
            .Select(c => new { c.UserId, c.Title, c.Code, c.RecipientName, c.IssuedAt, c.ExpiresAt, c.Score, c.Revoked }).ToListAsync(ct);
        var people = await CustomReportService.PeopleAsync(directory, rows.Select(r => r.UserId), q.DepartmentId, ct);
        var labels = CustomReportRules.Statuses(Dataset).ToDictionary(x => x.Key, x => x.Label);
        var now = clock.UtcNow;
        return rows.Where(r => people.ContainsKey(r.UserId)).Select(r =>
        {
            var u = people[r.UserId];
            var status = r.Revoked ? "Revoked" : r.ExpiresAt is { } exp && exp < now ? "Expired" : "Valid";
            return new ReportRecord(new Dictionary<string, object?>
            {
                ["title"] = r.Title, ["code"] = r.Code, ["name"] = u.FullName, ["email"] = u.Email, ["department"] = u.DepartmentName,
                ["status"] = labels[status], ["score"] = r.Score, ["start"] = TenantZones.ToLocal(r.IssuedAt, q.Zone), ["due"] = TenantZones.ToLocal(r.ExpiresAt, q.Zone),
            }, status, status == "Valid", false, r.Score ?? 0);
        }).ToList();
    }
}
