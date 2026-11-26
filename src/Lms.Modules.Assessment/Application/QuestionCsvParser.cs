using Lms.Modules.Assessment.Domain;
using Lms.SharedKernel.Text;

namespace Lms.Modules.Assessment.Application;

public sealed record ParsedQuestion(QuestionType Type, string Text, IReadOnlyList<(string Text, bool IsCorrect)> Options, decimal Points, Difficulty Difficulty, string? Explanation);

/// <summary>
/// Nhập câu hỏi từ CSV. Cột: Loai, CauHoi, DapAn, Diem, DoKho, GiaiThich.
/// Loai: mot | nhieu | dungsai | dien | tuluan. DapAn: các phương án cách nhau "|", đáp án đúng có dấu * ở đầu.
/// VD: mot,"Thủ đô Việt Nam?","*Hà Nội|Huế|Đà Nẵng",1,de,
/// </summary>
public static class QuestionCsvParser
{
    public static readonly string[] Template = ["Loai", "CauHoi", "DapAn", "Diem", "DoKho", "GiaiThich"];

    public static (List<ParsedQuestion> Questions, List<string> Errors) Parse(string csv)
    {
        var result = new List<ParsedQuestion>();
        var errors = new List<string>();
        var line = 1;
        foreach (var r in Csv.ParseWithHeader(csv))
        {
            line++;
            string Get(string k) => r.TryGetValue(k, out var v) ? v.Trim() : "";
            var typeText = TextUtil.RemoveDiacritics(Get("Loai")).ToLowerInvariant().Replace(" ", "");
            QuestionType? type = typeText switch
            {
                "mot" or "single" or "1" => QuestionType.SingleChoice,
                "nhieu" or "multi" or "multiple" or "2" => QuestionType.MultipleChoice,
                "dungsai" or "truefalse" or "3" => QuestionType.TrueFalse,
                "dien" or "fill" or "4" => QuestionType.FillBlank,
                "tuluan" or "essay" or "5" => QuestionType.Essay,
                _ => null,
            };
            var text = Get("CauHoi");
            if (type is null) { errors.Add($"Dòng {line}: loại câu hỏi '{Get("Loai")}' không hợp lệ."); continue; }
            if (text.Length == 0) { errors.Add($"Dòng {line}: thiếu nội dung câu hỏi."); continue; }
            var options = Get("DapAn").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(o => o.StartsWith('*') ? (o[1..].Trim(), true) : (o, false)).ToList();
            if (type == QuestionType.TrueFalse)
            {
                var answer = TextUtil.RemoveDiacritics(Get("DapAn").Trim('*', ' ')).ToLowerInvariant();
                var isTrue = answer is "dung" or "true" or "d" or "1";
                if (!isTrue && answer is not ("sai" or "false" or "s" or "0")) { errors.Add($"Dòng {line}: câu đúng/sai cần đáp án 'Đúng' hoặc 'Sai'."); continue; }
                options = [("Đúng", isTrue), ("Sai", !isTrue)];
            }
            var correctCount = options.Count(o => o.Item2);
            var problem = type switch
            {
                QuestionType.SingleChoice when options.Count < 2 || correctCount != 1 => "câu một đáp án cần ≥ 2 phương án và đúng 1 đáp án có dấu *.",
                QuestionType.MultipleChoice when options.Count < 2 || correctCount < 1 => "câu nhiều đáp án cần ≥ 2 phương án và ít nhất 1 đáp án có dấu *.",
                QuestionType.FillBlank when options.Count < 1 => "câu điền khuyết cần ít nhất một đáp án.",
                _ => null,
            };
            if (problem is not null) { errors.Add($"Dòng {line}: {problem}"); continue; }
            if (type == QuestionType.FillBlank) options = options.Select(o => (o.Item1, true)).ToList();
            var points = decimal.TryParse(Get("Diem").Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var p) && p > 0 ? p : 1;
            var diff = TextUtil.RemoveDiacritics(Get("DoKho")).ToLowerInvariant() switch
            {
                "de" or "easy" or "1" => Difficulty.Easy,
                "kho" or "hard" or "3" => Difficulty.Hard,
                _ => Difficulty.Medium,
            };
            result.Add(new ParsedQuestion(type.Value, text, options, points, diff, Get("GiaiThich") is { Length: > 0 } ex ? ex : null));
        }
        return (result, errors);
    }
}
