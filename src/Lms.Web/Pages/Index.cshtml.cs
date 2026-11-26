using Lms.Modules.Engagement.Application;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Training.Application;
using Lms.Modules.Training.Domain;
using Lms.Web.Infrastructure;

namespace Lms.Web.Pages;

public sealed class IndexModel(LearnerService learner, GamificationService game, SessionService sessions) : LmsPageModel
{
    public string FirstName { get; private set; } = "";
    public List<MyCourseItem> Todo { get; private set; } = [];
    public int InProgress { get; private set; }
    public int Completed { get; private set; }
    public int Overdue { get; private set; }
    public MyGamification Game { get; private set; } = new(0, null, [], 0);
    public List<MySession> Sessions { get; private set; } = [];

    public async Task OnGetAsync()
    {
        FirstName = (CurrentUser.FullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var courses = await learner.MyCoursesAsync(UserId, Ct);
        var now = DateTime.UtcNow;
        Todo = courses.Where(c => c.Status != EnrollmentStatus.Completed).Take(8).ToList();
        InProgress = courses.Count(c => c.Status == EnrollmentStatus.InProgress);
        Completed = courses.Count(c => c.Status == EnrollmentStatus.Completed);
        Overdue = courses.Count(c => c.Status != EnrollmentStatus.Completed && c.DueAt < now);
        Game = await game.MineAsync(UserId, Ct);
        Sessions = (await sessions.MySessionsAsync(UserId, Ct)).Where(s => s.Session.StartAt > now.AddHours(-2) && s.Session.Status == SessionStatus.Scheduled)
            .OrderBy(s => s.Session.StartAt).Take(4).ToList();
    }
}
