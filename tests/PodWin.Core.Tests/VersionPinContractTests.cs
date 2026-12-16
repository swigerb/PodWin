using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Guards the version bump: a stale previous-version pin must fail loudly, and the
// What's new text pasted into Partner Center must not change without a deliberate edit here.
public sealed class VersionPinContractTests
{
    // Update to the version being replaced whenever the release version is bumped.
    private const string previous = "1.4.1";

    private static readonly string[] excludedDirectories =
        [".git", ".squad", "artifacts", "evidence", "bin", "obj"];

    private static readonly HashSet<string> textExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".md", ".ps1", ".json", ".xaml", ".rst", ".yml", ".yaml", ".csproj", ".py", ".txt",
        ".resw", ".svg", ".pl", ".props", ".js", ".mjs", ".sh", ".manifest", ".appxmanifest",
        ".slnx", ".template", ".example", ".jsonl", ".config", ".editorconfig", ".gitignore",
        ".gitattributes",
    };

    // Each entry is keyed by file and a line regex (never a line number) and states how many
    // lines it must match, so a removed or added allowlisted line is itself a failure.
    private sealed record Allowed(string File, string LinePattern, int Count, string Reason);

    private static readonly Allowed[] allowlist =
    [
        new("docs/distribution/store-listing.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1 )", 2,
            "previous-release heading and notes"),
        new("store-submission/de-DE.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1 )", 2,
            "previous-release heading and notes"),
        new("store-submission/en-US.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1 )", 2,
            "previous-release heading and notes"),
        new("store-submission/es-ES.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1 )", 2,
            "previous-release heading and notes"),
        new("store-submission/fr-FR.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1 )", 2,
            "previous-release heading and notes"),
        new("store-submission/ja-JP.md", @"^(## Previous release notes \(1\.4\.1\)|PodWin 1\.4\.1)", 2,
            "previous-release heading and notes"),
        new("tools/Test-InstallLifecycleEvidenceGate.ps1",
            @"(\$packageState\.Version = '1\.4\.1\.0'|New-PeFixture \$exeV2 '1\.4\.1\.0')", 2,
            "upgrade-from fixtures that model the previous release"),
        new("tests/PodWin.Core.Tests/VersionPinContractTests.cs", @"^\s*private const string previous = ", 1,
            "the previous-version constant of this test"),
    ];

    private static readonly (string File, string Heading, string Sha256)[] whatsNewHashes =
    [
        ("store-submission/de-DE.md", "## What's new", "0B397E530E436CCA41FE187068D852DE0CD62CFC66B7E38C277DF12B07FA58A1"),
        ("store-submission/en-US.md", "## What's new", "75489923967BA22BF717ACC526B8C8FA83B12C42891D850E69D803E32C87D6F3"),
        ("store-submission/es-ES.md", "## What's new", "6E8ABBF65316B8C9C65DA1557030A685B8EB4F7A122896CBC5251BFAC1EB348D"),
        ("store-submission/fr-FR.md", "## What's new", "C93DE71730EE5A27C20FBBB968F80289E2530298A005F286BE362B8D23CE71EF"),
        ("store-submission/ja-JP.md", "## What's new", "C021E4301FD5191D4AC49BE07548422A46D6BE1FB7FDB05BF6E8564617A2FAF1"),
        ("docs/distribution/store-listing.md", "### What's new", "75489923967BA22BF717ACC526B8C8FA83B12C42891D850E69D803E32C87D6F3"),
    ];

    [Fact]
    public void NoStalePreviousVersionOutsideAllowlist()
    {
        var root = SourceTree.Root();
        var props = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
        var version = Regex.Match(props, @"<Version>([^<]+)</Version>");
        Assert.True(version.Success, "Directory.Build.props has no <Version>.");
        Assert.NotEqual(previous, version.Groups[1].Value.Trim());

        var stale = new Regex($@"(?<![0-9.]){Regex.Escape(previous)}(?![0-9])");
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        var allowCounts = new int[allowlist.Length];
        var unclassified = new List<string>();

        foreach (var path in TextFiles(root))
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            string[] lines;
            try
            {
                lines = File.ReadAllText(path, strict).Replace("\r\n", "\n").Split('\n');
            }
            catch (DecoderFallbackException)
            {
                Assert.Fail($"{relative} is not valid UTF-8; the stale-pin scan only reads text files.");
                return;
            }

            for (var index = 0; index < lines.Length; index++)
            {
                if (!stale.IsMatch(lines[index]))
                    continue;

                var entry = Array.FindIndex(allowlist, allowed =>
                    allowed.File == relative && Regex.IsMatch(lines[index], allowed.LinePattern));
                if (entry >= 0)
                    allowCounts[entry]++;
                else
                    unclassified.Add($"{relative}:{index + 1}: {lines[index].Trim()}");
            }
        }

        Assert.True(unclassified.Count == 0,
            $"Stale {previous} pins outside the allowlist:\n{string.Join("\n", unclassified)}");

        for (var entry = 0; entry < allowlist.Length; entry++)
        {
            Assert.True(allowCounts[entry] == allowlist[entry].Count,
                $"allowlist entry {allowlist[entry].File} /{allowlist[entry].LinePattern}/ matched " +
                $"{allowCounts[entry]} line(s); expected {allowlist[entry].Count}.");
        }
    }

    [Fact]
    public void WhatsNewTextIsPinnedPerLocale()
    {
        var root = SourceTree.Root();
        foreach (var (file, heading, expected) in whatsNewHashes)
        {
            var text = File.ReadAllText(Path.Combine(root, file)).Replace("\r\n", "\n");
            var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(WhatsNew(text, heading, file))));
            Assert.True(expected == actual,
                $"{file} What's new changed (SHA-256 {actual}). Update the pin deliberately if intended.");
        }
    }

    private static string WhatsNew(string text, string heading, string file)
    {
        var headingIndex = text.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(headingIndex >= 0, $"{file}: missing heading {heading}");
        var open = text.IndexOf("```text\n", headingIndex, StringComparison.Ordinal);
        Assert.True(open >= 0, $"{file}: missing text block after {heading}");
        var start = open + "```text\n".Length;
        var end = text.IndexOf("\n```", start, StringComparison.Ordinal);
        Assert.True(end >= start, $"{file}: missing text block terminator after {heading}");
        return text.Substring(start, end - start);
    }

    private static IEnumerable<string> TextFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                var extension = Path.GetExtension(file);
                if (extension.Length == 0 && Path.GetFileName(file).StartsWith('.'))
                    extension = Path.GetFileName(file);
                if (textExtensions.Contains(extension))
                    yield return file;
            }

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                if (!excludedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase))
                    pending.Push(child);
            }
        }
    }
}
