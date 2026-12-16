using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionEventRowAccessibleNameTests
{
    private static readonly SessionEventRow row = new(
        "07:14:11.597", "2026-12-16T12:14:11.597Z", "container", "create",
        "d465dffe275a8b1c9e0f3a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f");

    [Fact]
    public void NameIsShortAndNeverTheRecordText()
    {
        var name = SessionEventsViewModel.RowAccessibleName(row, LocalizationTests.English);

        Assert.Equal("07:14:11, container create, d465dffe275a", name);
        Assert.NotEqual(row.ToString(), name);
        Assert.DoesNotContain("SessionEventRow", name, StringComparison.Ordinal);
        Assert.DoesNotContain(row.UtcTimestamp, name, StringComparison.Ordinal);
        Assert.DoesNotContain(row.Identifier, name, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageDigestsUseTheDisplayedShortForm()
    {
        var digest = "sha256:" + new string('a', 64);
        var name = SessionEventsViewModel.RowAccessibleName(
            row with { ResourceType = "image", Action = "pull", Identifier = digest }, LocalizationTests.English);

        Assert.Equal("07:14:11, image pull, " + ImageIdText.Shorten(digest), name);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void EveryCultureKeepsAllPartsAndPlaceholders(string culture)
    {
        var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", culture, "Resources.resw");
        var values = XDocument.Load(path).Root!.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        Assert.True(values.ContainsKey("SessionEventsRowAccessibleName"), culture);
        var strings = new ResourceStrings(key => values.TryGetValue(key, out var value) ? value : "");

        var name = SessionEventsViewModel.RowAccessibleName(row, strings);

        Assert.Contains("07:14:11", name, StringComparison.Ordinal);
        Assert.Contains("container", name, StringComparison.Ordinal);
        Assert.Contains("create", name, StringComparison.Ordinal);
        Assert.Contains("d465dffe275a", name, StringComparison.Ordinal);
        Assert.DoesNotContain("{", name, StringComparison.Ordinal);
        Assert.NotEqual(row.ToString(), name);
    }
}
