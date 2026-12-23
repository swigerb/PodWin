using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The Microsoft Store app is the only app that ships. Its release notes, dialogs and settings must not describe the
// Direct distribution (the Setup and Portable packages, Velopack updates, GitHub Releases or WinGet). Both builds read
// the same resource files, so the strings that only the Direct build shows are listed here by exact key.
public sealed class StoreVisibleStringsTests
{
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    // The Direct channel's name in every locale ("Direct", "Direkt", "直接配布"), then what only that channel had.
    // The letter checks keep Directory and Directorio out of it and still match "Direct" next to Japanese text.
    private static readonly Regex directDistribution = new(
        @"(?<![A-Za-z0-9])Direct(?![A-Za-z0-9])|(?<![A-Za-z])Direkt|直接配布" +
        @"|(?i:velopack|winget)|(?<![A-Za-z])Portable(?![A-Za-z])|\bSetup\.exe\b|\bSetup (?:package|asset|installer)s?\b" +
        @"|\bGitHub Releases\b",
        RegexOptions.CultureInvariant);

    // Setup is also the Direct installer's name. English, Spanish and French use the word for nothing else, so a bare
    // Setup there is a Direct leftover. German and Japanese also use Setup and セットアップ for "set up", so those two
    // locales only reject Setup.exe and the Setup package, asset and installer names above.
    private static readonly Regex bareSetup = new(@"(?<![A-Za-z])Setup(?![A-Za-z])", RegexOptions.CultureInvariant);

    private static readonly string[] localesWithoutOrdinarySetup = ["en-US", "es-ES", "fr-FR"];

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
                var match = directDistribution.Match(value);
                if (!match.Success && localesWithoutOrdinarySetup.Contains(locale))
                    match = bareSetup.Match(value);
                if (match.Success)
                    offenders.Add($"{locale} {key}: '{match.Value}'");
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
            Assert.True(directDistribution.IsMatch(english[key]), $"{key} no longer names the Direct distribution."));
    }

    [Theory]
    [InlineData("Direct requires Windows 11 22H2 or later.")]
    [InlineData("Agent MCP is available in Direct and Store builds.")]
    [InlineData("Download this stable release from GitHub Releases?")]
    [InlineData("Updates require a Velopack installation.")]
    [InlineData("Install it with WinGet.")]
    [InlineData("Portable, development, and folder builds cannot change startup registration.")]
    [InlineData("Run Setup.exe to install PodWin.")]
    [InlineData("Direkt erfordert Windows 11 22H2 oder höher.")]
    [InlineData("Sowohl Direct- als auch Store-Builds können die Sitzung verwalten.")]
    [InlineData("DirectビルドとStoreビルドのどちらでも使用できます。")]
    [InlineData("直接配布版には Windows 11 22H2 以降が必要です。")]
    public void TheCheckCatchesTheTextThatLeftTheStoreApp(string text) =>
        Assert.Matches(directDistribution, text);

    [Theory]
    [InlineData("Microsoft Store updates")]
    [InlineData("Working directory")]
    [InlineData("Directorio de trabajo")]
    [InlineData("Microsoft WSLc setup")]
    [InlineData("Microsoft-Setup-Anleitung")]
    public void TheCheckLeavesOrdinaryWordsAlone(string text) =>
        Assert.DoesNotMatch(directDistribution, text);

    [Theory]
    [InlineData("Download the Setup from GitHub.", true)]
    [InlineData("Setup needs a restart.", true)]
    [InlineData("Ejecute Setup para instalar PodWin.", true)]
    [InlineData("Set up PodWin", false)]
    [InlineData("Microsoft WSLc setup", false)]
    [InlineData("Setups", false)]
    public void ABareSetupIsADirectLeftoverInEnglishSpanishAndFrench(string text, bool expected) =>
        Assert.Equal(expected, bareSetup.IsMatch(text));

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Parse(File.ReadAllText(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))).Root!
            .Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
}
