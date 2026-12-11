using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class PathsModel(LearnerService learner, EnrollmentService enrollments) : LmsPageModel
{
    public List<LearningPath> Catalog { get; private set; } = [];
    public (LearningPath Path, List<(Course Course, bool IsRequired, Enrollment? Enrollment)> Courses, PathEnrollment? Mine)? Detail { get; private set; }
    /// <summary>Khoá học đang bị khoá (lộ trình tuần tự, khoá trước chưa xong).</summary>
    public HashSet<Guid> Locked { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid? id)
    {
        if (id is { } pid)
        {
            Detail = await learner.PathDetailAsync(UserId, pid, Ct);
            if (Detail is null) return NotFound();
            if (Detail.Value.Mine is null && Detail.Value.Path.Status != PathStatus.Published) return NotFound();
            Locked = await learner.PathLocksAsync(UserId, pid, Ct);
        }
        else Catalog = await learner.PathCatalogAsync(Ct);
        return Page();
    }

    public Task<IActionResult> OnPostEnrollAsync(Guid id) =>
        RunAndRedirectAsync(() => enrollments.EnrollPathAsync(UserId, id, EnrollmentSource.Self, null, Ct), "Đã tham gia lộ trình.", () => RedirectToPage(new { id }));
}
