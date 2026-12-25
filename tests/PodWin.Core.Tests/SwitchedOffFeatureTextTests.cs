using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Egress;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A feature that ships switched off, because its check on a real PC is still open (#351), is not offered in any text
// of the release: not in What's new, the short description, the description or the feature bullets of the Store, in
// any of the five languages, nor in the screenshot captions, nor in the English listing, nor in the release notes of
// this version. Nothing blocks the release while such a feature waits. When a feature that ships off arrives on dev,
// add one row to the table. The temporary shell (#352) gets its row with the change that adds its switch. The release
// notes of an earlier version are not read: they still name what was on then.
//
// A release text names no type of PC. So a feature that is proven per type of PC (Load archive, local tags, Open shell and
// compacting a disk) counts as on for it only when both x64 and Arm64 are proven with the WSLc SDK of this release: a row for
// one of them does not make a sentence about the feature true for the other.
public sealed class SwitchedOffFeatureTextTests
{
    // Words match in any case, as a part of a word too, so a bare word must not be part of another language's word
    // for files ("archivo" holds "archiv"). A row with SameLine matches only a line that also has one of those words:
    // the trial is offered on x64, so only a line that offers it on Arm64 is wrong. Labels name the app's own text for
    // the feature, so a rename in the app can't leave a row behind. A list of words can't know every wording, so the
    // sentences of ARewordedOfferIsFoundWhileItsFeatureIsOffAndALookAlikeIsNot are kept as data: when a word gets
    // lost, its sentence is no longer found and that test fails. A row with Proven is on by the rule above, from its table.
    // LimitNote is the one line that may name the feature while it is not on for every type of PC, because it says exactly where
    // it is on.
    private sealed record Row(
        string Feature, Func<bool> IsOn, string[] Words, string[] Labels, string[]? SameLine = null,
        Func<IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)>>? Proven = null, string? LimitNote = null);

    private const string whereLoadIsOn =
        "- **Load archive…** works on x64 PCs with Windows 11 build 26300 and WSL 3.1.0 or later, and nowhere else yet. There it " +
        "now also reads `.tar.gz` files and OCI archives, and shows what a file holds before you load it (#341).";

    private static readonly Row[] rows =
    [
        ProvenPerPc("Load archive", LoadHosts,
            ["archive", "saved image", "Archiv laden", "aus einem Archiv", "gespeichertes Image", "gespeicherte Images",
                "cargar archivo", "cargar un archivo", "imagen guardada", "imágenes guardadas", "アーカイブ",
                ".tar", "tar file", "tarファイル", "Archiv ", "Archiv.", "Cargue un archivo"],
            ["ImagesLoadOpenButton.Content"]) with { LimitNote = whereLoadIsOn },
        ProvenPerPc("Local tags", TagHosts,
            ["local tag", "tagging", "Lokales Tag", "Lokale Tags", "etiqueta local", "etiquetas locales",
                "étiquette locale", "étiquettes locales", "ローカル タグ", "ローカルタグ",
                "add a tag", "Tag hinzu", "una etiqueta a", "une étiquette à", "タグを追加"],
            ["ImageTagDialog.Title"]),
        new("Approved destinations", () => SandboxEgressFeature.IsEnabled,
            ["allowed destinations", "approved destinations", "Zulässige Ziele", "zugelassene Ziele",
                "Destinos permitidos", "destinos aprobados", "Destinations autorisées", "destinations approuvées",
                "許可された接続先", "許可する接続先", "npm", "PyPI"],
            ["SandboxDestinationsHeader.Text"]),
        new("Sandbox trial on Arm64", TrialIsOnForArm64,
            ["Try an image", "sandbox trial", "Image in einer Sandbox", "Sandbox-Testlauf", "Probar una imagen",
                "prueba en espacio aislado", "Essayer une image", "essai en bac à sable", "イメージを試用", "サンドボックス試行",
                "Try in sandbox", "In Sandbox testen", "Probar en espacio aislado", "Essayer en bac à sable",
                "サンドボックスで試す"],
            ["HumanSandboxTrialDialog.Title", "ImageTryInSandboxAction.Text"],
            SameLine: ["Arm64"]),
        ProvenPerPc("Open shell", ShellHosts,
            ["shell", "シェル", "Windows Terminal", "terminal in a container", "terminal in a running container",
                "Terminal im Container", "terminal en un contenedor", "terminal dans un conteneur",
                "コンテナーのターミナル"],
            ["ContainerShellAction.Text"]),
        ProvenPerPc("Compacting a disk", CompactionHosts,
            ["compact", "shrink", "kompakt", "圧縮"],
            ["EnvironmentStorageCompact.Content"]),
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
    public void TheScannedTextsAreEveryLanguageTheCaptionsTheEnglishListingAndTheReleaseNotesOfThisVersion()
    {
        var lines = ReleaseTextLines().ToArray();
        var sources = lines.Select(entry => entry.Source).Distinct().ToArray();

        foreach (var locale in locales)
        {
            foreach (var heading in new[] { "Short description", "Description", "Feature bullets", "What's new" })
                Assert.Contains($"store-submission/{locale}.md ({heading})", sources);

            var captions = $"store-submission/screenshot-captions/{locale}.txt";
            Assert.Contains(lines, entry => entry.Source == captions && entry.Line.Trim().Length > 0);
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

    // The capture tool refuses a picture that shows the app's own text for a feature that ships off, and it keeps that list by
    // hand. So a feature that the table holds off is added to the tool too, and one that goes on is taken out of it: otherwise the
    // tool takes a picture of a feature that the release does not have, or refuses a picture of one that it has. Two rows are
    // left out on purpose, because every picture shows an x64 PC, where they are on: the trial, which is wrong on one type of PC
    // only (SameLine), and a feature that is on for one kind of PC (LimitNote).
    [Fact]
    public void TheCaptureToolRefusesTheTextOfEveryFeatureThatTheTableHoldsOffForEveryPc()
    {
        var script = SourceTree.Read(@"tools\Capture-SyntheticScreenshots.ps1").ReplaceLineEndings("\n");
        var declaration = Regex.Match(script, @"\$offFeatureLabelKeys = @\((?<keys>[^)]*)\)");
        Assert.True(declaration.Success, "The capture tool has no $offFeatureLabelKeys list.");
        string[] inTheTool =
        [
            .. Regex.Matches(declaration.Groups["keys"].Value, "'([^']+)'").Select(match => match.Groups[1].Value)
        ];

        string[] inTheTable =
        [
            .. rows.Where(row => row.SameLine is null && row.LimitNote is null && !row.IsOn()).SelectMany(row => row.Labels)
        ];

        Assert.True(
            inTheTable.Order(StringComparer.Ordinal).SequenceEqual(inTheTool.Order(StringComparer.Ordinal)),
            "The labels of the features that ship off differ between the table of this class and $offFeatureLabelKeys in " +
            $@"tools\Capture-SyntheticScreenshots.ps1. Table: {string.Join(", ", inTheTable)}. Tool: {string.Join(", ", inTheTool)}.");
        Assert.Equal(["Sandbox trial on Arm64"], rows.Where(row => row.SameLine is not null).Select(row => row.Feature));
        Assert.Equal(["Load archive"], rows.Where(row => row.LimitNote is not null).Select(row => row.Feature));
    }

    // Load archive is on for one kind of PC. The notes name exactly that kind, in one line, and nothing else offers it.
    [Fact]
    public void TheNotesSayWhereLoadArchiveWorksAndOnlyInTheirOwnLine()
    {
        var row = rows.Single(candidate => candidate.Feature == "Load archive") with { IsOn = () => false };

        Assert.Equal([new QualifiedHost(RuntimeArchitecture.X64, 26300, WslcSdk.PackageVersion)], ImageLoadQualification.QualifiedHosts);
        Assert.Contains(whereLoadIsOn, SourceTree.Read("release-notes/2.0.0.md").ReplaceLineEndings("\n").Split('\n'));
        Assert.Empty(Offered([row], [("test", whereLoadIsOn)]));
        Assert.Single(Offered([row], [("test", whereLoadIsOn + " Load archives on any PC.")]));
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
    [InlineData("Copie un archivo del contenedor a su PC", false)]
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
    [InlineData("Try in sandbox works on x64 PCs", false)]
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

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void AFeatureIsOnForAReleaseTextOnlyWhenBothTypesOfPcAreProven(bool x64, bool arm64, bool expected) =>
        Assert.Equal(
            expected, IsOnForEveryArchitecture(architecture => architecture == RuntimeArchitecture.X64 ? x64 : arm64));

    [Fact]
    public void ARowProvesItsTypeOfPcOnlyWithTheSdkOfThisReleaseAndOnlyForItsOwnType()
    {
        (RuntimeArchitecture, string)[] table =
            [(RuntimeArchitecture.X64, WslcSdk.PackageVersion), (RuntimeArchitecture.Arm64, "0.0.1")];

        Assert.True(ProvesArchitecture(table, RuntimeArchitecture.X64));
        Assert.False(ProvesArchitecture(table, RuntimeArchitecture.Arm64));
        Assert.False(ProvesArchitecture(table, RuntimeArchitecture.Unknown));
    }

    [Fact]
    public void LoadTagsCompactingAndOpenShellAreOffForTheTextsUntilBothTypesOfPcAreProven()
    {
        var perPc = rows.Where(row => row.Proven is not null).ToArray();
        Assert.Equal(
            ["Compacting a disk", "Load archive", "Local tags", "Open shell"],
            perPc.Select(row => row.Feature).Order(StringComparer.Ordinal));

        var sdk = WslcSdk.PackageVersion;
        foreach (var row in perPc)
        {
            // A sentence that offers the feature is found with a table that has one type of PC, or another SDK, and not with both.
            var offer = new[] { ("test", row.Words[0]) };
            Row With((RuntimeArchitecture, string)[] table) => ProvenPerPc(row.Feature, () => table, row.Words, row.Labels);

            Assert.Single(Offered([With([])], offer));
            Assert.Single(Offered([With([(RuntimeArchitecture.X64, sdk)])], offer));
            Assert.Single(Offered([With([(RuntimeArchitecture.Arm64, sdk)])], offer));
            Assert.Single(Offered([With([(RuntimeArchitecture.X64, sdk), (RuntimeArchitecture.Arm64, "0.0.1")])], offer));
            Assert.Empty(Offered([With([(RuntimeArchitecture.X64, sdk), (RuntimeArchitecture.Arm64, sdk)])], offer));
        }
    }

    [Theory]
    [InlineData("Load archive", "Load images from a .tar file", true)]
    [InlineData("Load archive", "Import images from a tar file", true)]
    [InlineData("Load archive", "Importieren Sie ein Image aus einem tar-Archiv.", true)]
    [InlineData("Load archive", "Importieren Sie ein Archiv mit Images.", true)]
    [InlineData("Load archive", "Cargue un archivo .tar…", true)]
    [InlineData("Load archive", "Cargue un archivo de imagen desde su PC.", true)]
    [InlineData("Load archive", "Chargez une image depuis un fichier .tar.", true)]
    [InlineData("Load archive", "tarファイルからイメージを読み込めます。", true)]
    [InlineData("Load archive", "Kopieren Sie eine Datei aus dem Container.", false)]
    [InlineData("Local tags", "Add a tag to an image", true)]
    [InlineData("Local tags", "Fügen Sie einem Image ein Tag hinzu.", true)]
    [InlineData("Local tags", "Añada una etiqueta a una imagen.", true)]
    [InlineData("Local tags", "Ajoutez une étiquette à une image", true)]
    [InlineData("Local tags", "イメージにタグを追加", true)]
    [InlineData("Local tags", "Choose a tag when you pull an image", false)]
    [InlineData("Local tags", "Geben Sie beim Abrufen den Tag an.", false)]
    [InlineData("Approved destinations", "packages from npm, PyPI and NuGet", true)]
    [InlineData("Approved destinations", "Let a sandbox install from npm", true)]
    [InlineData("Approved destinations", "Let a sandbox download from PyPI", true)]
    [InlineData("Approved destinations", "Eine Sandbox kann Pakete von npm, PyPI und NuGet laden.", true)]
    [InlineData("Approved destinations", "Un espacio aislado puede descargar paquetes de npm, PyPI y NuGet.", true)]
    [InlineData("Approved destinations", "Un bac à sable peut télécharger des paquets depuis npm, PyPI et NuGet.", true)]
    [InlineData("Approved destinations", "サンドボックスからnpm、PyPI、NuGetのパッケージを取得できます。", true)]
    [InlineData("Approved destinations", "Run Node.js and Python images", false)]
    [InlineData("Sandbox trial on Arm64", "Try in sandbox now also works on Arm64 PCs.", true)]
    [InlineData("Sandbox trial on Arm64", "In Sandbox testen funktioniert jetzt auch auf Arm64-PCs.", true)]
    [InlineData("Sandbox trial on Arm64", "Probar en espacio aislado ahora también funciona en los PC Arm64.", true)]
    [InlineData("Sandbox trial on Arm64", "Essayer en bac à sable fonctionne désormais aussi sur les PC Arm64.", true)]
    [InlineData("Sandbox trial on Arm64", "サンドボックスで試すは、Arm64のPCでも使えます。", true)]
    [InlineData("Compacting a disk", "Compact the disk of your session to get space back", true)]
    [InlineData("Compacting a disk", "Shrink the disk of a sandbox", true)]
    [InlineData("Compacting a disk", "See how much disk space your sessions and sandboxes use", false)]
    [InlineData("Open shell", "Open a shell in a running container.", true)]
    [InlineData("Open shell", "Open a terminal in a container.", true)]
    [InlineData("Open shell", "Open a terminal in a running container.", true)]
    [InlineData("Open shell", "Open Windows Terminal from a container.", true)]
    [InlineData("Open shell", "Öffnen Sie eine Shell in einem laufenden Container.", true)]
    [InlineData("Open shell", "Öffnen Sie ein Terminal im Container.", true)]
    [InlineData("Open shell", "Abra una shell en un contenedor en ejecución.", true)]
    [InlineData("Open shell", "Abra un terminal en un contenedor en ejecución.", true)]
    [InlineData("Open shell", "Ouvrez un shell dans un conteneur en cours d’exécution.", true)]
    [InlineData("Open shell", "Ouvrez un terminal dans un conteneur en cours d’exécution.", true)]
    [InlineData("Open shell", "実行中のコンテナーでシェルを開けます。", true)]
    [InlineData("Open shell", "実行中のコンテナーのターミナルを開けます。", true)]
    [InlineData("Open shell", "Run \"wsl --update\" in a terminal.", false)]
    [InlineData("Open shell", "ターミナルで「wsl --update」を実行してください。", false)]
    public void ARewordedOfferIsFoundWhileItsFeatureIsOffAndALookAlikeIsNot(string feature, string line, bool offers)
    {
        var row = rows.Single(candidate => candidate.Feature == feature);

        Assert.Equal(offers, Offered([row with { IsOn = () => false }], [("test", line)]).Count == 1);
        Assert.Empty(Offered([row with { IsOn = () => true }], [("test", line)]));
    }

    private static List<string> Offered(IEnumerable<Row> table, IEnumerable<(string Source, string Line)> lines)
    {
        var offers = new List<string>();
        var texts = lines.ToArray();
        foreach (var row in table.Where(row => !row.IsOn()))
        foreach (var (source, line) in texts.Where(entry => entry.Line.Trim() != row.LimitNote && Offers(row, entry.Line)))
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

        foreach (var locale in locales)
        {
            var captions = $"store-submission/screenshot-captions/{locale}.txt";
            foreach (var line in SourceTree.Read(captions).ReplaceLineEndings("\n").Split('\n'))
                yield return (captions, line);
        }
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

    private static bool TrialIsOnForArm64() =>
        HumanSandboxTrialQualification.IsQualified(new DiscoveredHumanSandboxTrialAvailability(
            () => new RuntimeEnvironment("3.1.0", "3.1.0", []), new NativeRuntimeObservationState(),
            WslcSdk.PackageVersion, 28000, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true));

    private static IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)> LoadHosts() =>
        ImageLoadQualification.QualifiedHosts.Select(host => (host.Architecture, host.SdkVersion));

    private static IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)> TagHosts() =>
        ImageTagQualification.QualifiedHosts.Select(host => (host.Architecture, host.SdkVersion));

    private static IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)> CompactionHosts() =>
        DiskCompactionQualification.QualifiedHosts.Select(host => (host.Architecture, host.SdkVersion));

    // The Store build shows Open shell only on an architecture that the owner proved on a real PC, and the list has no SDK.
    private static IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)> ShellHosts() =>
        new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64 }
            .Where(architecture => ShellQualification.IsHostQualified(RuntimeChannel.Store, architecture))
            .Select(architecture => (architecture, WslcSdk.PackageVersion));

    // A feature that is proven per type of PC, on for a release text by the rule in the comment of this class.
    private static Row ProvenPerPc(
        string feature, Func<IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)>> proven,
        string[] words, string[] labels) =>
        new(feature, () => IsOnForEveryArchitecture(architecture => ProvesArchitecture(proven(), architecture)),
            words, labels, Proven: proven);

    private static bool IsOnForEveryArchitecture(Func<RuntimeArchitecture, bool> isProven) =>
        new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64 }.All(isProven);

    // A row proves its type of PC only with the WSLc SDK that this release ships: a row for an earlier SDK does not.
    private static bool ProvesArchitecture(
        IEnumerable<(RuntimeArchitecture Architecture, string SdkVersion)> table, RuntimeArchitecture architecture) =>
        table.Any(host => host.Architecture == architecture && host.SdkVersion == WslcSdk.PackageVersion);

    private static string Label(string locale, string key) =>
        XDocument.Parse(SourceTree.Read($@"src\PodWin.App\Strings\{locale}\Resources.resw"))
            .Descendants("data").Single(data => data.Attribute("name")?.Value == key).Element("value")!.Value;
}
