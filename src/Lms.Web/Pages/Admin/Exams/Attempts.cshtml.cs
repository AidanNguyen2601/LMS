using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.Exams;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class AttemptsModel(ExamAdminService exams) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    public string ExamTitle { get; private set; } = "";
    public List<AttemptRow> Rows { get; private set; } = [];

    public async Task OnGetAsync()
    {
        ExamTitle = (await exams.GetAsync(Id, Ct)).Title;
        Rows = await exams.AttemptsAsync(Id, Ct);
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        await OnGetAsync();
        var bytes = Csv.Write(["Học viên", "Phòng ban", "Lần", "Bắt đầu", "Nộp", "Trạng thái", "Điểm %", "Đạt", "Vi phạm giám sát"],
            Rows.Select(r => new object?[] { r.FullName, r.Department, r.AttemptNo, Time.ToLocal(r.StartedAt), Time.ToLocal(r.SubmittedAt), Labels.Of(r.Status), r.ScorePercent, r.Passed, r.ViolationCount }), Loc.Lookup);
        return File(bytes, "text/csv", $"ket-qua-thi-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
}
