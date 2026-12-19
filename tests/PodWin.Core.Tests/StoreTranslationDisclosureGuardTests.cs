using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class StoreTranslationDisclosureGuardTests
{
    private static readonly string[] supportedLocales =
    [
        "en-US",
        "de-DE",
        "es-ES",
        "fr-FR",
        "ja-JP",
    ];

    private static readonly (string TargetLocale, string SourceLocale, string Name)[] languageNames =
    [
        ("en-US", "en-US", "English"),
        ("en-US", "de-DE", "German"),
        ("en-US", "es-ES", "Spanish"),
        ("en-US", "fr-FR", "French"),
        ("en-US", "ja-JP", "Japanese"),
        ("de-DE", "en-US", "Englisch"),
        ("de-DE", "de-DE", "Deutsch"),
        ("de-DE", "es-ES", "Spanisch"),
        ("de-DE", "fr-FR", "Französisch"),
        ("de-DE", "ja-JP", "Japanisch"),
        ("es-ES", "en-US", "inglés"),
        ("es-ES", "de-DE", "alemán"),
        ("es-ES", "es-ES", "español"),
        ("es-ES", "fr-FR", "francés"),
        ("es-ES", "ja-JP", "japonés"),
        ("fr-FR", "en-US", "anglais"),
        ("fr-FR", "de-DE", "allemand"),
        ("fr-FR", "es-ES", "espagnol"),
        ("fr-FR", "fr-FR", "français"),
        ("fr-FR", "ja-JP", "japonais"),
        ("ja-JP", "en-US", "英語"),
        ("ja-JP", "de-DE", "ドイツ語"),
        ("ja-JP", "es-ES", "スペイン語"),
        ("ja-JP", "fr-FR", "フランス語"),
        ("ja-JP", "ja-JP", "日本語"),
    ];

    [Fact]
    public void StoreTextDoesNotClaimLocalesThatThePackageDoesNotShip()
    {
        var root = SourceTree.Root();
        var project = XDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "PodWin.App", "PodWin.App.csproj")));
        var approved = project.Descendants("PodWinApprovedLocales")
            .Single()
            .Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var bannedNames = languageNames
            .Where(entry => approved.All(item => !item.Equals(entry.SourceLocale, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (bannedNames.Length == 0)
        {
            Console.WriteLine("SKIPPED: no language names are banned because every supported Store locale is approved.");
            return;
        }

        var failures = new List<string>();
        foreach (var locale in supportedLocales)
        {
            var file = Path.Combine(root, "store-submission", locale + ".md");
            ScanWholeListing(locale, File.ReadAllText(file), bannedNames, failures);
        }

        ScanWholeListing(
            "en-US",
            File.ReadAllText(Path.Combine(root, "docs", "distribution", "store-listing.md")),
            bannedNames,
            failures);

        Assert.True(
            failures.Count == 0,
            $"Store listings claim locales that the package does not ship:\n{string.Join("\n", failures)}");
    }

    private static void ScanWholeListing(
        string locale,
        string text,
        IEnumerable<(string TargetLocale, string SourceLocale, string Name)> bannedNames,
        List<string> failures)
    {
        foreach (var (targetLocale, sourceLocale, name) in bannedNames)
        {
            if (!targetLocale.Equals(locale, StringComparison.OrdinalIgnoreCase))
                continue;

            var pattern = targetLocale.Equals("ja-JP", StringComparison.OrdinalIgnoreCase)
                ? Regex.Escape(name)
                : @"(?<!\p{L})" + Regex.Escape(name) + @"(?!\p{L})";
            if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase))
                failures.Add($"{locale}: prohibited language name {name} (source locale {sourceLocale})");
        }
    }
}
