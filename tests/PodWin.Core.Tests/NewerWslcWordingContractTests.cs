using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Newer WSLc versions and newer Windows builds are not blocked (they are untested, not supported claims), and the
// informational notice covers a newer WSLc client or an unreviewed Windows build from 26100.
public sealed class NewerWslcWordingContractTests
{
    private static readonly Regex overclaimGuard = new(
        @"(?i)\b(?:versions|clients)\s+(?:now\s+)?work\b|newer\s+(?:WSLc\s+)?(?:runtime\s+)?versions\s+are\s+supported");
    private static readonly Regex noticeNamesRuntimeGuard = new(
        @"(?i)notice[^.]{0,120}\b(?:runtime|session manager)\b[^.]{0,60}newer");
    private static readonly Regex quotedWslcGuard = new(
        @"[„«「""][^“»」""]*WSLc");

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
            if (file == "docs/user-guide.rst")
                Assert.True(Regex.Count(text,
                    @"when the WSLc client is newer than 3\.0\.5") >= 2,
                    "The user guide must name the notice trigger at required sections.");
            Assert.DoesNotMatch(noticeNamesRuntimeGuard, text);
            Assert.DoesNotMatch(overclaimGuard, text);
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

        foreach (var (file, _, _) in localizedDrafts)
        {
            var text = SourceTree.Read(file);
            var lines = text.ReplaceLineEndings("\n").Split('\n');
            foreach (var line in lines)
            {
                if (line.Contains("WSLc", StringComparison.Ordinal))
                    Assert.False(quotedWslcGuard.IsMatch(line),
                        $"{file} must not quote a localized notice title or span containing WSLc.");
            }
        }

        var userGuide = Flat(SourceTree.Read("docs/user-guide.rst"));
        Assert.True(Regex.Count(userGuide, @"when the WSLc client is newer than 3\.0\.5") >= 2,
            "Removing one user-guide notice trigger must fail.");
    }

    [Theory]
    [InlineData("The WSLc client is newer than 3.0.5.", false, false, false)]
    [InlineData("The notice applies when the runtime or session manager is newer.", false, true, false)]
    [InlineData("Newer runtime versions are supported.", true, false, false)]
    [InlineData("A quoted span says 「newer WSLc support」", false, false, true)]
    public void SyntheticWordingMutantsExerciseEachGuard(
        string synthetic, bool overclaim, bool noticeNamesRuntime, bool quotedWslc)
    {
        var overclaimMatches = overclaimGuard.IsMatch(synthetic);
        var noticeMatches = noticeNamesRuntimeGuard.IsMatch(synthetic);
        var quotedMatches = quotedWslcGuard.IsMatch(synthetic);

        Assert.Equal(overclaim, overclaimMatches);
        Assert.Equal(noticeNamesRuntime, noticeMatches);
        Assert.Equal(quotedWslc, quotedMatches);
    }

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");
}
