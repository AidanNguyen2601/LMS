using Lms.Modules.Assessment.Domain;

namespace Lms.Modules.Assessment.Application;

/// <summary>Quy tắc giám sát khi thi (thuần C#, xem tests): sự kiện nào tính là vi phạm, chống đếm trùng, khi nào tự nộp.</summary>
public static class ProctorRules
{
    public const int MaxEventsPerAttempt = 300;
    public const int MaxSnapshotsPerAttempt = 150;
    public const int MaxSnapshotBytes = 200 * 1024;
    /// <summary>Chuyển tab thường bắn cả "ẩn tab" lẫn "mất focus": hai sự kiện rời trong khoảng này chỉ tính một lần.</summary>
    public static readonly TimeSpan LeaveDedupWindow = TimeSpan.FromSeconds(3);
    public const int SnapshotIntervalSeconds = 60;

    public static bool IsLeave(ProctorEventType t) => t is ProctorEventType.TabHidden or ProctorEventType.WindowBlur;

    /// <summary>Rời tab/cửa sổ và thoát toàn màn hình (khi đề yêu cầu toàn màn hình) là vi phạm; sao chép/chuột phải/từ chối camera chỉ ghi nhận.</summary>
    public static bool IsViolationType(ProctorEventType t, bool requireFullscreen) =>
        IsLeave(t) || (t == ProctorEventType.FullscreenExit && requireFullscreen);

    /// <summary>Có tính sự kiện này không: đúng loại và không trùng với lần rời vừa ghi trước đó.</summary>
    public static bool Counts(ProctorEventType type, bool requireFullscreen, DateTime at, DateTime? lastCountedLeaveAt)
    {
        if (!IsViolationType(type, requireFullscreen)) return false;
        if (IsLeave(type) && lastCountedLeaveAt is { } last && at - last < LeaveDedupWindow) return false;
        return true;
    }

    public static bool ShouldAutoSubmit(int violations, int maxViolations) => maxViolations > 0 && violations >= maxViolations;

    public static string Label(ProctorEventType t) => t switch
    {
        ProctorEventType.TabHidden => "Chuyển sang tab/ứng dụng khác",
        ProctorEventType.WindowBlur => "Rời khỏi cửa sổ bài thi",
        ProctorEventType.FullscreenExit => "Thoát chế độ toàn màn hình",
        ProctorEventType.CopyPaste => "Sao chép / cắt / dán",
        ProctorEventType.ContextMenu => "Bấm chuột phải",
        _ => "Từ chối / mất camera",
    };
}
