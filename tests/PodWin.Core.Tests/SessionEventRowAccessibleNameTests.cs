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
    public void DistinctNamedResourcesKeepTheirFullDisplayedNames()
    {
        var a = SessionEventsViewModel.RowAccessibleName(
            row with { ResourceType = "volume", Identifier = "project-data-a" }, LocalizationTests.English);
        var b = SessionEventsViewModel.RowAccessibleName(
            row with { ResourceType = "volume", Identifier = "project-data-b" }, LocalizationTests.English);

        Assert.Equal("07:14:11, volume create, project-data-a", a);
        Assert.Equal("07:14:11, volume create, project-data-b", b);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void RegistryReferencesAreReadWhole()
    {
        var name = SessionEventsViewModel.RowAccessibleName(
            row with { ResourceType = "image", Action = "pull", Identifier = "mcr.microsoft.com/dotnet/runtime:8.0" },
            LocalizationTests.English);

        Assert.Equal("07:14:11, image pull, mcr.microsoft.com/dotnet/runtime:8.0", name);
    }

    [Fact]
    public void JapaneseNameUsesTheIdeographicSeparators()
    {
        var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", "ja-JP", "Resources.resw");
        var template = (string)XDocument.Load(path).Root!.Elements("data")
            .Single(element => (string)element.Attribute("name")! == "SessionEventsRowAccessibleName")
            .Element("value")!;
        var strings = new ResourceStrings(key => key == "SessionEventsRowAccessibleName" ? template : "");

        var name = SessionEventsViewModel.RowAccessibleName(row, strings);

        Assert.Equal("07:14:11\u3001container create\u3001d465dffe275a", name);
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
