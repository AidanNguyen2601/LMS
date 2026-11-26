using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Application;
using Lms.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Lms.Web.Pages.Learn;

public sealed class MyLearningModel(LearnerService learner, CertificateService certificates) : LmsPageModel
{
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "courses";
    public List<MyCourseItem> Courses { get; private set; } = [];
    public List<MyPathItem> Paths { get; private set; } = [];
    public List<TranscriptItem> Transcript { get; private set; } = [];
    public List<Certificate> Certificates { get; private set; } = [];

    public async Task OnGetAsync()
    {
        if (Tab is not ("courses" or "paths" or "transcript" or "certificates")) Tab = "courses";
        Courses = await learner.MyCoursesAsync(UserId, Ct);
        Paths = await learner.MyPathsAsync(UserId, Ct);
        Transcript = await learner.TranscriptAsync(UserId, Ct);
        Certificates = await certificates.MyCertificatesAsync(UserId, Ct);
    }
}
