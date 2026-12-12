using Lms.SharedKernel.Abstractions;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Training.Application;

public sealed class InstructorInput
{
    public InstructorKind Kind { get; set; } = InstructorKind.Internal;
    public Guid? UserId { get; set; }
    public string FullName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Organization { get; set; }
    public string? Expertise { get; set; }
    public decimal HourlyRate { get; set; }
    public string? Bio { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record InstructorRow(InstructorProfile Profile, int Sessions, double Hours, decimal Cost, double? AvgRating);
public sealed record InstructorSessionRow(VirtualSession Session, double Hours, decimal Cost, double? AvgRating, int Ratings, bool CostRecorded);
public sealed record InstructorDetail(InstructorProfile Profile, List<InstructorSessionRow> Past, List<VirtualSession> Upcoming);

/// <summary>Hồ sơ giảng viên/đối tác: danh sách, giờ giảng, chi phí, đánh giá, lịch bận; ghi chi phí giảng vào kế hoạch ngân sách.</summary>
public sealed class InstructorService(DbContext db, IClock clock, UserDirectory directory, TrainingPlanService plans)
{
    public async Task<List<InstructorProfile>> LookupAsync(CancellationToken ct = default) =>
        await db.Set<InstructorProfile>().AsNoTracking().Where(i => i.IsActive).OrderBy(i => i.FullName).ToListAsync(ct);

    public async Task<InstructorProfile> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Set<InstructorProfile>().FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("giảng viên");

    public async Task<InstructorProfile> SaveAsync(Guid? id, InstructorInput input, CancellationToken ct = default)
    {
        var g = new Guard().NotEmpty(input.FullName, "FullName", "Họ tên").MaxLength(input.FullName, 200, "FullName", "Họ tên")
            .MaxLength(input.Email, 200, "Email", "Email").MaxLength(input.Phone, 50, "Phone", "Điện thoại").MaxLength(input.Organization, 200, "Organization", "Đơn vị")
            .MaxLength(input.Expertise, 500, "Expertise", "Chuyên môn").MaxLength(input.Bio, 2000, "Bio", "Giới thiệu")
            .Require(input.HourlyRate >= 0, "HourlyRate", "Đơn giá giờ giảng không được âm.");
        if (input.Kind == InstructorKind.Internal && input.UserId is null) g.Require(false, "UserId", "Giảng viên nội bộ cần chọn tài khoản.");
        g.ThrowIfInvalid();
        if (input.UserId is { } uid && await directory.GetAsync(uid, ct) is null) throw new NotFoundException("người dùng");
        if (input.UserId is { } u2 && await db.Set<InstructorProfile>().AnyAsync(i => i.UserId == u2 && i.Id != id, ct)) throw new ValidationException("Tài khoản này đã có hồ sơ giảng viên.");
        var p = id is { } e ? await GetAsync(e, ct) : new InstructorProfile();
        p.Kind = input.Kind; p.UserId = input.Kind == InstructorKind.Internal ? input.UserId : null;
        p.FullName = input.FullName.Trim(); p.Email = input.Email?.Trim(); p.Phone = input.Phone?.Trim(); p.Organization = input.Organization?.Trim();
        p.Expertise = input.Expertise?.Trim(); p.HourlyRate = input.HourlyRate; p.Bio = input.Bio?.Trim(); p.IsActive = input.IsActive;
        if (id is null) db.Add(p);
        await db.SaveChangesAsync(ct);
        return p;
    }

    public async Task<List<InstructorRow>> ListAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var profiles = await db.Set<InstructorProfile>().AsNoTracking().OrderBy(i => i.FullName).ToListAsync(ct);
        var sessions = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.InstructorProfileId != null && s.Status != SessionStatus.Cancelled && s.StartAt <= now).ToListAsync(ct);
        return profiles.Select(p =>
        {
            var mine = sessions.Where(s => s.InstructorProfileId == p.Id).ToList();
            var ratings = mine.SelectMany(s => s.Attendees).Where(a => a.InstructorRating != null).Select(a => (double)a.InstructorRating!.Value).ToList();
            return new InstructorRow(p, mine.Count, Math.Round(mine.Sum(s => s.DurationMinutes) / 60.0, 1), mine.Sum(s => InstructorRules.Cost(p.HourlyRate, s.DurationMinutes)),
                ratings.Count == 0 ? null : Math.Round(ratings.Average(), 2));
        }).ToList();
    }

    public async Task<InstructorDetail> DetailAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        var now = clock.UtcNow;
        var all = await db.Set<VirtualSession>().AsNoTracking().Include(s => s.Attendees)
            .Where(s => s.InstructorProfileId == id && s.Status != SessionStatus.Cancelled).OrderBy(s => s.StartAt).ToListAsync(ct);
        var past = all.Where(s => s.StartAt <= now).OrderByDescending(s => s.StartAt).Select(s =>
        {
            var r = s.Attendees.Where(a => a.InstructorRating != null).Select(a => (double)a.InstructorRating!.Value).ToList();
            return new InstructorSessionRow(s, Math.Round(s.DurationMinutes / 60.0, 2), InstructorRules.Cost(p.HourlyRate, s.DurationMinutes), r.Count == 0 ? null : Math.Round(r.Average(), 2), r.Count, s.InstructorExpenseId != null);
        }).ToList();
        return new InstructorDetail(p, past, all.Where(s => s.StartAt > now).ToList());
    }

    /// <summary>Buổi khác của cùng giảng viên trùng giờ (dùng khi lưu lớp). Null = không trùng.</summary>
    public async Task<VirtualSession?> FindConflictAsync(Guid profileId, DateTime start, int minutes, Guid? excludeSessionId, CancellationToken ct = default)
    {
        var from = start.AddHours(-24); var to = start.AddMinutes(minutes).AddHours(24);
        var near = await db.Set<VirtualSession>().AsNoTracking()
            .Where(s => s.InstructorProfileId == profileId && s.Status == SessionStatus.Scheduled && s.Id != excludeSessionId && s.StartAt > from && s.StartAt < to).ToListAsync(ct);
        return near.FirstOrDefault(s => InstructorRules.Overlaps(start, minutes, s.StartAt, s.DurationMinutes));
    }

    /// <summary>Ghi chi phí giờ giảng của một buổi đã diễn ra vào kế hoạch ngân sách (loại "Giảng viên"). Mỗi buổi chỉ ghi một lần.</summary>
    public async Task RecordCostAsync(Guid sessionId, Guid planId, CancellationToken ct = default)
    {
        var s = await db.Set<VirtualSession>().FirstOrDefaultAsync(x => x.Id == sessionId, ct) ?? throw new NotFoundException("lớp học");
        if (s.InstructorProfileId is not { } pid) throw new ValidationException("Lớp chưa gắn hồ sơ giảng viên.");
        if (s.InstructorExpenseId != null) throw new ValidationException("Chi phí giảng viên của buổi này đã được ghi.");
        if (s.StartAt > clock.UtcNow) throw new ValidationException("Chỉ ghi chi phí sau khi buổi học đã diễn ra.");
        var p = await GetAsync(pid, ct);
        var cost = InstructorRules.Cost(p.HourlyRate, s.DurationMinutes);
        if (cost <= 0) throw new ValidationException("Đơn giá giờ giảng bằng 0, không có chi phí để ghi.");
        var e = await plans.AddExpenseAsync(planId, new ExpenseInput
        {
            SpentOn = DateOnly.FromDateTime(s.StartAt), Category = ExpenseCategory.Instructor, Amount = cost, Vendor = p.Organization ?? p.FullName,
            Description = $"Giờ giảng: {s.Title} — {p.FullName} ({s.DurationMinutes} phút)",
        }, ct);
        s.InstructorExpenseId = e.Id;
        await db.SaveChangesAsync(ct);
    }
}
