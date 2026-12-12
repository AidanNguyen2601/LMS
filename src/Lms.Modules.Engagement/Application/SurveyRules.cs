using Lms.Modules.Engagement.Domain;

namespace Lms.Modules.Engagement.Application;

/// <summary>Luật thuần của khảo sát: phòng ban được khảo sát, chỉ số gắn kết, che nhóm nhỏ, kiểm tra câu trả lời.</summary>
public static class SurveyRules
{
    /// <summary>Số người trả lời tối thiểu để hiện thống kê riêng của một phòng ban (bảo vệ ẩn danh).</summary>
    public const int MinGroupSize = 5;

    public static List<string> ParseOptions(string? options) =>
        (options ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    /// <summary>Phòng ban được khảo sát gồm các phòng ban đã chọn và mọi phòng ban con. Rỗng = toàn doanh nghiệp (null).</summary>
    public static HashSet<Guid>? ExpandAudience(IReadOnlyCollection<Guid> selected, IReadOnlyDictionary<Guid, Guid?> parents)
    {
        if (selected.Count == 0) return null;
        var result = new HashSet<Guid>(selected);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (id, parent) in parents)
                if (parent is { } p && result.Contains(p) && result.Add(id)) changed = true;
        }
        return result;
    }

    public static bool InAudience(HashSet<Guid>? expanded, Guid? departmentId) => expanded is null || (departmentId is { } d && expanded.Contains(d));

    /// <summary>Chỉ số gắn kết (0–100) = điểm trung bình các câu chấm điểm 1–5 quy về thang 100. Null nếu chưa có dữ liệu.</summary>
    public static double? EngagementIndex(IEnumerable<int> ratings)
    {
        var list = ratings.ToList();
        return list.Count == 0 ? null : Math.Round((list.Average() - 1) / 4 * 100, 1);
    }

    public static bool ShowGroup(int responses) => responses >= MinGroupSize;

    /// <summary>Kiểm tra một câu trả lời hợp lệ với câu hỏi; trả về thông báo lỗi hoặc null.</summary>
    public static string? ValidateAnswer(SurveyQuestion q, int? rating, string? text, string? choice)
    {
        var has = q.Type switch { SurveyQuestionType.Rating => rating != null, SurveyQuestionType.Text => !string.IsNullOrWhiteSpace(text), _ => !string.IsNullOrWhiteSpace(choice) };
        if (!has) return q.IsRequired ? $"Vui lòng trả lời câu: {q.Text}" : null;
        if (q.Type == SurveyQuestionType.Rating && rating is < 1 or > 5) return "Điểm đánh giá từ 1 đến 5.";
        if (q.Type == SurveyQuestionType.Text && text!.Length > 2000) return "Câu trả lời quá dài (tối đa 2000 ký tự).";
        if (q.Type == SurveyQuestionType.Choice && !ParseOptions(q.Options).Contains(choice!.Trim())) return "Lựa chọn không hợp lệ.";
        return null;
    }
}
