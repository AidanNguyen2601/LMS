using Lms.Infrastructure.Qr;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Security;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages.Admin.Sessions;

/// <summary>Màn hình chiếu cho giảng viên: mã QR điểm danh đổi mỗi phút (tự tải lại), học viên quét bằng điện thoại.</summary>
[HasPermission(Permissions.SessionsManage)]
public sealed class CheckInModel(SessionService sessions, IAppUrls urls) : LmsPageModel
{
    public VirtualSession Session { get; private set; } = null!;
    public string QrSvg { get; private set; } = "";
    public string Code { get; private set; } = "";
    public int Present { get; private set; }
    public int Confirmed { get; private set; }

    public async Task OnGetAsync(Guid id)
    {
        Session = await sessions.GetAsync(id, Ct);
        Code = await sessions.CurrentCheckInCodeAsync(id, Ct);
        QrSvg = QrCodes.Svg(urls.Absolute($"/Learn/CheckIn?s={id}&c={Code}"), 360);
        var rows = await sessions.AttendeesAsync(id, Ct);
        Confirmed = rows.Count(r => r.Status == AttendeeStatus.Confirmed);
        Present = rows.Count(r => r.Status == AttendeeStatus.Confirmed && r.Attended);
    }
}
