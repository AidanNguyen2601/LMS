using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Events;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

/// <summary>Ẩn danh hoá (module Đào tạo): hồ sơ giảng viên nội bộ gắn tài khoản này — thay tên, xoá liên hệ và giới thiệu. Giữ chi phí, lớp đã dạy.</summary>
internal sealed class UserAnonymizedTrainingHandler(DbContext db) : IEventHandler<UserAnonymized>
{
    public async Task HandleAsync(UserAnonymized e, CancellationToken ct)
    {
        var name = AnonymizationRules.NameFor(e.UserId);
        await db.Set<InstructorProfile>().Where(i => i.UserId == e.UserId).ExecuteUpdateAsync(s => s
            .SetProperty(i => i.FullName, name).SetProperty(i => i.Email, (string?)null).SetProperty(i => i.Phone, (string?)null)
            .SetProperty(i => i.Bio, (string?)null).SetProperty(i => i.IsActive, false), ct);
    }
}
