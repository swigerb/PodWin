using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>Texts and numbers that stayed English in a translated window: starters, switches and the usage table.</summary>
public sealed class TranslatedCatalogAndUsageTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static TheoryData<string> Locales => [.. locales];

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!, StringComparer.Ordinal);

    private static ResourceStrings Strings(string locale)
    {
        var values = Resources(locale);
        return new ResourceStrings(key => values.TryGetValue(key, out var value) ? value : "");
    }

    private static CatalogLoadResult Shipped()
    {
        var result = SafeStartersCatalogLoader.Load(File.ReadAllBytes(
            Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets", "Catalog", "safe-starters.json")));
        Assert.True(result.IsLoaded);
        return result;
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryStarterSummaryAndVariableDescriptionIsTranslated(string locale)
    {
        var values = Resources(locale);
        var problems = new List<string>();
        void Check(string key, string english)
        {
            if (!values.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text))
                problems.Add($"{key} is missing");
            else if (locale == "en-US" ? text != english : text == english)
                problems.Add($"{key} is '{text}'");
        }
        var expected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Shipped().Catalog!.Items)
        {
            expected.Add(StarterCatalogText.SummaryKey(item.Id));
            Check(StarterCatalogText.SummaryKey(item.Id), item.Summary);
            foreach (var variable in item.RunPreset.Environment)
            {
                expected.Add(StarterCatalogText.VariableKey(item.Id, variable.Name));
                Check(StarterCatalogText.VariableKey(item.Id, variable.Name), variable.Description);
            }
        }
        Assert.Empty(problems);
        // A starter that left the catalog takes its texts with it.
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            values.Keys.Where(key => key.StartsWith("StarterSummary_", StringComparison.Ordinal) ||
                key.StartsWith("StarterVariable_", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void OnlyTheSentencesOfAStarterChange()
    {
        var english = Shipped().Catalog!;
        var german = StarterCatalogText.Localize(Shipped(), Strings("de-DE")).Catalog!;

        Assert.Equal(english.Items.Length, german.Items.Length);
        foreach (var (before, after) in english.Items.Zip(german.Items))
        {
            Assert.NotEqual(before.Summary, after.Summary);
            Assert.Equal(
                (before.Id, before.DisplayName, before.Publisher, before.PullReference, before.DefaultTag, before.LaunchKind),
                (after.Id, after.DisplayName, after.Publisher, after.PullReference, after.DefaultTag, after.LaunchKind));
            Assert.Equal<StarterPortPreset>(before.RunPreset.Ports, after.RunPreset.Ports);
            Assert.Equal<StarterMountPreset>(before.RunPreset.Mounts, after.RunPreset.Mounts);
            Assert.All(before.RunPreset.Environment.Zip(after.RunPreset.Environment), pair =>
            {
                Assert.NotEqual(pair.First.Description, pair.Second.Description);
                Assert.Equal(pair.First, pair.Second with { Description = pair.First.Description });
            });
        }
    }

    // The loader of the Windows App SDK throws for a missing name, and other lookups return an empty text.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStarterWithoutATranslationKeepsItsEnglishTextAndARefusalStaysARefusal(bool lookupThrows)
    {
        var nothing = new ResourceStrings(_ => lookupThrows
            ? throw new System.Runtime.InteropServices.COMException("NamedResource Not Found.", unchecked((int)0x80073B17))
            : "");
        var english = Shipped().Catalog!;

        var kept = StarterCatalogText.Localize(Shipped(), nothing).Catalog!;
        Assert.Equal(english.Items.Select(item => item.Summary), kept.Items.Select(item => item.Summary));
        Assert.Equal(
            english.Items.SelectMany(item => item.RunPreset.Environment),
            kept.Items.SelectMany(item => item.RunPreset.Environment));

        var refused = SafeStartersCatalogLoader.Load("{"u8.ToArray());
        Assert.Same(refused, StarterCatalogText.Localize(refused, Strings("de-DE")));
    }

    [Fact]
    public void AnyOtherFailureOfTheLoaderIsNotTakenForAMissingText()
    {
        var broken = new ResourceStrings(_ => throw new System.Runtime.InteropServices.COMException("Broken.", unchecked((int)0x80004005)));
        Assert.Throws<System.Runtime.InteropServices.COMException>(() => broken.GetString("StarterSummary_prometheus"));
    }

    [Fact]
    public void TheImagesPageGivesThePickerTheTranslatedCatalog() =>
        Assert.Contains("StarterCatalogText.Localize(await picker.LoadCatalog(cancellationToken), strings)",
            SourceTree.ReadCode(@"src\PodWin.Presentation\ImagesViewModel.cs"), StringComparison.Ordinal);

    // The names, the publishers and the references of the starters may stay English in the pseudo-locale. The sentences may not.
    [Fact]
    public void ThePseudoLocaleJourneyLooksForAPlainEnglishStarterText()
    {
        var harness = HarnessSource.ReadSource();
        Assert.Contains("if ($PseudoLocale) { Assert-StarterTextsArePseudo }", harness, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue \"StarterSummary_$($starter.id -replace '-', '_')\"", harness, StringComparison.Ordinal);
        var pseudo = new ResourceStrings(key => LocalizationTests.PseudoLocalize(LocalizationTests.English.GetString(key)));
        Assert.All(StarterCatalogText.Localize(Shipped(), pseudo).Catalog!.Items.Zip(Shipped().Catalog!.Items), pair =>
            Assert.Equal(LocalizationTests.PseudoLocalize(pair.Second.Summary), pair.First.Summary));
    }

    // Windows gives a switch its own On and Off in the language of Windows, which can differ from the language of PodWin.
    [Fact]
    public void EverySwitchHasATranslatedOnAndOffLabel()
    {
        var switches = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => XDocument.Load(path).Descendants().Where(element => element.Name.LocalName == "ToggleSwitch")
                .Select(element => (File: Path.GetFileName(path), Uid: (string?)element.Attribute(xaml + "Uid"))))
            .ToArray();
        Assert.Equal(4, switches.Length);
        Assert.All(switches, item => Assert.False(string.IsNullOrEmpty(item.Uid), $"{item.File} has a switch without x:Uid."));

        var expected = new Dictionary<string, (string On, string Off)>
        {
            ["en-US"] = ("On", "Off"), ["de-DE"] = ("Ein", "Aus"), ["es-ES"] = ("Activado", "Desactivado"),
            ["fr-FR"] = ("Activé", "Désactivé"), ["ja-JP"] = ("オン", "オフ")
        };
        foreach (var locale in locales)
        {
            var values = Resources(locale);
            Assert.All(switches, item => Assert.Equal(
                expected[locale],
                (values.GetValueOrDefault(item.Uid + ".OnContent", ""), values.GetValueOrDefault(item.Uid + ".OffContent", ""))));
        }
    }

    // CPU, memory and chart text of one reading use one format, that of the region. The copy is what the table shows.
    [Theory]
    [InlineData("en-US", "12.50%", "1.5 GiB / 2 GiB", "12.5%")]
    [InlineData("de-DE", "12,50%", "1,5 GiB / 2 GiB", "12,5%")]
    [InlineData("es-ES", "12,50%", "1,5 GiB / 2 GiB", "12,5%")]
    [InlineData("fr-FR", "12,50%", "1,5 GiB / 2 GiB", "12,5%")]
    [InlineData("ja-JP", "12.50%", "1.5 GiB / 2 GiB", "12.5%")]
    public async Task CpuMemoryChartAndCopyShareTheFormatOfTheRegion(string locale, string cpu, string memory, string chart)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
            var strings = Strings(locale);
            var target = new RuntimeSession(70, "PodWin");
            var model = new ContainerResourceUsageViewModel(strings, (_, _) =>
                Task.FromResult<IReadOnlyList<ContainerStatsSample>>(
                [
                    new() { ID = "0123456789abcdef", Name = "web", PIDs = 1, NetIO = "", BlockIO = "", MemPerc = "", CPUPerc = "12.50%", MemUsage = "1.5GiB / 2GiB" },
                    new() { ID = "fedcba9876543210", Name = "idle", PIDs = 1, NetIO = "", BlockIO = "", MemPerc = "", CPUPerc = "12,50%", MemUsage = "" }
                ]));
            model.UpdateContext(new(target, target, SessionState.Running, true));
            Assert.True(await model.ReadWithConsentAsync((_, _) => Task.FromResult(true), default));

            var notReported = strings.GetString("ResourceUsageNotReported");
            Assert.Equal((cpu, memory), (model.Rows[0].Cpu, model.Rows[0].Memory));
            // A comma is not what WSLc writes, so it is not guessed at.
            Assert.Equal((notReported, notReported), (model.Rows[1].Cpu, model.Rows[1].Memory));
            Assert.Equal(
                string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageRowName"), "web", "0123456789abcdef", cpu, memory),
                model.Rows[0].AccessibleName);
            Assert.Equal(chart, UsageChartText.Percent(12.5));
            Assert.Equal(memory.Split(" / ")[0], UsageChartText.Bytes(1.5 * 1024 * 1024 * 1024));

            Assert.Equal($"web\t0123456789ab\t{cpu}\t{memory}", model.SnapshotText().ReplaceLineEndings("\n").Split('\n')[0]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
