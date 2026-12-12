using Lms.Modules.Organization.Application;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin;

/// <summary>Kế hoạch kế nhiệm: vị trí then chốt, ứng viên kế nhiệm, mức sẵn sàng và khoảng cách năng lực. Dữ liệu nhạy cảm — chỉ bộ phận đào tạo/nhân sự.</summary>
[HasPermission(Permissions.TrainingManage)]
public sealed class SuccessionModel(SuccessionService service, UserService users, UserDirectory directory, DevelopmentPlanService development) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid? Id { get; set; }
    [BindProperty] public SuccessionInput Input { get; set; } = new();
    public List<SuccessionRow> Rows { get; private set; } = [];
    public SuccessionDetail? Detail { get; private set; }
    public uint? Version { get; private set; }
    public List<LookupItem> Users { get; private set; } = [];
    public List<LookupItem> JobTitles { get; private set; } = [];

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        Rows = await service.ListAsync(Ct);
        Users = await users.LookupAsync(Ct);
        JobTitles = await directory.JobTitlesAsync(Ct);
        if (Id is { } id) { Detail = await service.DetailAsync(id, Ct); Version = await service.VersionOfAsync(id, Ct); }
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        Lms.Modules.Training.Domain.SuccessionPlan? saved = null;
        return await RunAsync(async () => saved = await service.SaveAsync(Id, Input, Ct), () => RedirectToPage(new { id = saved!.Id }), "Đã lưu vị trí kế nhiệm.", LoadAsync);
    }

    public Task<IActionResult> OnPostDeleteAsync() =>
        RunAndRedirectAsync(() => service.DeleteAsync(Id!.Value, Ct), "Đã xoá vị trí kế nhiệm.", () => RedirectToPage());

    public Task<IActionResult> OnPostAddAsync(Guid userId, SuccessionReadiness readiness, string? note) =>
        RunAndRedirectAsync(() => service.AddCandidateAsync(Id!.Value, userId, readiness, note, Ct), "Đã cập nhật ứng viên kế nhiệm.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostPlanAsync(Guid userId) => RunAndRedirectAsync(async () =>
    {
        var detail = await service.DetailAsync(Id!.Value, Ct);
        if (detail.Candidates.All(c => c.UserId != userId)) throw new Lms.SharedKernel.Errors.NotFoundException("ứng viên");
        if (await development.AddGapsForTitleAsync(userId, Time.ToLocal(DateTime.UtcNow).Year, detail.Plan.JobTitleId, Ct) == 0)
            throw new Lms.SharedKernel.Errors.ValidationException("Không có khoảng cách năng lực nào cần thêm (hoặc đã có mục tiêu).");
    }, "Đã thêm mục tiêu vào kế hoạch phát triển của ứng viên.", () => RedirectToPage(new { id = Id }));

    public Task<IActionResult> OnPostRemoveAsync(Guid candidateId) =>
        RunAndRedirectAsync(() => service.RemoveCandidateAsync(Id!.Value, candidateId, Ct), "Đã bỏ ứng viên.", () => RedirectToPage(new { id = Id }));
}
