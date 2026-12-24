using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The consent, allowlist, and trial strings must not ship in English in a non-English locale: a
// user who cannot read the consent cannot give it. These tests cover meaning-bearing structure
// (negation, tokens, placeholders), not translation quality, which only a native review can judge.
public sealed class TranslatedConsentAndAllowlistTests
{
    private static readonly string[] prefixes =
        ["HumanSandboxTrial", "SandboxDestination", "ImagesTrial", "ImageTry"];

    private static readonly string[] extraKeys = ["SessionLaunchNotQualified", "SensitiveValueRedacted"];

    // Cognates that are legitimately spelled like the English source. German and Spanish join a name and a command with
    // the same colon and one space.
    private static readonly HashSet<(string Locale, string Key)> identicalAllowed =
        [("fr-FR", "SandboxDestinationFieldDestination"), ("de-DE", "HumanSandboxTrialProbeChoice"),
            ("es-ES", "HumanSandboxTrialProbeChoice")];

    private static readonly string[] technicalTokens =
    [
        "cat /etc/os-release", "co.uk", "pypi.org", "*.example.com", "https://", "xn--",
        "443", "TLS", "HTTPS", "UTF-8", "PodWin", "127.0.0.1", "sha256", "MCP", "WSLc",
    ];

    private static readonly string[] allLocales = ["de-DE", "es-ES", "fr-FR", "ja-JP"];

    public static TheoryData<string> Locales => ["de-DE", "es-ES", "fr-FR", "ja-JP"];

    public static TheoryData<string> AllLocales => ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    // Negation or limiting words each safety string keeps, per locale (de, es, fr, ja). A reviewed
    // translation that legitimately changes the count must update this table deliberately.
    private static readonly (string Key, int De, int Es, int Fr, int Ja)[] negationCounts =
    [
        ("HumanSandboxTrialConsentExplanation", 2, 2, 2, 2),
        ("HumanSandboxTrialStorageRetained", 1, 1, 1, 1),
        ("SandboxDestinationWildcardWarning", 2, 2, 2, 2),
        ("SandboxDestinationAddExplanation", 2, 2, 1, 2),
        ("SessionLaunchNotQualified", 3, 5, 2, 2),
        ("HumanSandboxTrialCanceled", 1, 3, 1, 1),
        ("HumanSandboxTrialCanceledBeforeCreate", 1, 3, 1, 1),
        ("HumanSandboxTrialConsentRequired", 1, 1, 1, 1),
        ("SandboxDestinationErrorIpAddress", 2, 2, 2, 1),
        ("SandboxDestinationErrorPort", 1, 1, 1, 1),
        ("SandboxDestinationNotSaved", 2, 3, 2, 2),
        ("HumanSandboxTrialUnexpected", 1, 1, 1, 2),
    ];

    public static TheoryData<string, string, string> ExactTexts => new()
    {
        { "de-DE", "HumanSandboxTrialConsentTitle", "Diesen begrenzten Sandbox-Testlauf ausführen?" },
        { "de-DE", "HumanSandboxTrialConsentPrimary", "Testlauf ausführen" },
        { "de-DE", "SandboxDestinationAddWildcardPrimary", "Platzhalter zulassen" },
        { "de-DE", "HumanSandboxTrialStop.Content", "Sandbox beenden" },
        { "de-DE", "HumanSandboxTrialValueDenyAll", "Alles ablehnen" },
        { "es-ES", "HumanSandboxTrialConsentTitle", "¿Ejecutar esta prueba limitada en el espacio aislado?" },
        { "es-ES", "HumanSandboxTrialConsentPrimary", "Ejecutar prueba" },
        { "es-ES", "SandboxDestinationAddWildcardPrimary", "Permitir comodín" },
        { "es-ES", "HumanSandboxTrialStop.Content", "Detener espacio aislado" },
        { "es-ES", "HumanSandboxTrialValueDenyAll", "Denegar todo" },
        { "fr-FR", "HumanSandboxTrialConsentTitle", "Exécuter cet essai limité en bac à sable ?" },
        { "fr-FR", "HumanSandboxTrialConsentPrimary", "Exécuter l'essai" },
        { "fr-FR", "SandboxDestinationAddWildcardPrimary", "Autoriser le caractère générique" },
        { "fr-FR", "HumanSandboxTrialStop.Content", "Arrêter le bac à sable" },
        { "fr-FR", "HumanSandboxTrialValueDenyAll", "Tout refuser" },
        { "ja-JP", "HumanSandboxTrialConsentTitle", "この制限付きのサンドボックス試行を実行しますか？" },
        { "ja-JP", "HumanSandboxTrialConsentPrimary", "試行を実行" },
        { "ja-JP", "SandboxDestinationAddWildcardPrimary", "ワイルドカードを許可" },
        { "ja-JP", "HumanSandboxTrialStop.Content", "サンドボックスを停止" },
        { "ja-JP", "HumanSandboxTrialValueDenyAll", "すべて拒否" },
    };

    [Theory]
    [MemberData(nameof(Locales))]
    public void ConsentAndAllowlistKeysAreTranslated(string locale)
    {
        var english = Load("en-US");
        var translated = Load(locale);
        var keys = ScopeKeys(english);
        // 133 with the keys of the other work that reached dev (121 before it). #344 adds three on top: SandboxDestinationsRunningNote.Text,
        // SandboxDestinationErrorFullSaved, for a list that is full because of the typed list that is kept, and
        // SandboxDestinationErrorFullSavedCustom, the same message while Custom Approved Hosts is in force, when the way out
        // is not the same.
        Assert.Equal(136, keys.Length);

        var missing = keys.Where(key => !translated.ContainsKey(key)).ToArray();
        Assert.True(missing.Length == 0, $"{locale} lacks: {string.Join(", ", missing)}");

        // Access keys are single letters that match the English mnemonic by design.
        var accessKeys = keys.Where(key => key.EndsWith(".AccessKey", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, accessKeys.Length);
        Assert.All(accessKeys, key => Assert.Equal(english[key], translated[key]));

        var untranslated = keys
            .Except(accessKeys)
            .Where(key => translated[key] == english[key] && !identicalAllowed.Contains((locale, key)))
            .ToArray();
        Assert.True(untranslated.Length == 0,
            $"{locale} still ships English for {untranslated.Length} keys: {string.Join(", ", untranslated)}");
    }

    [Fact]
    public void TranslationsAreNotCopiedFromAnotherLocale()
    {
        var english = Load("en-US");
        var keys = ScopeKeys(english);
        var locales = allLocales.ToDictionary(l => l, Load);
        var copies = new List<string>();
        foreach (var key in keys)
        {
            foreach (var first in locales.Keys)
            {
                foreach (var second in locales.Keys.Where(l => string.CompareOrdinal(l, first) > 0))
                {
                    if (locales[first][key] == locales[second][key] && locales[first][key] != english[key])
                        copies.Add($"{key}: {first} = {second}");
                }
            }
        }
        Assert.True(copies.Count == 0, string.Join(Environment.NewLine, copies));
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void PlaceholdersAndTechnicalTokensSurviveTranslation(string locale)
    {
        var english = Load("en-US");
        var translated = Load(locale);
        var errors = new List<string>();
        foreach (var key in ScopeKeys(english))
        {
            var source = english[key];
            var value = translated[key];
            var expected = Placeholders(source);
            if (!expected.SequenceEqual(Placeholders(value)))
                errors.Add($"{key}: placeholders {string.Join(",", expected)} became {string.Join(",", Placeholders(value))}");
            foreach (var token in technicalTokens.Where(t => source.Contains(t, StringComparison.Ordinal)))
            {
                if (!value.Contains(token, StringComparison.Ordinal))
                    errors.Add($"{key}: lost token '{token}'");
            }
            foreach (Match chord in Regex.Matches(source, @"\b(?:Ctrl|Alt|Shift)\+\w+"))
            {
                if (!value.Contains(chord.Value, StringComparison.Ordinal))
                    errors.Add($"{key}: lost shortcut '{chord.Value}'");
            }
            if (source.Contains('&') != value.Contains('&'))
                errors.Add($"{key}: access-key marker changed");
        }
        Assert.True(errors.Count == 0, $"{locale}:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public void SafetyStringsKeepTheirNegations(string locale)
    {
        var translated = Load(locale);
        var errors = new List<string>();
        foreach (var (key, de, es, fr, ja) in negationCounts)
        {
            var expected = locale[..2] switch { "de" => de, "es" => es, "fr" => fr, _ => ja };
            var count = Regex.Count(translated[key], NegationPattern(locale), RegexOptions.IgnoreCase);
            if (count != expected)
                errors.Add($"{key}: {count} negation markers, expected {expected}: {translated[key]}");
        }
        Assert.True(errors.Count == 0, $"{locale}:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
    }

    // The notice for an image that is not built for this PC is the Pull dialog's own sentence, with the processor names of the same
    // language, and one sentence that says that there is no trial. The trial keeps no second copy of the first sentence, so the
    // two places can't say it differently.
    [Theory]
    [MemberData(nameof(AllLocales))]
    public void TheTrialNoticeIsTheSentenceOfThePullDialogAndTheSentenceThatThereIsNoTrial(string locale)
    {
        var resources = Load(locale);
        var strings = new ResourceStrings(key => resources.TryGetValue(key, out var value) ? value : "");
        string Notice(string os, string architecture, RuntimeArchitecture host) => HumanSandboxTrialText.ArchitectureNotice(
            strings, new HumanSandboxTrialImage("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
            { Os = os, Architecture = architecture }, host)!;

        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, resources["ImagePickerArchitectureNotice"],
                resources["ImagePickerArchNameX64"], resources["ImagePickerArchNameArm64"]) + " " +
            resources["ImagesTrialArchitectureNoTrial"],
            Notice("linux", "amd64", RuntimeArchitecture.Arm64));
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, resources["ImagePickerArchitectureNoticeNone"],
                resources["ImagePickerArchNameArm64"]) + " " + resources["ImagesTrialArchitectureNoTrial"],
            Notice("linux", "386", RuntimeArchitecture.Arm64));
    }

    [Theory]
    [MemberData(nameof(ExactTexts))]
    public void ConsentControlsKeepTheirReviewedText(string locale, string key, string expected) =>
        Assert.Equal(expected, Load(locale)[key]);

    // A text that says the storage of a trial stays on this PC has to say where it can be removed, in the names that the page and
    // its section have in the same language. A rename of either one breaks this test, so a text can't send a person to a place
    // that is gone.
    [Theory]
    [MemberData(nameof(AllLocales))]
    public void TheTextsThatSayTheStorageStaysNameWhereToRemoveIt(string locale)
    {
        var resources = Load(locale);
        var path = $"{resources["AgentSandboxesNavigation.Content"]} > {resources["AgentSandboxesRetainedHeading.Text"]}";

        foreach (var key in new[] { "HumanSandboxTrialStorageRetained", "HumanSandboxTrialSlotHeld" })
            Assert.True(resources[key].Contains(path, StringComparison.Ordinal), $"{locale} {key} lacks '{path}': {resources[key]}");
    }

    private static string[] ScopeKeys(Dictionary<string, string> english) =>
        english.Keys
            .Where(key => prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal)) || extraKeys.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

    private static string[] Placeholders(string value) =>
        Regex.Matches(value, @"\{\d+(?::[^}]*)?\}").Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal).ToArray();

    private static string NegationPattern(string locale) => locale[..2] switch
    {
        "de" => @"(?<![\p{L}])(?:nicht|nichts|nie|niemals|keine?|keinen|keiner|keines|keinem)(?![\p{L}])",
        "es" => @"(?<![\p{L}])(?:no|ni|nada|nunca|jamás)(?![\p{L}])",
        "fr" => @"(?<![\p{L}])(?:pas|aucune?|jamais|rien)(?![\p{L}])",
        "ja" => @"ない|ません|せず|決して",
        _ => throw new ArgumentOutOfRangeException(nameof(locale)),
    };

    private static Dictionary<string, string> Load(string locale) =>
        XDocument.Load(Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }
}
