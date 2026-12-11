using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lms.Web.Pages.Admin.Plans;

public sealed class ItemModel(TrainingPlanService plans, LmsDbContext db) : PlanPageModel
{
    [BindProperty(SupportsGet = true)] public Guid PlanId { get; set; }
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public PlanItemInput Input { get; set; } = new();
    /// <summary>"c:{id}" khoá học, "p:{id}" lộ trình, rỗng = chương trình khác.</summary>
    [BindProperty] public string? Program { get; set; }
    public TrainingPlan Plan { get; private set; } = null!;
    public List<(Guid Id, string Title)> Courses { get; private set; } = [];
    public List<(Guid Id, string Title)> Paths { get; private set; } = [];
    public List<(Guid Id, string Title)> Assignments { get; private set; } = [];
    public bool Locked => Plan.Status == PlanStatus.Approved;

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        if (Id is { } id)
        {
            var i = Plan.Items.FirstOrDefault(x => x.Id == id);
            if (i is null) return NotFound();
            Input = new PlanItemInput
            {
                Title = i.Title, CourseId = i.CourseId, LearningPathId = i.LearningPathId, AssignmentId = i.AssignmentId, PlannedMonth = i.PlannedMonth,
                Delivery = i.Delivery, Provider = i.Provider, TargetLearners = i.TargetLearners, EstimatedCost = i.EstimatedCost, Status = i.Status,
            };
            Program = i.CourseId is { } c ? $"c:{c}" : i.LearningPathId is { } p ? $"p:{p}" : null;
        }
        return Page();
    }

    public Task<IActionResult> OnPostAsync() =>
        RunAsync(async () =>
        {
            RequireManage();
            Input.CourseId = Program?.StartsWith("c:") == true && Guid.TryParse(Program[2..], out var c) ? c : null;
            Input.LearningPathId = Program?.StartsWith("p:") == true && Guid.TryParse(Program[2..], out var p) ? p : null;
            await plans.SaveItemAsync(PlanId, Id, Input, Ct);
        }, () => RedirectToPage("Detail", new { id = PlanId }), "Đã lưu hạng mục.", LoadAsync);

    private async Task LoadAsync()
    {
        Plan = await plans.GetAsync(PlanId, Ct);
        Courses = (await db.Set<Course>().AsNoTracking().Where(c => c.Status != CourseStatus.Archived).OrderBy(c => c.Title).Select(c => new { c.Id, c.Title }).ToListAsync(Ct))
            .Select(x => (x.Id, x.Title)).ToList();
        Paths = (await db.Set<LearningPath>().AsNoTracking().Where(p => p.Status != PathStatus.Archived).OrderBy(p => p.Title).Select(p => new { p.Id, p.Title }).ToListAsync(Ct))
            .Select(x => (x.Id, x.Title)).ToList();
        Assignments = (await db.Set<TrainingAssignment>().AsNoTracking().Where(a => a.Status != AssignmentStatus.Archived).OrderBy(a => a.Title).Select(a => new { a.Id, a.Title }).ToListAsync(Ct))
            .Select(x => (x.Id, x.Title)).ToList();
    }
}
