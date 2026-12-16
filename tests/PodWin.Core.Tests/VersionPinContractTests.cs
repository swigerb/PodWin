using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Guards the version bump: a stale previous-version pin must fail loudly, and the
// What's new text pasted into Partner Center must not change without a deliberate edit here.
public sealed class VersionPinContractTests
{
    // Update to the version being replaced whenever the release version is bumped.
    private const string previous = "1.4.0";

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
        new("docs/distribution/store-listing.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0 )", 2,
            "previous-release heading and notes"),
        new("store-submission/de-DE.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0 )", 2,
            "previous-release heading and notes"),
        new("store-submission/en-US.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0 )", 2,
            "previous-release heading and notes"),
        new("store-submission/es-ES.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0 )", 2,
            "previous-release heading and notes"),
        new("store-submission/fr-FR.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0 )", 2,
            "previous-release heading and notes"),
        new("store-submission/ja-JP.md", @"^(## Previous release notes \(1\.4\.0\)|PodWin 1\.4\.0)", 2,
            "previous-release heading and notes"),
        new("tools/Test-InstallLifecycleEvidenceGate.ps1",
            @"(\$packageState\.Version = '1\.4\.0\.0'|New-PeFixture \$exeV2 '1\.4\.0\.0')", 2,
            "upgrade-from fixtures that model the previous release"),
        new("tests/PodWin.Core.Tests/VersionPinContractTests.cs", @"^\s*private const string previous = ", 1,
            "the previous-version constant of this test"),
    ];

    private static readonly (string File, string Heading, string Sha256)[] whatsNewHashes =
    [
        ("store-submission/de-DE.md", "## What's new", "074AF197CF177826A7CA58F913B1AAF9399A56A4F65DC238CDEF56D7D66602E0"),
        ("store-submission/en-US.md", "## What's new", "C1BF57EC3F7E92D5A13364E678B0567BA068B1D21107B464A33D663D246D5BD8"),
        ("store-submission/es-ES.md", "## What's new", "A3395AFE5E8A205BC7512FABFE607C24A69E988F32966AFEF6445209720DDA3B"),
        ("store-submission/fr-FR.md", "## What's new", "964ECECA743D6D336D7570BD5B73C7E8605782CC29DA26970B754D9DFBEE350F"),
        ("store-submission/ja-JP.md", "## What's new", "53E923BC260294F5978A4F84E0F7FD8359423D3F8A40C47F906650AE6A72D224"),
        ("docs/distribution/store-listing.md", "### What's new", "C1BF57EC3F7E92D5A13364E678B0567BA068B1D21107B464A33D663D246D5BD8"),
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
