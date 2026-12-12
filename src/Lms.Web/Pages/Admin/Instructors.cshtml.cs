using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Giảng viên và đối tác đào tạo: hồ sơ, đơn giá giờ giảng, giờ dạy/chi phí/đánh giá, lịch bận; ghi chi phí giảng vào kế hoạch ngân sách.</summary>
[HasPermission(Permissions.SessionsManage)]
public sealed class InstructorsModel(InstructorService instructors, UserService users, TrainingPlanService plans) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public InstructorInput Input { get; set; } = new();
    public List<InstructorRow> Rows { get; private set; } = [];
    public InstructorDetail? Detail { get; private set; }
    public List<LookupItem> Users { get; private set; } = [];
    public List<PlanListItem> OpenPlans { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync(true);

    public async Task<IActionResult> OnPostSaveAsync()
    {
        InstructorProfile? saved = null;
        return await RunAsync(async () => saved = await instructors.SaveAsync(Id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu hồ sơ giảng viên.", () => LoadAsync(false));
    }

    public Task<IActionResult> OnPostRecordCostAsync(Guid sessionId, Guid planId) =>
        RunAndRedirectAsync(() => instructors.RecordCostAsync(sessionId, planId, Ct), "Đã ghi chi phí giờ giảng vào kế hoạch.", () => RedirectToPage(new { id = Id }));

    private async Task LoadAsync(bool fillInput)
    {
        Rows = await instructors.ListAsync(Ct);
        Users = await users.LookupAsync(Ct);
        OpenPlans = (await plans.ListAsync(null, Ct)).Where(p => p.Status == PlanStatus.Approved).ToList();
        if (Id is { } id)
        {
            Detail = await instructors.DetailAsync(id, Ct);
            if (fillInput)
            {
                var p = Detail.Profile;
                Input = new InstructorInput { Kind = p.Kind, UserId = p.UserId, FullName = p.FullName, Email = p.Email, Phone = p.Phone, Organization = p.Organization, Expertise = p.Expertise, HourlyRate = p.HourlyRate, Bio = p.Bio, IsActive = p.IsActive };
            }
        }
    }
}
