using System.Text.Json;
using Lms.Modules.Organization.Application.Scim;
using Xunit;

namespace Lms.UnitTests;

/// <summary>Đọc yêu cầu nhóm SCIM theo cách Entra ID và Okta gửi.</summary>
public class ScimGroupParserTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static readonly Guid A = Guid.Parse("01a24700-0000-7000-8000-00000000000a"), B = Guid.Parse("01a24700-0000-7000-8000-00000000000b");

    [Fact]
    public void Entra_AddMembers_AndRemoveByFilter()
    {
        var add = ScimGroupParser.Patch(J($$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"Add","path":"members","value":[{"value":"{{A}}"},{"value":"{{B}}"}]}]}"""));
        Assert.Equal([A, B], add.Add);
        var remove = ScimGroupParser.Patch(J($$"""{"Operations":[{"op":"Remove","path":"members[value eq \"{{A}}\"]"}]}"""));
        Assert.Equal([A], remove.Remove);
        Assert.Empty(remove.Add);
    }

    [Fact]
    public void Okta_RemoveWithValueList_ReplaceName_AndReplaceWithoutPath()
    {
        var c = ScimGroupParser.Patch(J($$$"""
            {"Operations":[
              {"op":"remove","path":"members","value":[{"value":"{{{B}}}"}]},
              {"op":"replace","path":"displayName","value":"Phòng Kinh doanh miền Nam"},
              {"op":"replace","value":{"members":[{"value":"{{{A}}}"}]}}
            ]}
            """));
        Assert.Equal([B], c.Remove);
        Assert.Equal("Phòng Kinh doanh miền Nam", c.DisplayName);
        Assert.Equal([A], c.ReplaceMembers);
    }

    [Fact]
    public void RemoveMembers_WithoutValue_ClearsAll()
    {
        var c = ScimGroupParser.Patch(J("""{"Operations":[{"op":"remove","path":"members"}]}"""));
        Assert.NotNull(c.ReplaceMembers);
        Assert.Empty(c.ReplaceMembers!);
    }

    [Theory]
    [InlineData("""{"Operations":[{"op":"add","path":"title","value":"x"}]}""")]
    [InlineData("""{"Operations":[{"op":"add","path":"members","value":[{"value":"khong-phai-guid"}]}]}""")]
    [InlineData("""{"Operations":[{"op":"add","path":"members[value eq \"01a24700-0000-7000-8000-00000000000a\"]"}]}""")]
    [InlineData("""{"khong":"co"}""")]
    public void Invalid_Patch_Throws400(string json) =>
        Assert.Equal(400, Assert.Throws<ScimException>(() => ScimGroupParser.Patch(J(json))).Status);

    [Fact]
    public void DisplayNameFilter_ParsesQuotedValue_AndRejectsOthers()
    {
        Assert.Equal("Phòng \"IT\"", ScimGroupParser.DisplayNameFrom("displayName eq \"Phòng \\\"IT\\\"\""));
        Assert.Null(ScimGroupParser.DisplayNameFrom(null));
        Assert.Throws<ScimException>(() => ScimGroupParser.DisplayNameFrom("externalId eq \"x\""));
    }
}
