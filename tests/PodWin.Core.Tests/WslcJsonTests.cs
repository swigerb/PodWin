using System.Text.Json;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class WslcJsonTests
{
    [Fact]
    public void DiscoveryAcceptsAnExplicitEmptySessionArray()
    {
        var result = WslcJson.ParseEnvironment(
            """{"Client":{"Version":"3.0.4.0"},"Server":{"SessionManagerVersion":"3.0.4","Sessions":[]}}""");
        Assert.Empty(result.Sessions);
        Assert.True(result.MeetsBaseline);
    }

    [Fact]
    public void DiscoveryPreservesExactSessionIdentityAndIgnoresAdditionalFields()
    {
        var result = WslcJson.ParseEnvironment(
            """{"Client":{"Version":"3.0.3","Extra":true},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":17,"Name":"Dev Session","CreatorPid":123}]}}""");
        Assert.Equal(new RuntimeSession(17, "Dev Session"), Assert.Single(result.Sessions));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3"}}""")]
    [InlineData("""{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":null}}""")]
    [InlineData("""{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":-1,"Name":"bad"}]}}""")]
    [InlineData("""{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":1,"Name":"same"},{"ID":2,"Name":"same"}]}}""")]
    public void MalformedDiscoveryIsNeverAnEmptySuccess(string json) =>
        Assert.Throws<FormatException>(() => WslcJson.ParseEnvironment(json));

    [Theory]
    [InlineData("2.9.3", false)]
    [InlineData("unknown", false)]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.4.0", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.0", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.0.6", true)]
    [InlineData("3.1.0", true)]
    [InlineData("3.1.0.0", true)]
    [InlineData("4.0.0", true)]
    public void RuntimeBaselineIsExplicit(string version, bool expected) =>
        Assert.Equal(expected, new RuntimeEnvironment(version, "3", []).MeetsBaseline);

    [Fact]
    public void ContainersUseNdjsonAndPreserveDisplayStrings()
    {
        var output = """
            {"ID":"abc","Names":"web","Image":"nginx:latest","State":"running","Status":"Up 2 minutes","Ports":"8080:80","Future":true}
            {"ID":"def","Names":"db","Image":"postgres:17","State":"exited","Status":"Exited (0)","Ports":""}
            """;
        var rows = WslcJson.ParseContainers(output);
        Assert.Equal(2, rows.Count);
        Assert.Equal("8080:80", rows[0].Ports);
        Assert.Equal("exited", rows[1].State);
    }

    [Fact]
    public void BlankInventoryIsAValidEmptyResult()
    {
        Assert.Empty(WslcJson.ParseContainers("\r\n  \n"));
        Assert.Empty(WslcJson.ParseImages(""));
    }

    [Fact]
    public void JsonArrayIsNotAcceptedAsNdjson() =>
        Assert.Throws<FormatException>(() => WslcJson.ParseContainers("[]"));

    [Fact]
    public void DiagnosticTextIsNotSilentlySkipped() =>
        Assert.ThrowsAny<JsonException>(() => WslcJson.ParseContainers("Warning: unavailable"));

    [Fact]
    public void IncompleteRowsAreNotSilentlyDefaulted() =>
        Assert.Throws<FormatException>(() => WslcJson.ParseContainers("""{"ID":"abc","Names":"web"}"""));

    [Fact]
    public void ImagesPreserveNoneTagsAndHumanReadableSize()
    {
        var row = Assert.Single(WslcJson.ParseImages(
            """{"ID":"sha256:abc","Repository":"<none>","Tag":"<none>","Size":"24.5 MB","UniqueSize":"N/A"}"""));
        Assert.Equal("<none>", row.Tag);
        Assert.Equal("24.5 MB", row.Size);
        Assert.Null(row.CreatedAt);
    }

    [Fact]
    public void OptionalImageCreatedTimestampAcceptsKnownAliasesAndIgnoresMissingOrInvalidValues()
    {
        var rows = WslcJson.ParseImages("""
            {"ID":"one","Repository":"example/one","Tag":"latest","Size":"1 MB","CreatedAt":"2026-01-02T03:04:05+02:00"}
            {"ID":"two","Repository":"example/two","Tag":"latest","Size":"2 MB","Created":"2025-01-02T03:04:05Z"}
            {"ID":"three","Repository":"example/three","Tag":"latest","Size":"3 MB","CreatedAt":"not a timestamp"}
            {"ID":"four","Repository":"example/four","Tag":"latest","Size":"4 MB"}
            """);

        Assert.Equal(new DateTimeOffset(2026, 1, 2, 1, 4, 5, TimeSpan.Zero), rows[0].CreatedAt);
        Assert.Equal(new DateTimeOffset(2025, 1, 2, 3, 4, 5, TimeSpan.Zero), rows[1].CreatedAt);
        Assert.Null(rows[2].CreatedAt);
        Assert.Null(rows[3].CreatedAt);
    }
}
