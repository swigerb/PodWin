using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The Microsoft Store app is the only app that ships. Its release notes, dialogs and settings must not describe the
// Direct distribution (the Setup and Portable packages, Velopack updates, GitHub Releases or WinGet). Both builds read
// the same resource files, so the strings that only the Direct build shows are listed here by exact key.
public sealed class StoreVisibleStringsTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    // The Direct channel's name, then what only that channel had: its updater, its installers and its download page.
    // The checks are case-sensitive on purpose. The letter checks keep Directory and Directorio out of it and still
    // match "Direct" next to Japanese text.
    private static readonly Regex directDistribution = new(
        @"(?<![A-Za-z0-9])Direct(?![A-Za-z0-9])|直接配布" +
        @"|(?i:velopack|winget)|(?<![A-Za-z])Portable(?![A-Za-z])|\bGitHub Releases\b",
        RegexOptions.CultureInvariant);

    // German writes the channel as Direkt. The word is also an ordinary adverb ("Direkt im Browser öffnen") and opens
    // many compounds ("Direktlink"), so only the channel's own forms count: a label on its own, the name before a
    // channel noun, the name in a pair with Store, and the name as the subject of a requirement.
    private const string channelNouns =
        "kanal|version|build|paket|download|release|update|installation|vertrieb|distribution|setup";

    private static readonly Regex directInGerman = new(
        @"^\s*Direkt\s*$" +
        @"|(?<![\p{L}])Direkte?[nmrs]?[ -]?(?i:(?:" + channelNouns + @")s?)(?![\p{L}])" +
        @"|(?<![\p{L}])Direkt-(?= )" +
        @"|(?<![\p{L}])Direkt (?:und|oder|sowie) Store\b|\bStore (?:und|oder|sowie) Direkt(?![\p{L}])" +
        @"|(?<![\p{L}])Direkt (?:erfordert|benötigt|unterstützt)\b",
        RegexOptions.CultureInvariant);

    // Setup is the Direct installer's name and also an ordinary word ("Setup guide", "Setup complete"). It names the
    // installer only as Setup.exe, next to a word for a download in the order the language writes it, or as the
    // thing to download or run.
    private const string downloadNouns =
        "package|asset|installer|download|file|build|release" +
        "|paket|datei|dateien|installationsprogramm" +
        "|paquete|archivo|instalador|descarga|recurso" +
        "|paquet|fichier|installateur|téléchargement|ressource";

    private const string downloadVerbs =
        "download|run|descargue|descarga|descargar|ejecute|ejecuta|ejecutar" +
        "|télécharger|téléchargez|exécutez|exécuter|lancez|lancer";

    private static readonly Regex setupInstaller = new(
        @"\bSetup\.exe\b" +
        @"|\bSetup[ -](?i:(?:" + downloadNouns + @")(?:e?s)?)(?![\p{L}])" +
        @"|\bSetup[ -]?(?:パッケージ|ファイル|インストーラー|ダウンロード|アセット)" +
        @"|(?<![\p{L}])(?i:(?:" + downloadNouns + @")(?:e?s)?)[ -](?:de |du |of )?Setup\b" +
        @"|(?<![\p{L}])(?i:" + downloadVerbs + @") (?:the |el |la |le |l')?Setup\b",
        RegexOptions.CultureInvariant);

    // The Direct distribution as a Store user would read it in this language, or null.
    private static string? Offense(string locale, string text)
    {
        var match = directDistribution.Match(text);
        if (!match.Success && locale == "de-DE")
            match = directInGerman.Match(text);
        if (!match.Success)
            match = setupInstaller.Match(text);
        return match.Success ? match.Value : null;
    }

    // Only the Direct build shows these. Each one is chosen by the channel in code, or sits on a Direct-only screen.
    private static readonly string[] directOnlyKeys =
    [
        // Settings > About PodWin hides the update note outside the Direct build (AboutViewModel.ShowsDirectUpdateNotes).
        "AboutNotesUpdatesHeader.Text", "AboutNotesUpdatesBody.Text",
        // The Direct update card. DirectUpdates\*.xaml is not compiled into the Store build.
        "UpdatesTitle.Text", "UpdatesDescription.Text", "UpdatesCheck.AutomationProperties.Name", "UpdatesIdle",
        "UpdatesNotInstalled", "UpdatesChecking",
        // The update download and restart confirmations (DistributionConsentText.DirectDownload and DirectRestart).
        "ShellUpdateDownloadBadge", "ShellUpdateDownloadSourceEffect", "ShellUpdateDownloadSummary",
        "ShellUpdateDownloadMessage", "ShellUpdateRestartBadge",
        // The Direct start-at-sign-in confirmation and its failure notice (DistributionConsentText.DirectStartup).
        "DirectStartupConsentBadge", "DirectStartupFailureCommandUnavailable",
        // Labels and paths that follow the channel in code. The Store build picks the Store variant of each one.
        "PodWinChannelDirect", "ShellPaneFooterChannelDirect", "EnvironmentDiagnosticsChannelDirect",
        "AgentSandboxAuthorizeDestroyNote", "SessionLaunchCreateConnectExplanation",
    ];

    [Fact]
    public void NoStoreVisibleStringNamesTheDirectDistribution()
    {
        var offenders = new List<string>();
        foreach (var locale in locales)
        {
            foreach (var (key, value) in Resources(locale).Where(pair => !directOnlyKeys.Contains(pair.Key)))
            {
                var offense = Offense(locale, value);
                if (offense is not null)
                    offenders.Add($"{locale} {key}: '{offense}'");
            }
        }

        Assert.True(offenders.Count == 0,
            "Store users can see these strings, and they name the Direct distribution. Reword them, or list the key " +
            "in directOnlyKeys if only the Direct build shows it:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void EveryDirectOnlyKeyExistsAndStillNamesTheDirectDistribution()
    {
        Assert.Equal(directOnlyKeys.Length, directOnlyKeys.Distinct().Count());
        foreach (var locale in locales)
        {
            var values = Resources(locale);
            Assert.All(directOnlyKeys, key => Assert.True(values.ContainsKey(key), $"{locale} has no {key}."));
        }

        // A reworded key leaves the list, so the list cannot hide a Store-visible string.
        var english = Resources("en-US");
        Assert.All(directOnlyKeys, key =>
            Assert.True(Offense("en-US", english[key]) is not null, $"{key} no longer names the Direct distribution."));
    }

    // The leftovers that were once in the Store app, and the forms they take in each language.
    [Theory]
    [InlineData("en-US", "Direct requires Windows 11 22H2 or later.")]
    [InlineData("en-US", "Agent MCP is available in Direct and Store builds.")]
    [InlineData("en-US", "Download this stable release from GitHub Releases?")]
    [InlineData("en-US", "Updates require a Velopack installation.")]
    [InlineData("en-US", "Install it with WinGet.")]
    [InlineData("en-US", "Portable, development, and folder builds cannot change startup registration.")]
    [InlineData("en-US", "Run Setup.exe to install PodWin.")]
    [InlineData("en-US", "The Setup package is on GitHub.")]
    [InlineData("en-US", "Download the Setup from GitHub.")]
    [InlineData("de-DE", "Direkt erfordert Windows 11 22H2 oder höher.")]
    [InlineData("de-DE", "Direkt")]
    [InlineData("de-DE", "Direkte Updates und Versionsfeed")]
    [InlineData("de-DE", "Direktkanal-Updates")]
    [InlineData("de-DE", "Direkt- und Store-Builds sind verfügbar.")]
    [InlineData("de-DE", "Sowohl Direct- als auch Store-Builds können die Sitzung verwalten.")]
    [InlineData("de-DE", "Laden Sie die Setup-Datei herunter.")]
    [InlineData("es-ES", "Direct requiere Windows 11 22H2 o posterior.")]
    [InlineData("es-ES", "Descargue el paquete Setup.")]
    [InlineData("es-ES", "Ejecute Setup para instalar PodWin.")]
    [InlineData("fr-FR", "Direct nécessite Windows 11 22H2 ou version ultérieure.")]
    [InlineData("fr-FR", "Téléchargez le fichier Setup.")]
    [InlineData("fr-FR", "Exécutez Setup pour installer PodWin.")]
    [InlineData("ja-JP", "DirectビルドとStoreビルドのどちらでも使用できます。")]
    [InlineData("ja-JP", "直接配布版には Windows 11 22H2 以降が必要です。")]
    [InlineData("ja-JP", "Setup ファイルをダウンロードします。")]
    public void TheCheckCatchesTheTextThatLeftTheStoreApp(string locale, string text) =>
        Assert.NotNull(Offense(locale, text));

    // Ordinary sentences that share a word with the leftovers: Direkt and direkt, Directory, Setup and setup.
    [Theory]
    [InlineData("en-US", "Setup guide")]
    [InlineData("en-US", "Setup complete. PodWin is ready.")]
    [InlineData("en-US", "Setup needs a restart.")]
    [InlineData("en-US", "Open the Microsoft WSLc Setup guide in your browser.")]
    [InlineData("en-US", "Working directory")]
    [InlineData("en-US", "Microsoft Store updates")]
    [InlineData("en-US", "Microsoft WSLc setup")]
    [InlineData("de-DE", "Direkt im Browser öffnen")]
    [InlineData("de-DE", "Direktlink kopieren")]
    [InlineData("de-DE", "Sie können das Image direkt aus der Liste starten.")]
    [InlineData("de-DE", "Öffnen Sie die Setup-Anleitung von Microsoft.")]
    [InlineData("de-DE", "Microsoft-Setup-Anleitung")]
    [InlineData("es-ES", "Abrir directamente en el navegador")]
    [InlineData("es-ES", "Directorio de trabajo")]
    [InlineData("es-ES", "Setup completado. PodWin está listo.")]
    [InlineData("fr-FR", "Ouvrir directement dans le navigateur")]
    [InlineData("fr-FR", "Accès direct au journal")]
    [InlineData("fr-FR", "Setup terminé. PodWin est prêt.")]
    [InlineData("ja-JP", "ブラウザーで直接開きます。")]
    [InlineData("ja-JP", "セットアップが完了しました。")]
    [InlineData("ja-JP", "PodWin のセットアップ ガイドを読む")]
    public void TheCheckLeavesOrdinarySentencesAlone(string locale, string text) =>
        Assert.Null(Offense(locale, text));

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Parse(File.ReadAllText(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))).Root!
            .Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
}
