using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Admin;

/// <summary>Danh mục năng lực và khoá học giúp đạt từng cấp độ.</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class CompetenciesModel(CompetencyService competencies, LmsDbContext db) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public CompetencyInput Input { get; set; } = new();
    public List<CompetencyRow> Rows { get; private set; } = [];
    public List<(Guid Id, string Title)> Courses { get; private set; } = [];
    public Dictionary<Guid, int> Links { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync(true);

    public async Task<IActionResult> OnPostSaveAsync()
    {
        Competency? saved = null;
        return await RunAsync(async () => saved = await competencies.SaveAsync(Id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu năng lực.", () => LoadAsync(false));
    }

    /// <summary>Form gửi các ô "level_{courseId}" (0–5).</summary>
    public Task<IActionResult> OnPostLinksAsync() =>
        RunAndRedirectAsync(() =>
        {
            var levels = new Dictionary<Guid, int>();
            foreach (var (k, v) in Request.Form.Where(f => f.Key.StartsWith("level_")))
                if (Guid.TryParse(k["level_".Length..], out var cid) && int.TryParse(v.ToString(), out var lv)) levels[cid] = lv;
            return competencies.SetCourseLinksAsync(Id!.Value, levels, Ct);
        }, "Đã lưu khoá học của năng lực.", () => RedirectToPage(new { id = Id }));

    private async Task LoadAsync(bool fill)
    {
        Rows = await competencies.ListAsync(Ct);
        if (Id is { } id)
        {
            var c = await competencies.GetAsync(id, Ct);
            if (fill) Input = new CompetencyInput { Code = c.Code, Name = c.Name, Description = c.Description, IsActive = c.IsActive };
            Links = await competencies.CourseLinksAsync(id, Ct);
            Courses = (await db.Set<Course>().AsNoTracking().Where(x => x.Status == CourseStatus.Published).OrderBy(x => x.Title).Select(x => new { x.Id, x.Title }).ToListAsync(Ct)).Select(x => (x.Id, x.Title)).ToList();
        }
    }
}
