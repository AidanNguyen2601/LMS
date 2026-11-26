using System.Text;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Security;
using Lms.SharedKernel.Text;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Admin.QuestionBanks;

[HasPermission(Permissions.AssessmentsManage)]
public sealed class DetailModel(QuestionBankService banks) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public Guid Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public Difficulty? Difficulty { get; set; }
    public QuestionBank? Bank { get; private set; }
    public List<Question> Questions { get; private set; } = [];
    public List<string> ImportErrors { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Bank = await banks.GetAsync(Id, Ct);
        Questions = await banks.QuestionsAsync(Id, Q, Difficulty, Ct);
    }

    public async Task<IActionResult> OnPostImportAsync(IFormFile file)
    {
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
        var (count, errors) = await banks.ImportCsvAsync(Id, await reader.ReadToEndAsync(Ct), Ct);
        Flash = $"Đã nhập {count} câu hỏi.";
        ImportErrors = errors;
        await OnGetAsync();
        return Page();
    }

    public IActionResult OnGetTemplate() => File(Csv.Write(QuestionCsvParser.Template,
    [
        ["mot", "Thủ đô của Việt Nam là?", "*Hà Nội|Huế|Đà Nẵng", 1, "de", "Hà Nội là thủ đô từ 1945."],
        ["nhieu", "Chọn các số chẵn", "*2|3|*4|5", 2, "tb", ""],
        ["dungsai", "Trái đất quay quanh Mặt trời.", "Đúng", 1, "de", ""],
        ["dien", "2 + 2 = ?", "4|bốn", 1, "de", ""],
        ["tuluan", "Trình bày quy trình xử lý sự cố an toàn thông tin.", "", 5, "kho", ""],
    ]), "text/csv", "mau-cau-hoi.csv");
}
