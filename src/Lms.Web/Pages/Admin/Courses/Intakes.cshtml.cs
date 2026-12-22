using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Courses;

/// <summary>Đợt khai giảng của khoá học: ngày mở/đóng đăng ký, sĩ số, hạn hoàn thành chung.</summary>
[HasPermission(Permissions.CoursesManage)]
public sealed class IntakesModel(CourseAdminService courses, CourseIntakeService intakes) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty] public IntakeForm Input { get; set; } = new();
    public string CourseTitle { get; private set; } = "";
    public List<IntakeRow> Rows { get; private set; } = [];

    public sealed class IntakeForm
    {
        public Guid? IntakeId { get; set; }
        public string Name { get; set; } = "";
        public DateTime? OpenAt { get; set; }
        public DateTime? CloseAt { get; set; }
        public DateTime? EndAt { get; set; }
        public int? Capacity { get; set; }
    }

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        CourseTitle = (await courses.GetAsync(Id, Ct)).Title;
        Rows = await intakes.ListAsync(Id, Ct);
    }

    public Task<IActionResult> OnPostSaveAsync()
    {
        if (Input.IntakeId is { } editing) ExpectFormVersion<CourseIntake>(editing);   // người khác vừa sửa đợt này → báo, không ghi đè
        return RunAsync(
            () => intakes.SaveAsync(Id, Input.IntakeId, new IntakeInput
            {
                Name = Input.Name, Capacity = Input.Capacity, OpenAt = Time.ToUtc(Input.OpenAt), CloseAt = Time.ToUtc(Input.CloseAt), EndAt = Time.ToUtc(Input.EndAt)
            }, Ct), () => RedirectToPage(new { id = Id }), "Đã lưu đợt khai giảng.", LoadAsync);
    }

    public Task<IActionResult> OnPostDeleteAsync(Guid intakeId) =>
        RunAndRedirectAsync(() => intakes.DeleteAsync(Id, intakeId, Ct), "Đã xoá đợt khai giảng.", () => RedirectToPage(new { id = Id }));
}
