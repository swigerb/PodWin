using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Egress;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A feature that ships switched off, because its check on a real PC is still open (#351), is not offered in any text
// of the release: not in What's new, the short description, the description or the feature bullets of the Store, in
// any of the five languages, nor in the English listing, nor in the release notes of this version. Nothing blocks the
// release while such a feature waits. When a feature that ships off arrives on dev, add one row to the table. Open
// shell, compacting a disk and the temporary shell get theirs with the change that adds their switch. The release
// notes of an earlier version are not read: they still name what was on then.
public sealed class SwitchedOffFeatureTextTests
{
    // Words match in any case, as a part of a word too, so a bare word must not be part of another language's word
    // for files ("archivo" holds "archiv"). A row with SameLine matches only a line that also has one of those words:
    // the trial is offered on x64, so only a line that offers it on Arm64 is wrong. Labels name the app's own text for
    // the feature, so a rename in the app can't leave a row behind.
    private sealed record Row(
        string Feature, Func<bool> IsOn, string[] Words, string[] Labels, string[]? SameLine = null);

    private static readonly Row[] rows =
    [
        new("Load archive", () => ImageLoadQualification.QualifiedSdkVersion == WslcSdk.PackageVersion,
            ["archive", "saved image", "Archiv laden", "aus einem Archiv", "gespeichertes Image", "gespeicherte Images",
                "cargar archivo", "cargar un archivo", "imagen guardada", "imágenes guardadas", "アーカイブ"],
            ["ImagesLoadOpenButton.Content"]),
        new("Local tags", () => ProductionSwitch("SupportsImageTag"),
            ["local tag", "tagging", "Lokales Tag", "Lokale Tags", "etiqueta local", "etiquetas locales",
                "étiquette locale", "étiquettes locales", "ローカル タグ", "ローカルタグ"],
            ["ImageTagDialog.Title"]),
        new("Approved destinations", () => SandboxEgressFeature.IsEnabled,
            ["allowed destinations", "approved destinations", "Zulässige Ziele", "zugelassene Ziele",
                "Destinos permitidos", "destinos aprobados", "Destinations autorisées", "destinations approuvées",
                "許可された接続先", "許可する接続先"],
            ["SandboxDestinationsHeader.Text"]),
        new("Sandbox trial on Arm64", TrialIsOnForArm64,
            ["Try an image", "sandbox trial", "Image in einer Sandbox", "Sandbox-Testlauf", "Probar una imagen",
                "prueba en espacio aislado", "Essayer une image", "essai en bac à sable", "イメージを試用", "サンドボックス試行"],
            ["HumanSandboxTrialDialog.Title"],
            SameLine: ["Arm64"]),
    ];

    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    [Fact]
    public void NoReleaseTextOffersAFeatureThatShipsOff()
    {
        var offers = Offered(rows, ReleaseTextLines());

        Assert.True(offers.Count == 0,
            "A feature that ships switched off is offered in a release text. Take the sentence out, or turn the " +
            $"feature on after its check on a real PC:\n{string.Join("\n", offers)}");
    }

    [Fact]
    public void TheScannedTextsAreEveryLanguageTheEnglishListingAndTheReleaseNotesOfThisVersion()
    {
        var sources = ReleaseTextLines().Select(entry => entry.Source).Distinct().ToArray();

        foreach (var locale in locales)
        {
            foreach (var heading in new[] { "Short description", "Description", "Feature bullets", "What's new" })
                Assert.Contains($"store-submission/{locale}.md ({heading})", sources);
        }
        foreach (var heading in new[] { "Short description", "Description", "Product features", "Keywords", "What's new" })
            Assert.Contains($"docs/distribution/store-listing.md ({heading})", sources);
        Assert.Contains($"release-notes/{ProductVersion()}.md", sources);
    }

    [Fact]
    public void EveryRowCatchesTheAppsOwnLabelInEveryLanguage()
    {
        foreach (var row in rows)
        foreach (var locale in locales)
        foreach (var key in row.Labels)
        {
            var label = Label(locale, key);
            Assert.True(Names(row, label), $"{row.Feature}: no word catches '{label}' ({locale}, {key}).");
        }
    }

    [Theory]
    [InlineData("Load archive from a file", true)]
    [InlineData("LOAD ARCHIVE", true)]
    [InlineData("Gespeicherte Images aus einem Archiv laden", true)]
    [InlineData("Cargar una imagen guardada desde un archivo", true)]
    [InlineData("Charger une archive depuis un fichier", true)]
    [InlineData("イメージをアーカイブから読み込む。", true)]
    [InlineData("Copy files in and out of a container", false)]
    [InlineData("Dateien in einen Container und wieder heraus kopieren", false)]
    [InlineData("Copiar archivos hacia un contenedor y desde él", false)]
    [InlineData("Copier des fichiers vers un conteneur et depuis un conteneur", false)]
    [InlineData("コンテナーとの間でファイルをコピー", false)]
    public void ALoadOfferIsFoundInAnyLanguageAndCopyingFilesIsNot(string line, bool offers)
    {
        var row = rows.Single(candidate => candidate.Feature == "Load archive");

        Assert.Equal(offers, Offered([row with { IsOn = () => false }], [("test", line)]).Count == 1);
        Assert.Empty(Offered([row with { IsOn = () => true }], [("test", line)]));
    }

    [Theory]
    [InlineData("Try an image in a sandbox with networking off (supported x64 PCs only)", false)]
    [InlineData("Try an image in a sandbox on x64 and Arm64 PCs", true)]
    [InlineData("Try an image in a sandbox (Arm64.)", true)]
    [InlineData("Windows 11 24H2 (build 26100) or later, on x64 or Arm64", false)]
    [InlineData("Ein Image in einer Sandbox testen (x64 und Arm64)", true)]
    [InlineData("サンドボックスでイメージを試用（Arm64）", true)]
    public void TheTrialIsWrongOnlyOnALineThatOffersItOnArm64(string line, bool offers)
    {
        var row = rows.Single(candidate => candidate.Feature == "Sandbox trial on Arm64");

        Assert.Equal(offers, Offered([row with { IsOn = () => false }], [("test", line)]).Count == 1);
        Assert.Empty(Offered([row with { IsOn = () => true }], [("test", line)]));
    }

    private static List<string> Offered(IEnumerable<Row> table, IEnumerable<(string Source, string Line)> lines)
    {
        var offers = new List<string>();
        var texts = lines.ToArray();
        foreach (var row in table.Where(row => !row.IsOn()))
        foreach (var (source, line) in texts.Where(entry => Offers(row, entry.Line)))
            offers.Add($"{row.Feature}: {source}: {line.Trim()}");
        return offers;
    }

    private static bool Names(Row row, string line) =>
        row.Words.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static bool Offers(Row row, string line) =>
        Names(row, line) &&
        (row.SameLine is null || row.SameLine.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase)));

    private static IEnumerable<(string Source, string Line)> ReleaseTextLines()
    {
        foreach (var locale in locales)
        {
            var file = $"store-submission/{locale}.md";
            foreach (var entry in Blocks(file, "##", "Short description", "Description", "Feature bullets", "What's new"))
                yield return entry;
        }

        const string listing = "docs/distribution/store-listing.md";
        foreach (var entry in Blocks(listing, "###", "Short description", "Description", "Product features", "Keywords",
                     "What's new"))
            yield return entry;

        var notes = $"release-notes/{ProductVersion()}.md";
        foreach (var line in SourceTree.Read(notes).ReplaceLineEndings("\n").Split('\n'))
            yield return (notes, line);
    }

    private static string ProductVersion()
    {
        var match = Regex.Match(SourceTree.Read("Directory.Build.props"), "<Version>(?<version>[^<]+)</Version>");
        Assert.True(match.Success, "Directory.Build.props must contain the product version.");
        return match.Groups["version"].Value;
    }

    private static IEnumerable<(string Source, string Line)> Blocks(string file, string level, params string[] headings)
    {
        var text = SourceTree.Read(file).ReplaceLineEndings("\n");
        foreach (var heading in headings)
        {
            var block = Regex.Match(text, $@"(?ms)^{level} {Regex.Escape(heading)}\n+```text\n(?<body>.*?)\n```");
            Assert.True(block.Success, $"{file} has no text block under \"{heading}\".");
            foreach (var line in block.Groups["body"].Value.Split('\n'))
                yield return ($"{file} ({heading})", line);
        }
    }

    // The value of an AppServices switch in the shipped build: its #else branch. The smoke build turns the fakes on.
    private static bool ProductionSwitch(string name)
    {
        var match = Regex.Match(SourceTree.Read(@"src\PodWin.App\AppServices.cs"),
            $@"private static bool {name} =>\s*#if PODWIN_UI_SMOKE\s*true;\s*#else\s*(?<on>true|false);\s*#endif");
        Assert.True(match.Success, $"AppServices.{name} changed shape. Point its row at the new switch.");
        return match.Groups["on"].Value == "true";
    }

    private static bool TrialIsOnForArm64() =>
        HumanSandboxTrialQualification.IsQualified(new DiscoveredHumanSandboxTrialAvailability(
            () => new RuntimeEnvironment("3.1.0", "3.1.0", []), new NativeRuntimeObservationState(),
            WslcSdk.PackageVersion, 28000, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true));

    private static string Label(string locale, string key) =>
        XDocument.Parse(SourceTree.Read($@"src\PodWin.App\Strings\{locale}\Resources.resw"))
            .Descendants("data").Single(data => data.Attribute("name")?.Value == key).Element("value")!.Value;
}
