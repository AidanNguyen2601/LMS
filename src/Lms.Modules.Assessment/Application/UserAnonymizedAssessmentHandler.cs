using Lms.Modules.Assessment.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Assessment.Application;

/// <summary>
/// Ẩn danh hoá (module Đánh giá): thay tên trên chứng chỉ, xoá ảnh giám sát thi (ảnh khuôn mặt). Giữ lượt thi, điểm, chứng chỉ (mã tra cứu vẫn hợp lệ).
/// </summary>
internal sealed class UserAnonymizedAssessmentHandler(DbContext db, IFileStorage storage) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        var name = AnonymizationRules.NameFor(e.UserId);
        await db.Set<Certificate>().Where(c => c.UserId == e.UserId).ExecuteUpdateAsync(s => s.SetProperty(c => c.RecipientName, name), ct);
        var attempts = db.Set<ExamAttempt>().Where(a => a.UserId == e.UserId).Select(a => a.Id);
        var snapshots = await db.Set<AttemptSnapshot>().Where(s => attempts.Contains(s.AttemptId)).Select(s => new { s.Id, s.FileKey }).ToListAsync(ct);
        foreach (var s in snapshots) await storage.DeleteAsync(s.FileKey, ct);
        await db.Set<AttemptSnapshot>().Where(s => attempts.Contains(s.AttemptId)).ExecuteDeleteAsync(ct);
    }
}
