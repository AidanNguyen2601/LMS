using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Assignments;

[HasPermission(Permissions.TrainingManage)]
public sealed class EditModel(AssignmentService assignments, CourseAdminService courses, LearningPathService paths, UserDirectory directory, UserService users) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public AssignmentInput Input { get; set; } = new();
    [BindProperty] public DateTime? DueDateLocal { get; set; }
    [BindProperty] public bool AllUsers { get; set; }
    [BindProperty] public List<Guid> DepartmentIds { get; set; } = [];
    [BindProperty] public List<Guid> JobTitleIds { get; set; } = [];
    [BindProperty] public List<Guid> UserIds { get; set; } = [];
    /// <summary>Doanh nghiệp đông người: chọn cá nhân bằng email (mỗi dòng một email) thay cho danh sách chọn.</summary>
    [BindProperty] public string? UserEmails { get; set; }
    public bool UseEmailPicker { get; private set; }
    [BindProperty] public List<Guid> GroupIds { get; set; } = [];
    public List<LookupItem> Groups { get; private set; } = [];
    public List<LookupItem> Courses { get; private set; } = [];
    public List<LearningPath> Paths { get; private set; } = [];
    public List<LookupItem> Departments { get; private set; } = [];
    public List<LookupItem> JobTitles { get; private set; } = [];
    public List<LookupItem> Users { get; private set; } = [];

    public async Task OnGetAsync(Guid? courseId)
    {
        await LoadAsync();
        if (Id is { } id)
        {
            await LoadFormVersionAsync<TrainingAssignment>(id);
            var a = await assignments.GetAsync(id, Ct);
            Input = new AssignmentInput
            {
                Title = a.Title, Description = a.Description, TargetType = a.TargetType, CourseId = a.CourseId, LearningPathId = a.LearningPathId, IsMandatory = a.IsMandatory,
                DueMode = a.DueMode, DueDate = a.DueDate, DueDays = a.DueDays, RecurrenceMonths = a.RecurrenceMonths, AutoAssignNewUsers = a.AutoAssignNewUsers,
                ReminderDaysBefore = a.ReminderDaysBefore, OverdueReminderEveryDays = a.OverdueReminderEveryDays, EscalateToManager = a.EscalateToManager, NotifyOnAssign = a.NotifyOnAssign,
            };
            AllUsers = a.Audiences.Any(x => x.Kind == AudienceKind.AllUsers);
            DepartmentIds = a.Audiences.Where(x => x.Kind == AudienceKind.Department && x.RefId != null).Select(x => x.RefId!.Value).ToList();
            JobTitleIds = a.Audiences.Where(x => x.Kind == AudienceKind.JobTitle && x.RefId != null).Select(x => x.RefId!.Value).ToList();
            UserIds = a.Audiences.Where(x => x.Kind == AudienceKind.User && x.RefId != null).Select(x => x.RefId!.Value).ToList();
            GroupIds = a.Audiences.Where(x => x.Kind == AudienceKind.Group && x.RefId != null).Select(x => x.RefId!.Value).ToList();
            if (UseEmailPicker) UserEmails = string.Join("\n", await directory.EmailsOfAsync(UserIds, Ct));
        }
        else if (courseId is not null) Input.CourseId = courseId;
    }

    public async Task<IActionResult> OnPostAsync(bool sync)
    {
        Input.DueDate = DueDateLocal is { } d ? Time.EndOfDayUtc(d) : null;
        Input.Audiences = [];
        if (AllUsers) Input.Audiences.Add(new AudienceRule(AudienceKind.AllUsers, null, true));
        Input.Audiences.AddRange(DepartmentIds.Select(x => new AudienceRule(AudienceKind.Department, x, true)));
        Input.Audiences.AddRange(JobTitleIds.Select(x => new AudienceRule(AudienceKind.JobTitle, x, false)));
        if (UserEmails is not null)
        {
            try { UserIds = await directory.ResolveEmailsAsync(UserEmails, Ct); }
            catch (Lms.SharedKernel.Errors.ValidationException ex) { ModelState.AddModelError("", ex.Message); await LoadAsync(); return Page(); }
        }
        Input.Audiences.AddRange(UserIds.Select(x => new AudienceRule(AudienceKind.User, x, false)));
        Input.Audiences.AddRange(GroupIds.Select(x => new AudienceRule(AudienceKind.Group, x, false)));
        TrainingAssignment? saved = null;
        SyncResult? result = null;
        return await RunAsync(async () =>
        {
            ExpectFormVersion<TrainingAssignment>(Id);
            saved = await assignments.SaveAsync(Id, Input, Ct);
            if (sync) result = await assignments.SyncAsync(saved.Id, Ct);
        }, () =>
        {
            Flash = result is { } r ? $"Đã giao cho {r.Added} người mới (tổng {r.TotalTargets}, {r.AlreadyCompleted} người đã hoàn thành từ trước)." : "Đã lưu đợt giao.";
            return RedirectToPage("Detail", new { id = saved!.Id });
        }, null, LoadAsync);
    }

    private async Task LoadAsync()
    {
        Courses = await courses.LookupAsync(true, Ct);
        Paths = (await paths.ListAsync(Ct)).Where(p => p.Status == PathStatus.Published).ToList();
        Departments = await directory.DepartmentsAsync(Ct);
        JobTitles = await directory.JobTitlesAsync(Ct);
        Groups = await directory.GroupsAsync(Ct);
        UseEmailPicker = await directory.ActiveCountAsync(Ct) > UserDirectory.PickerLimit;
        Users = UseEmailPicker ? [] : await users.LookupAsync(Ct);
    }
}
