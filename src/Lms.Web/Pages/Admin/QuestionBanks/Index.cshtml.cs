using Lms.Modules.Assessment.Application;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.QuestionBanks;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class IndexModel(QuestionBankService banks) : LmsPageModel
{
    public List<BankListItem> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await banks.ListAsync(Ct);

    public async Task<IActionResult> OnPostCreateAsync(string name, string? description)
    {
        Guid id = default;
        return await RunAsync(async () => id = (await banks.SaveAsync(null, name, description, Ct)).Id,
            () => RedirectToPage("Detail", new { id }), "Đã tạo ngân hàng câu hỏi.", OnGetAsync);
    }

    public Task<IActionResult> OnPostDeleteAsync(Guid id) =>
        RunAndRedirectAsync(() => banks.DeleteAsync(id, Ct), "Đã xoá.", () => RedirectToPage());
}
