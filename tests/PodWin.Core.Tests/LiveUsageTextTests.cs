using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The words of live usage, session events and the log filters (#342) in every language. The wording is checked where a
// reviewer found it wrong: an interval that is not exact, a confirmation that names the wrong dialog, and quotation
// marks and apostrophes that are not the ones of their language.
public sealed class LiveUsageTextTests
{
    // Every key of these families was added for #342.
    private static readonly string[] ownFamilies =
    [
        "ResourceUsageLive", "ResourceUsageChart", "ContainerResourceUsageLive", "ContainerResourceUsageInterval",
        "SessionEventsPause", "SessionEventsResume", "ContainerLogsFilter", "ContainerLogsStream",
        "ContainerLogsCopyFiltered", "ContainerLogsSaveFiltered"
    ];

    private static Dictionary<string, string> Resources(string language) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!,
                StringComparer.Ordinal);

    private static IEnumerable<KeyValuePair<string, string>> Own(Dictionary<string, string> resources) =>
        resources.Where(pair => ownFamilies.Any(family => pair.Key.StartsWith(family, StringComparison.Ordinal)));

    // The next reading starts one interval after the previous one ended, so the time between two readings is the interval
    // plus the time of a reading. The words say "about" wherever they name the interval.
    [Theory]
    [InlineData("en-US", "about every", "about every 2 or 5 seconds")]
    [InlineData("de-DE", "etwa alle", "etwa alle 2 oder 5 Sekunden")]
    [InlineData("es-ES", "aproximadamente cada", "aproximadamente cada 2 o 5 segundos")]
    [InlineData("fr-FR", "environ toutes les", "environ toutes les 2 ou 5 secondes")]
    [InlineData("ja-JP", "約", "約2秒または5秒ごと")]
    public void TheIntervalIsSaidAsApproximateEverywhereItIsNamed(string language, string about, string aboutNotes)
    {
        var resources = Resources(language);

        foreach (var key in new[]
                 {
                     "ResourceUsageLiveIntervalOption", "ResourceUsageLiveConsentExplanation", "ResourceUsageLiveStarted",
                     "ResourceUsageLiveResumed"
                 })
            Assert.Contains(about, resources[key], StringComparison.OrdinalIgnoreCase);
        Assert.Contains(aboutNotes, resources["AboutNotesQualifiedBody.Text"], StringComparison.Ordinal);
    }

    // The confirmation is a dialog of its own, so "this dialog" would mean the confirmation. It means the Resource usage
    // dialog, which the person turned live usage on in, and every language names it by its title.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void TheConfirmationNamesTheResourceUsageDialogItsStopRuleIsAbout(string language)
    {
        var resources = Resources(language);

        Assert.Contains(resources["ContainerResourceUsageDialog.Title"], resources["ResourceUsageLiveConsentExplanation"],
            StringComparison.Ordinal);
        if (language == "en-US")
            Assert.DoesNotContain("this dialog", resources["ResourceUsageLiveConsentExplanation"], StringComparison.Ordinal);
    }

    // French has one apostrophe, which is the typographic one. A text that mixes it with the typewriter one reads as two hands.
    [Fact]
    public void FrenchTextsOfThisFeatureUseOnlyTheTypographicApostrophe()
    {
        var own = Own(Resources("fr-FR")).ToArray();

        Assert.True(own.Length > 40, $"Only {own.Length} French texts of the feature were found.");
        Assert.Equal([], own.Where(pair => pair.Value.Contains('\'')).Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Contains(own, pair => pair.Value.Contains('\u2019'));
    }

    // The Spanish texts of the file quote with « » (see the confirmation to load an image), not with typewriter quotes.
    [Fact]
    public void SpanishTextsOfThisFeatureQuoteWithGuillemetsAndNotTypewriterQuotes()
    {
        var resources = Resources("es-ES");

        Assert.Equal([], Own(resources).Where(pair => pair.Value.Contains('"') || pair.Value.Contains('\''))
            .Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Contains("«{0}»", resources["ResourceUsageLiveConsentTitle"], StringComparison.Ordinal);
        Assert.Contains("«{0}»", resources["ImageLoadConfirmMessage"], StringComparison.Ordinal);
    }
}
