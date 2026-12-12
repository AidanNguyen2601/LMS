using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Admin.Exams;

/// <summary>Nhật ký giám sát và ảnh camera của một lượt thi (cho người quản lý đề thi/giám khảo).</summary>
[HasPermission(Permissions.AssessmentsManage)]
public sealed class ProctoringModel(ProctoringService proctoring) : LmsPageModel
{
    [Microsoft.AspNetCore.Mvc.BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    public ProctorReport R { get; private set; } = null!;
    public async Task OnGetAsync() => R = await proctoring.ReportAsync(Id, Ct);
}
