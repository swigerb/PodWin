using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Newer WSLc versions and newer Windows builds are not blocked (they are untested, not supported claims), and the
// informational notice covers a newer WSLc client or an unreviewed Windows build from 26100.
public sealed class NewerWslcWordingContractTests
{
    private static readonly string[] englishFiles =
    [
        "README.rst",
        "docs/development.rst",
        "docs/runtime-architecture.rst",
        "docs/session-lifecycle-verification.rst",
        "docs/troubleshooting.rst",
        "docs/user-guide.rst",
        "docs/distribution/store-listing.md",
    ];

    private static readonly (string File, string Overclaim, string Accepting)[] localizedDrafts =
    [
        ("store-submission/de-DE.md", "Neuere WSLc-Versionen funktionieren", "Neuere WSLc-Versionen werden nicht blockiert"),
        ("store-submission/es-ES.md", "Las versiones más recientes de WSLc funcionan", "Las versiones más recientes de WSLc no se bloquean"),
        ("store-submission/fr-FR.md", "Les versions WSLc plus récentes fonctionnent", "Les versions WSLc plus récentes ne sont pas bloquées"),
        ("store-submission/ja-JP.md", "新しいWSLcバージョンは動作します", "新しいWSLcバージョンはブロックされません"),
    ];

    // Only the English title is packaged; localized drafts must not quote an unpackaged translation.
    private static readonly (string File, string QuotedTitle)[] unpackagedTitles =
    [
        ("store-submission/de-DE.md", "„Neuer als getestet“"),
        ("store-submission/es-ES.md", "«Más reciente que lo probado»"),
        ("store-submission/fr-FR.md", "« Plus récent que les versions testées »"),
        ("store-submission/ja-JP.md", "「テスト済みの環境より新しい」"),
    ];

    [Fact]
    public void NewerWslcWordingIsAcceptingAndNamesBothNoticeTriggers()
    {
        foreach (var file in englishFiles)
        {
            var text = Flat(SourceTree.Read(file));
            Assert.DoesNotMatch(@"(?i)\b(?:versions|clients)\s+work\b", text);
            Assert.DoesNotContain("client and runtime versions work", text, StringComparison.OrdinalIgnoreCase);
            Assert.True(text.Contains("does not block newer WSLc versions", StringComparison.Ordinal),
                $"{file} must say PodWin does not block newer WSLc versions.");
            Assert.True(text.Contains("when the WSLc client is newer than 3.0.5", StringComparison.Ordinal),
                $"{file} must say the notice is shown for a newer WSLc client.");
            Assert.True(text.Contains("Windows build", StringComparison.Ordinal),
                $"{file} must say the notice also covers a newer Windows build.");
            Assert.DoesNotContain("WSLc is newer than tested", text, StringComparison.Ordinal);
        }

        foreach (var (file, overclaim, accepting) in localizedDrafts)
        {
            var text = SourceTree.Read(file);
            Assert.DoesNotContain(overclaim, text, StringComparison.Ordinal);
            Assert.Contains(accepting, text, StringComparison.Ordinal);
        }

        foreach (var (file, quotedTitle) in unpackagedTitles)
            Assert.DoesNotContain(quotedTitle, SourceTree.Read(file), StringComparison.Ordinal);
    }

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");
}
