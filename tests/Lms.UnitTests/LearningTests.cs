using System.IO.Compression;
using Lms.Modules.Learning.Application;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Learning.Packages;

namespace Lms.UnitTests;

public class ProgressCalculatorTests
{
    private static readonly LessonRef L1 = new(Guid.NewGuid(), true), L2 = new(Guid.NewGuid(), true), Opt = new(Guid.NewGuid(), false);

    [Fact]
    public void Percent_CountsOnlyRequiredLessons()
    {
        Assert.Equal(50, ProgressCalculator.Percent([L1, L2, Opt], new HashSet<Guid> { L1.Id, Opt.Id }));
    }

    [Fact]
    public void Complete_WhenAllRequiredDone_EvenIfOptionalNot()
    {
        Assert.True(ProgressCalculator.IsCourseComplete([L1, L2, Opt], new HashSet<Guid> { L1.Id, L2.Id }));
        Assert.False(ProgressCalculator.IsCourseComplete([L1, L2, Opt], new HashSet<Guid> { L1.Id }));
    }

    [Fact]
    public void Complete_CourseWithOnlyOptionalLessons_NeedsAll()
    {
        var o1 = new LessonRef(Guid.NewGuid(), false);
        Assert.False(ProgressCalculator.IsCourseComplete([Opt, o1], new HashSet<Guid> { Opt.Id }));
        Assert.True(ProgressCalculator.IsCourseComplete([Opt, o1], new HashSet<Guid> { Opt.Id, o1.Id }));
        Assert.False(ProgressCalculator.IsCourseComplete([], new HashSet<Guid>()));
    }

    [Fact]
    public void Sequential_LocksLessonUntilPreviousRequiredDone()
    {
        var ordered = new List<LessonRef> { L1, Opt, L2 };
        Assert.True(ProgressCalculator.IsUnlocked(ordered, new HashSet<Guid>(), L1.Id, true));
        Assert.True(ProgressCalculator.IsUnlocked(ordered, new HashSet<Guid> { L1.Id }, L2.Id, true)); // bài tự chọn không chặn
        Assert.False(ProgressCalculator.IsUnlocked(ordered, new HashSet<Guid>(), L2.Id, true));
        Assert.True(ProgressCalculator.IsUnlocked(ordered, new HashSet<Guid>(), L2.Id, false));
    }

    [Fact]
    public void Video_MaxPosition_CannotJumpAhead()
    {
        // Đang ở 60s, sau 15s báo vị trí 500s (tua) → chỉ được tính tối đa 60 + 15 + 15 (dung sai)
        Assert.Equal(90, ProgressCalculator.AdvanceMaxPosition(60, 500, 15));
        Assert.Equal(70, ProgressCalculator.AdvanceMaxPosition(60, 70, 15));
        Assert.Equal(60, ProgressCalculator.AdvanceMaxPosition(60, 10, 15)); // tua lại không giảm
        Assert.Equal(50, ProgressCalculator.VideoPercent(60, 120));
    }
}

public class PackageManifestTests
{
    [Fact]
    public void Scorm12_ReadsLaunchFromDefaultOrganization()
    {
        const string xml = """
            <manifest identifier="m" xmlns="http://www.imsproject.org/xsd/imscp_rootv1p1p2" xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_rootv1p2">
              <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>
              <organizations default="org1"><organization identifier="org1"><title>An toàn lao động</title>
                <item identifier="i1" identifierref="r1"><title>Bài 1</title></item></organization></organizations>
              <resources><resource identifier="r1" type="webcontent" adlcp:scormtype="sco" href="index_lms.html"/></resources>
            </manifest>
            """;
        var m = PackageManifestParser.ParseScorm(xml);
        Assert.Equal(PackageStandard.Scorm12, m.Standard);
        Assert.Equal("index_lms.html", m.LaunchPath);
        Assert.Equal("An toàn lao động", m.Title);
    }

    [Fact]
    public void Scorm2004_HonorsXmlBaseAndParameters()
    {
        const string xml = """
            <manifest identifier="m" xmlns="http://www.imsglobal.org/xsd/imscp_v1p1">
              <metadata><schema>ADL SCORM</schema><schemaversion>2004 4th Edition</schemaversion></metadata>
              <organizations default="o"><organization identifier="o"><title>T</title><item identifier="i" identifierref="r" parameters="?lang=vi"/></organization></organizations>
              <resources xml:base="content/"><resource identifier="r" href="start.html"/></resources>
            </manifest>
            """;
        var m = PackageManifestParser.ParseScorm(xml);
        Assert.Equal(PackageStandard.Scorm2004, m.Standard);
        Assert.Equal("content/start.html?lang=vi", m.LaunchPath);
    }

    [Fact]
    public void TinCan_ReadsActivityAndLaunch()
    {
        const string xml = """
            <tincan xmlns="http://projecttincan.com/tincan.xsd"><activities>
              <activity id="https://lms.local/act/1" type="http://adlnet.gov/expapi/activities/course"><name>Khoá xAPI</name><launch lang="vi">story.html</launch></activity>
            </activities></tincan>
            """;
        var m = PackageManifestParser.ParseTinCan(xml);
        Assert.Equal(PackageStandard.Xapi, m.Standard);
        Assert.Equal("story.html", m.LaunchPath);
        Assert.Equal("https://lms.local/act/1", m.ActivityId);
    }

    [Fact]
    public void SafeZip_RejectsPathTraversal()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using var w = new StreamWriter(zip.CreateEntry("../evil.txt").Open());
            w.Write("x");
        }
        ms.Position = 0;
        using var read = new ZipArchive(ms, ZipArchiveMode.Read);
        var dir = Path.Combine(Path.GetTempPath(), "lms-test-" + Guid.NewGuid().ToString("N"));
        try { Assert.Throws<Lms.SharedKernel.Errors.ValidationException>(() => SafeZip.ExtractTo(read, dir)); }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadFromZip_FindsManifestInSubfolder()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("pkg/imsmanifest.xml").Open()))
                w.Write("""<manifest><metadata><schemaversion>1.2</schemaversion></metadata><organizations><organization identifier="o"><item identifier="i" identifierref="r"/></organization></organizations><resources><resource identifier="r" href="a.html"/></resources></manifest>""");
            using (var w = new StreamWriter(zip.CreateEntry("pkg/a.html").Open())) w.Write("<html></html>");
        }
        ms.Position = 0;
        using var read = new ZipArchive(ms, ZipArchiveMode.Read);
        var (m, prefix) = PackageManifestParser.ReadFromZip(read);
        Assert.Equal("pkg/", prefix);
        Assert.Equal("pkg/a.html", m.LaunchPath);
    }
}

public class ScormStatusTests
{
    [Theory]
    [InlineData("completed", true)]
    [InlineData("passed", true)]
    [InlineData("failed", false)]
    [InlineData("incomplete", false)]
    public void Scorm12_LessonStatus(string status, bool completed)
    {
        var o = ScormStatusInterpreter.Interpret(PackageStandard.Scorm12, new Dictionary<string, string> { ["cmi.core.lesson_status"] = status, ["cmi.core.score.raw"] = "85" });
        Assert.Equal(completed, o.Completed);
        Assert.Equal(85m, o.Score);
    }

    [Fact]
    public void Scorm2004_SuccessPassedCountsAsComplete_ScaledScore()
    {
        var o = ScormStatusInterpreter.Interpret(PackageStandard.Scorm2004, new Dictionary<string, string>
        {
            ["cmi.completion_status"] = "incomplete", ["cmi.success_status"] = "passed", ["cmi.score.scaled"] = "0.9",
        });
        Assert.True(o.Completed);
        Assert.Equal(true, o.Passed);
        Assert.Equal(90m, o.Score);
    }
}

public class PathBlockerTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(), Other = Guid.NewGuid();
    // A (bắt buộc) → B (tự chọn) → C (bắt buộc) → D (bắt buộc)
    private static readonly List<(Guid, bool)> Items = [(A, true), (B, false), (C, true), (D, true)];

    [Fact]
    public void FirstCourse_NeverBlocked() => Assert.Null(ProgressCalculator.PathBlocker(Items, new HashSet<Guid>(), A));

    [Fact]
    public void Blocked_ByFirstIncompleteRequired() => Assert.Equal(A, ProgressCalculator.PathBlocker(Items, new HashSet<Guid>(), D));

    [Fact]
    public void OptionalCourse_DoesNotBlock() => Assert.Null(ProgressCalculator.PathBlocker(Items, new HashSet<Guid> { A }, C));

    [Fact]
    public void LaterCourse_BlockedByMiddleRequired() => Assert.Equal(C, ProgressCalculator.PathBlocker(Items, new HashSet<Guid> { A }, D));

    [Fact]
    public void CourseNotInPath_NotBlocked() => Assert.Null(ProgressCalculator.PathBlocker(Items, new HashSet<Guid>(), Other));
}
