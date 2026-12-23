using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

/// <summary>Ẩn danh hoá (module Học tập): xoá ghi chú cá nhân trong bài học, thay tên người học trong statement xAPI. Giữ tiến độ, ghi danh, hoàn thành.</summary>
internal sealed class UserAnonymizedLearningHandler(DbContext db) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        await db.Set<LessonNote>().Where(n => n.UserId == e.UserId).ExecuteDeleteAsync(ct);
        // Dữ liệu gói SCORM lưu lại tên học viên do trình phát cung cấp (cmi.core.student_name / cmi.learner_name)
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE learning.scorm_runtime SET "DataJson" = "DataJson" - 'cmi.core.student_name' - 'cmi.learner_name'
            WHERE "TenantId" = {e.TenantId} AND "UserId" = {e.UserId}
            """, ct);
        var name = AnonymizationRules.NameFor(e.UserId);
        await db.Database.ExecuteSqlInterpolatedAsync($$"""
            UPDATE learning.xapi_statements SET "Raw" = jsonb_set("Raw", '{actor,name}', to_jsonb({{name}}::text))
            WHERE "TenantId" = {{e.TenantId}} AND "UserId" = {{e.UserId}} AND jsonb_exists("Raw" -> 'actor', 'name')
            """, ct);
    }
}
