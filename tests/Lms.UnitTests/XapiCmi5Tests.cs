using System.Text.Json;
using Lms.Modules.Learning.Packages;

namespace Lms.UnitTests;

public class XapiIndexTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Theory]
    [InlineData("""{"mbox":"mailto:An@Demo.vn"}""", "mbox:mailto:an@demo.vn")]
    [InlineData("""{"mbox_sha1sum":"ABC"}""", "sha1:abc")]
    [InlineData("""{"openid":"https://id.example/an"}""", "openid:https://id.example/an")]
    [InlineData("""{"account":{"homePage":"https://lms.vn/","name":"42"}}""", "account:https://lms.vn|42")]
    [InlineData("""{"name":"Chỉ có tên"}""", null)]
    public void AgentKey_UsesInverseFunctionalIdentifier(string json, string? expected) => Assert.Equal(expected, XapiIndex.AgentKey(J(json)));

    [Fact]
    public void Related_CollectsObjectContextSubStatementAndAgents()
    {
        var s = J("""
            {"actor":{"mbox":"mailto:a@x.vn"},"verb":{"id":"v"},
             "object":{"objectType":"SubStatement","actor":{"mbox":"mailto:b@x.vn"},"verb":{"id":"v"},"object":{"id":"https://act/inner"}},
             "context":{"instructor":{"mbox":"mailto:gv@x.vn"},"team":{"objectType":"Group","member":[{"mbox":"mailto:c@x.vn"}]},
                        "contextActivities":{"parent":[{"id":"https://act/parent"}],"grouping":{"id":"https://act/course"}}},
             "authority":{"account":{"homePage":"https://lms","name":"lrs"}}}
            """);
        var (actor, acts, agents) = XapiIndex.Related(s);
        Assert.Equal("mbox:mailto:a@x.vn", actor);
        Assert.Equal(new[] { "https://act/inner", "https://act/parent", "https://act/course" }.OrderBy(x => x), acts.OrderBy(x => x));
        Assert.Contains("mbox:mailto:b@x.vn", agents);
        Assert.Contains("mbox:mailto:gv@x.vn", agents);
        Assert.Contains("mbox:mailto:c@x.vn", agents);
        Assert.Contains("account:https://lms|lrs", agents);
        Assert.Contains(XapiIndex.Needle("https://act/parent"), XapiIndex.Pack(acts));
        Assert.DoesNotContain(XapiIndex.Needle("https://act/par"), XapiIndex.Pack(acts));   // không khớp một phần
    }
}

public class XapiFormatTests
{
    private const string Statement = """
        {"id":"1","actor":{"objectType":"Agent","name":"An","mbox":"mailto:a@x.vn"},"verb":{"id":"v","display":{"en-US":"completed","vi":"hoàn thành"}},
         "object":{"objectType":"Activity","id":"https://act/1","definition":{"name":{"en-US":"Lesson","vi":"Bài học"}}},
         "context":{"contextActivities":{"parent":[{"id":"https://act/p","definition":{"name":{"en":"P"}}}]}}}
        """;

    [Fact]
    public void Ids_KeepsOnlyIdentifiers()
    {
        using var d = JsonDocument.Parse(XapiFormat.Apply(Statement, "ids", []));
        var r = d.RootElement;
        Assert.False(r.GetProperty("actor").TryGetProperty("name", out _));
        Assert.Equal("mailto:a@x.vn", r.GetProperty("actor").GetProperty("mbox").GetString());
        Assert.False(r.GetProperty("verb").TryGetProperty("display", out _));
        Assert.False(r.GetProperty("object").TryGetProperty("definition", out _));
        Assert.False(r.GetProperty("context").GetProperty("contextActivities").GetProperty("parent")[0].TryGetProperty("definition", out _));
    }

    [Fact]
    public void Canonical_KeepsOneLanguage_ByAcceptLanguage()
    {
        using var vi = JsonDocument.Parse(XapiFormat.Apply(Statement, "canonical", ["vi-VN"]));
        var display = vi.RootElement.GetProperty("verb").GetProperty("display");
        Assert.Equal("hoàn thành", display.GetProperty("vi").GetString());
        Assert.Single(display.EnumerateObject());
        using var en = JsonDocument.Parse(XapiFormat.Apply(Statement, "canonical", []));
        Assert.Equal("Lesson", en.RootElement.GetProperty("object").GetProperty("definition").GetProperty("name").GetProperty("en-US").GetString());
        Assert.Equal(Statement, XapiFormat.Apply(Statement, "exact", []));
    }
}

public class Cmi5RulesTests
{
    private const string Xml = """
        <courseStructure xmlns="https://w3id.org/xapi/profiles/cmi5/v1/CourseStructure.xsd">
          <course id="https://course/1"><title><langstring lang="vi">Khoá cmi5</langstring></title></course>
          <au id="https://course/1/au/1" moveOn="CompletedAndPassed" masteryScore="0.8" launchMethod="OwnWindow">
            <title><langstring lang="vi">Bài 1</langstring></title><url>content/index.html</url>
          </au>
        </courseStructure>
        """;

    [Fact]
    public void Parse_ReadsFirstAu()
    {
        var au = Cmi5Rules.Parse(Xml);
        Assert.Equal("https://course/1/au/1", au.Id);
        Assert.Equal("content/index.html", au.Url);
        Assert.Equal("Bài 1", au.Title);
        Assert.Equal("CompletedAndPassed", au.MoveOn);
        Assert.Equal(0.8m, au.MasteryScore);
        var m = PackageManifestParser.ParseCmi5(Xml);
        Assert.Equal(Lms.Modules.Learning.Domain.PackageStandard.Cmi5, m.Standard);
    }

    [Theory]
    [InlineData("<courseStructure><au id='a'><url>https://khac.vn/au</url></au></courseStructure>")]   // AU ở máy chủ ngoài
    [InlineData("<courseStructure><au id='a' moveOn='Sai'><url>a.html</url></au></courseStructure>")]
    [InlineData("<courseStructure><course id='c'/></courseStructure>")]
    public void Parse_Rejects(string xml) => Assert.Throws<Lms.SharedKernel.Errors.ValidationException>(() => Cmi5Rules.Parse(xml));

    [Fact]
    public void DefaultMoveOn_IsNotApplicable() =>
        Assert.Equal("NotApplicable", Cmi5Rules.Parse("<courseStructure><au id='a'><url>a.html</url></au></courseStructure>").MoveOn);

    [Theory]
    [InlineData("Passed", false, true, true)]
    [InlineData("Passed", true, false, false)]
    [InlineData("Completed", true, false, true)]
    [InlineData("CompletedAndPassed", true, false, false)]
    [InlineData("CompletedAndPassed", true, true, true)]
    [InlineData("CompletedOrPassed", false, true, true)]
    [InlineData("NotApplicable", false, false, true)]
    public void IsSatisfied_FollowsMoveOn(string moveOn, bool completed, bool passed, bool expected) =>
        Assert.Equal(expected, Cmi5Rules.IsSatisfied(moveOn, completed, passed));

    private const string MultiXml = """
        <courseStructure xmlns="https://w3id.org/xapi/profiles/cmi5/v1/CourseStructure.xsd">
          <course id="https://c/2"><title><langstring>An toàn lao động</langstring></title></course>
          <au id="https://c/2/au/intro"><title><langstring>Giới thiệu</langstring></title><url>intro/index.html</url></au>
          <block id="https://c/2/b/1"><title><langstring>Phần 1</langstring></title>
            <au id="https://c/2/au/1" moveOn="Passed" masteryScore="0.7"><title><langstring>Bài kiểm tra</langstring></title><url>p1/quiz.html</url></au>
            <block id="https://c/2/b/1a"><title><langstring>Phần 1A</langstring></title>
              <au id="https://c/2/au/2"><url>p1a/index.html</url></au>
            </block>
          </block>
        </courseStructure>
        """;

    [Fact]
    public void ParseAll_ReadsEveryAu_InOrder_WithBlockTitle()
    {
        var all = Cmi5Rules.ParseAll(MultiXml);
        Assert.Equal(["https://c/2/au/intro", "https://c/2/au/1", "https://c/2/au/2"], all.Select(a => a.Id));
        Assert.Null(all[0].Block);
        Assert.Equal("Phần 1", all[1].Block);
        Assert.Equal("Phần 1A", all[2].Block);                    // block gần nhất
        Assert.Equal("An toàn lao động", Cmi5Rules.CourseTitle(MultiXml));
        var units = PackageManifestParser.ParseCmi5All(MultiXml);
        Assert.Equal(["Giới thiệu", "Phần 1 — Bài kiểm tra", "Phần 1A"], units.Select(u => u.Title));
        Assert.Equal("Passed", units[1].MoveOn);
        Assert.Equal("p1/quiz.html", units[1].LaunchPath);
    }

    [Fact]
    public void ParseAll_RejectsDuplicateAuId() =>
        Assert.Throws<Lms.SharedKernel.Errors.ValidationException>(() =>
            Cmi5Rules.ParseAll("<courseStructure><au id='a'><url>a.html</url></au><au id='a'><url>b.html</url></au></courseStructure>"));

    [Theory]
    [InlineData("Gói", "AU", 0, 1, "Gói")]
    [InlineData("Gói", "Bài 1", 0, 2, "Gói — Bài 1")]
    [InlineData("Gói", null, 1, 2, "Gói — AU 2")]
    public void UnitTitle_NamesEachAu(string baseTitle, string? unit, int index, int count, string expected) =>
        Assert.Equal(expected, PackageManifestParser.UnitTitle(baseTitle, unit, index, count));

    [Fact]
    public void PackageGroupTitle_StripsAuSuffix()
    {
        Assert.Equal("Gói", Lms.Modules.Learning.Application.CourseAdminService.PackageGroupTitle(new() { Title = "Gói — Phần 1 — Bài", UnitTitle = "Phần 1 — Bài" }));
        Assert.Equal("Gói lẻ", Lms.Modules.Learning.Application.CourseAdminService.PackageGroupTitle(new() { Title = "Gói lẻ" }));
    }
}
