using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Application;

public enum IntakeState { Upcoming, Open, Full, Closed }

/// <summary>Luật trạng thái đợt khai giảng (thuần).</summary>
public static class IntakeRules
{
    public static IntakeState State(DateTime now, DateTime? openAt, DateTime? closeAt, int? capacity, int enrolled)
    {
        if (closeAt is { } c && now > c) return IntakeState.Closed;
        if (openAt is { } o && now < o) return IntakeState.Upcoming;
        if (capacity is { } cap && enrolled >= cap) return IntakeState.Full;
        return IntakeState.Open;
    }
}

public sealed class IntakeInput
{
    public string Name { get; set; } = "";
    public DateTime? OpenAt { get; set; }
    public DateTime? CloseAt { get; set; }
    public DateTime? EndAt { get; set; }
    public int? Capacity { get; set; }
}

/// <summary>Version: phiên bản dữ liệu (xmin) để form sửa trên trang danh sách chống ghi đè.</summary>
public sealed record IntakeRow(Guid Id, Guid CourseId, string Name, DateTime? OpenAt, DateTime? CloseAt, DateTime? EndAt, int? Capacity, int Enrolled, IntakeState State, uint Version = 0);

public sealed class CourseIntakeService(DbContext db, IClock clock)
{
    public async Task<List<IntakeRow>> ListAsync(Guid courseId, CancellationToken ct = default)
    {
        var loaded = await db.Set<CourseIntake>().AsNoTracking().Where(i => i.CourseId == courseId)
            .Select(i => new { Intake = i, Version = EF.Property<uint>(i, "Version") }).ToListAsync(ct);
        var intakes = loaded.Select(x => x.Intake).ToList();
        var versions = loaded.ToDictionary(x => x.Intake.Id, x => x.Version);
        var ids = intakes.Select(i => i.Id).ToList();
        var counts = await db.Set<Enrollment>().AsNoTracking().Where(e => e.IntakeId != null && ids.Contains(e.IntakeId.Value))
            .GroupBy(e => e.IntakeId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var now = clock.UtcNow;
        return intakes.OrderBy(i => i.OpenAt ?? DateTime.MinValue).ThenBy(i => i.Name).Select(i =>
        {
            var n = counts.GetValueOrDefault(i.Id);
            return new IntakeRow(i.Id, i.CourseId, i.Name, i.OpenAt, i.CloseAt, i.EndAt, i.Capacity, n, IntakeRules.State(now, i.OpenAt, i.CloseAt, i.Capacity, n), versions[i.Id]);
        }).ToList();
    }

    public async Task<CourseIntake> SaveAsync(Guid courseId, Guid? id, IntakeInput input, CancellationToken ct = default)
    {
        new Guard().NotEmpty(input.Name, "name", "Tên đợt").MaxLength(input.Name, 200, "name", "Tên đợt").ThrowIfInvalid();
        if (input.OpenAt is { } o && input.CloseAt is { } c && c <= o) throw new ValidationException("Ngày đóng đăng ký phải sau ngày mở.");
        if (input.EndAt is { } e && input.CloseAt is { } c2 && e < c2) throw new ValidationException("Hạn hoàn thành không được trước ngày đóng đăng ký.");
        if (input.Capacity is < 1) throw new ValidationException("Sĩ số tối đa phải từ 1 trở lên.");
        if (!await db.Set<Course>().AnyAsync(x => x.Id == courseId, ct)) throw new NotFoundException("khoá học");
        CourseIntake i;
        if (id is { } iid)
        {
            i = await db.Set<CourseIntake>().FirstOrDefaultAsync(x => x.Id == iid && x.CourseId == courseId, ct) ?? throw new NotFoundException("đợt khai giảng");
            if (input.Capacity is { } cap && await db.Set<Enrollment>().CountAsync(x => x.IntakeId == iid, ct) > cap)
                throw new ValidationException("Sĩ số mới nhỏ hơn số học viên đã đăng ký.");
        }
        else db.Add(i = new CourseIntake { CourseId = courseId });
        i.Name = input.Name.Trim(); i.OpenAt = input.OpenAt; i.CloseAt = input.CloseAt; i.EndAt = input.EndAt; i.Capacity = input.Capacity;
        await db.SaveChangesAsync(ct);
        return i;
    }

    public async Task DeleteAsync(Guid courseId, Guid id, CancellationToken ct = default)
    {
        var i = await db.Set<CourseIntake>().FirstOrDefaultAsync(x => x.Id == id && x.CourseId == courseId, ct) ?? throw new NotFoundException("đợt khai giảng");
        if (await db.Set<Enrollment>().AnyAsync(e => e.IntakeId == id, ct)) throw new ValidationException("Đợt đã có học viên đăng ký, không xoá được (giữ lịch sử đào tạo).");
        db.Remove(i);
        await db.SaveChangesAsync(ct);
    }
}
