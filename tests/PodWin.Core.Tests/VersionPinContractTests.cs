using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.ComponentModel;

namespace PodWin.Core.Tests;

// Guards the version bump: a stale previous-version pin must fail loudly, and the
// What's new text pasted into Partner Center must not change without a deliberate edit here.
public sealed class VersionPinContractTests
{
    // Update to the version being replaced whenever the release version is bumped.
    private const string previous = "1.6.0";

    [Fact]
    public void CurrentVersionLocationsStayPinnedToDirectoryBuildProps()
    {
        var props = File.ReadAllText(Path.Combine(SourceTree.Root(), "Directory.Build.props"));
        var match = Regex.Match(props, @"<Version>(?<version>\d+\.\d+\.\d+)</Version>",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success, "Directory.Build.props must contain the product version.");
        var version = match.Groups["version"].Value;

        foreach (var path in new[]
        {
            @"README.rst",
            @"docs\development.rst",
            @"src\PodWin.App\app.manifest",
            @"src\PodWin.McpServer\SandboxMcpServer.cs",
            @"tools\Package-Direct.ps1",
            @"tests\PodWin.Core.Tests\WackEvidenceTests.cs",
        })
        {
            Assert.Contains(version, File.ReadAllText(Path.Combine(SourceTree.Root(), path)),
                StringComparison.Ordinal);
        }

        var development = File.ReadAllText(Path.Combine(SourceTree.Root(), "docs", "development.rst"));
        Assert.Contains(
            $"the release gate; {version} ships en-US, de-DE, es-ES, fr-FR, and ja-JP",
            development,
            StringComparison.Ordinal);
        Assert.Contains(
            $"The script defaults to product version ``{version}``",
            development,
            StringComparison.Ordinal);
    }

    private static readonly string[] excludedDirectories =
        [".git", ".squad", "artifacts", "evidence", "bin", "obj"];

    private static readonly string[] gitEnvironmentVariables =
        ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_PREFIX"];

    private static readonly HashSet<string> textExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".md", ".ps1", ".json", ".xaml", ".rst", ".yml", ".yaml", ".csproj", ".py", ".txt",
        ".resw", ".svg", ".pl", ".props", ".js", ".mjs", ".sh", ".manifest", ".appxmanifest", ".csv",
        ".slnx", ".template", ".example", ".jsonl", ".config", ".editorconfig", ".gitignore",
        ".gitattributes",
    };

    // Each entry is keyed by file and a line regex (never a line number) and states how many
    // lines it must match, so a removed or added allowlisted line is itself a failure. A file that
    // records an owner action (an import into Partner Center) may be absent until the owner commits it.
    private sealed record Allowed(
        string File, string LinePattern, int Count, string Reason, bool MayBeAbsent = false);

    private static int ExpectedCount(Allowed allowed, bool fileExists) =>
        allowed.MayBeAbsent && !fileExists ? 0 : allowed.Count;

    private static Allowed[] BuildAllowlist(string previousVersion)
    {
        var escaped = Regex.Escape(previousVersion);
        var fixturePattern =
            $@"(\$packageState\.Version = '{escaped}\.0'|New-PeFixture \$exeV2 '{escaped}\.0')";
        var currentNotes = $@"^PodWin {escaped}";
        var historicalNotesTest = $@"Read\(""release-notes"", ""{escaped}\.md""\)";

        return
        [
            new("docs/distribution/store-listing.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("store-submission/de-DE.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("store-submission/en-US.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("store-submission/es-ES.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("store-submission/fr-FR.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("store-submission/ja-JP.md", currentNotes, 1,
                "current What's new text retained until the 2.0.0 copy update"),
            new("tests/PodWin.Core.Tests/VersionPinContractTests.cs",
                $@"Assert\.Contains\(""PodWin {escaped}""", 1,
                "the current What's new test, retained until the 2.0.0 copy update"),
            new("tools/Test-InstallLifecycleEvidenceGate.ps1", fixturePattern, 2,
                "upgrade-from fixtures that model the previous release"),
            new("tests/PodWin.Core.Tests/VersionPinContractTests.cs",
                @"^\s*private const string previous = ", 1,
                "the previous-version constant of this test"),
            new($"release-notes/{previousVersion}.md", escaped, 2,
                "published previous release notes"),
            new($"store-submission/listing-imports/{previousVersion}/" +
                $"PodWin-{previousVersion}-listing-en-us-import.csv",
                escaped, 1, "the exact previous listing import", MayBeAbsent: true),
            new("tests/PodWin.Core.Tests/ReleaseWorkflowContractTests.cs", escaped, 2,
                "the historical curated-release-note fixture"),
            new("tests/PodWin.Core.Tests/DocsContractTests.cs", historicalNotesTest, 2,
                "the tests of the previous release notes"),
        ];
    }

    private static readonly (string File, string Heading, string Sha256)[] whatsNewHashes =
    [
        ("store-submission/de-DE.md", "## What's new", "6AFCABA96E5D37079790C695EB8196DB414108795ADF74748CCD8692824689C4"),
        ("store-submission/en-US.md", "## What's new", "2EABB3434B800982CEF12FF32F53D95E0E65BC42601D695D1C104784821E2A38"),
        ("store-submission/es-ES.md", "## What's new", "EBA21CBD92253732CEF57D15ED0A02766FD65243D924E1D0C1C389BED84E3F9D"),
        ("store-submission/fr-FR.md", "## What's new", "4903099420C2476C3422F3B30771E4964B158A3F8EB91EFE26831C9A630457EB"),
        ("store-submission/ja-JP.md", "## What's new", "EB04DFFA0C86EB2CA9EDA1221F22162B623E0A3197A76D2A9FF05B2D145B02BB"),
        ("docs/distribution/store-listing.md", "### What's new", "2EABB3434B800982CEF12FF32F53D95E0E65BC42601D695D1C104784821E2A38"),
    ];

    [Fact]
    public void NoStalePreviousVersionOutsideAllowlist()
    {
        var root = SourceTree.Root();
        var allowlist = BuildAllowlist(previous);
        var props = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
        var version = Regex.Match(props, @"<Version>([^<]+)</Version>");
        Assert.True(version.Success, "Directory.Build.props has no <Version>.");
        Assert.NotEqual(previous, version.Groups[1].Value.Trim());

        var stale = new Regex($@"(?<![0-9.]){Regex.Escape(previous)}(?![0-9])");
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        var allowCounts = new int[allowlist.Length];
        var unclassified = new List<string>();

        foreach (var path in EnumerateTextFiles(root))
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
            var expected = ExpectedCount(allowlist[entry], File.Exists(Path.Combine(root, allowlist[entry].File)));
            Assert.True(allowCounts[entry] == expected,
                $"allowlist entry {allowlist[entry].File} /{allowlist[entry].LinePattern}/ matched " +
                $"{allowCounts[entry]} line(s); expected {expected}.");
        }
    }

    [Fact]
    public void OneSixWhatsNewMatchesReleaseValueAndLocaleContract()
    {
        var root = SourceTree.Root();
        var en = File.ReadAllText(Path.Combine(root, "store-submission", "en-US.md"))
            .Replace("\r\n", "\n");
        var listing = File.ReadAllText(Path.Combine(root, "docs", "distribution", "store-listing.md"))
            .Replace("\r\n", "\n");
        var enText = WhatsNew(en, "## What's new", "store-submission/en-US.md");
        Assert.Equal(enText, WhatsNew(listing, "### What's new", "docs/distribution/store-listing.md"));
        Assert.Contains("PodWin 1.6.0", enText, StringComparison.Ordinal);
        Assert.Contains("Microsoft Store", enText, StringComparison.Ordinal);
        Assert.Contains("English, German, Spanish, French and Japanese", enText, StringComparison.Ordinal);
        Assert.Contains(
            "three seconds after first focusing it",
            enText,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "three seconds after opening",
            enText,
            StringComparison.Ordinal);

        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var text = File.ReadAllText(Path.Combine(root, "store-submission", locale + ".md"))
                .Replace("\r\n", "\n");
            var whatsNew = WhatsNew(text, "## What's new", locale + ".md");
            Assert.True(whatsNew.Length <= 1500,
                $"{locale} What's new must be at most 1,500 characters.");
        }

        var es = File.ReadAllText(Path.Combine(root, "store-submission", "es-ES.md"))
            .Replace("\r\n", "\n");
        var esText = WhatsNew(es, "## What's new", "store-submission/es-ES.md");
        Assert.Contains("elemento invisible de una lista de comprobación", esText,
            StringComparison.Ordinal);

        var fr = File.ReadAllText(Path.Combine(root, "store-submission", "fr-FR.md"))
            .Replace("\r\n", "\n");
        var frText = WhatsNew(fr, "## What's new", "store-submission/fr-FR.md");
        Assert.Contains("Lorsqu'il ne reconnaît pas", frText, StringComparison.Ordinal);
        Assert.Contains("élément invisible dans une liste de contrôle", frText,
            StringComparison.Ordinal);
    }

    [Fact]
    public void WhatsNewTextIsPinnedPerLocale()
    {
        var root = SourceTree.Root();
        var mismatches = new List<string>();
        foreach (var (file, heading, expected) in whatsNewHashes)
        {
            var text = File.ReadAllText(Path.Combine(root, file)).Replace("\r\n", "\n");
            var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(WhatsNew(text, heading, file))));
            if (expected != actual)
                mismatches.Add($"{file}: actual SHA-256 {actual}");
        }

        Assert.True(mismatches.Count == 0,
            $"What's new text mismatches:\n{string.Join("\n", mismatches)}");
    }

    [Fact]
    public void EnumerateTextFilesIncludesGitFilesAndExcludesIgnoredFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "podwin-version-pin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            RunGit(root, "init");
            RunGit(root, "config", "user.name", "Brian Swiger");
            RunGit(root, "config", "user.email", "1630580+swigerb@users.noreply.github.com");
            File.WriteAllText(Path.Combine(root, ".gitignore"), "ignored.txt\n");
            File.WriteAllText(Path.Combine(root, "tracked.txt"), "tracked\n");
            File.WriteAllText(Path.Combine(root, "untracked.txt"), "untracked\n");
            File.WriteAllText(Path.Combine(root, "ignored.txt"), "ignored\n");
            File.WriteAllText(Path.Combine(root, "deleted.txt"), "deleted\n");
            Directory.CreateDirectory(Path.Combine(root, "docs", "evidence"));
            Directory.CreateDirectory(Path.Combine(root, "src", "x", "obj"));
            Directory.CreateDirectory(Path.Combine(root, "a", "bin"));
            Directory.CreateDirectory(Path.Combine(root, "artifacts"));
            File.WriteAllText(Path.Combine(root, "docs", "evidence", "tracked.txt"), "excluded tracked\n");
            File.WriteAllText(Path.Combine(root, "src", "x", "obj", "nested.txt"), "excluded untracked\n");
            File.WriteAllText(Path.Combine(root, "a", "bin", "nested.txt"), "excluded untracked\n");
            File.WriteAllText(Path.Combine(root, "artifacts", "top.txt"), "excluded untracked\n");
            File.WriteAllText(Path.Combine(root, "sibling.txt"), "included\n");
            RunGit(root, "add", ".gitignore", "tracked.txt", "deleted.txt",
                "docs/evidence/tracked.txt");
            File.Delete(Path.Combine(root, "deleted.txt"));

            var files = EnumerateTextFiles(root, out var usedFolderWalk)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.False(usedFolderWalk, "A real repository must use git enumeration, not the folder walk.");
            Assert.Contains("tracked.txt", files);
            Assert.Contains("untracked.txt", files);
            Assert.Contains("sibling.txt", files);
            Assert.DoesNotContain("ignored.txt", files);
            Assert.DoesNotContain("deleted.txt", files);
            Assert.DoesNotContain("docs/evidence/tracked.txt", files);
            Assert.DoesNotContain("src/x/obj/nested.txt", files);
            Assert.DoesNotContain("a/bin/nested.txt", files);
            Assert.DoesNotContain("artifacts/top.txt", files);
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public void EnumerateTextFilesFallsBackToFolderWalkOutsideRepository()
    {
        var artifactRoot = Path.Combine(SourceTree.Root(), "artifacts");
        Directory.CreateDirectory(artifactRoot);
        var root = Path.Combine(artifactRoot, "podwin-version-pin-fallback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "fallback.txt"), "fallback\n");
            var files = EnumerateTextFiles(root, out var usedFolderWalk, forceGitOutsideRepository: true)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .ToArray();

            Assert.Contains("fallback.txt", files);
            Assert.True(usedFolderWalk, "The temp directory must force the folder-walk fallback.");
        }
        finally
        {
            DeleteTemporaryDirectory(root);
        }
    }

    [Fact]
    public void AllowlistPatternsFollowPreviousConstant()
    {
        var allowlist = BuildAllowlist("9.8.7");

        Assert.Contains(@"9\.8\.7", allowlist.Single(entry =>
            entry.File == "tools/Test-InstallLifecycleEvidenceGate.ps1").LinePattern);
        Assert.Contains(@"9\.8\.7", allowlist.Single(entry =>
            entry.File.Contains("listing-imports", StringComparison.Ordinal)).LinePattern);
        Assert.Contains(@"9\.8\.7\.0", allowlist.Single(entry =>
            entry.File == "tools/Test-InstallLifecycleEvidenceGate.ps1").LinePattern);
        Assert.DoesNotContain(@"1\.4\.1", string.Join("\n", allowlist.Select(entry => entry.LinePattern)));
    }

    [Fact]
    public void OnlyTheRecordOfAnOwnerActionMayBeAbsent()
    {
        var allowlist = BuildAllowlist(previous);

        var recorded = Assert.Single(allowlist, entry => entry.MayBeAbsent);
        Assert.Contains("listing-imports", recorded.File, StringComparison.Ordinal);
        Assert.Equal(0, ExpectedCount(recorded, fileExists: false));
        Assert.Equal(recorded.Count, ExpectedCount(recorded, fileExists: true));
        foreach (var entry in allowlist.Where(entry => !entry.MayBeAbsent))
        {
            Assert.Equal(entry.Count, ExpectedCount(entry, fileExists: false));
            Assert.Equal(entry.Count, ExpectedCount(entry, fileExists: true));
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

    private static void RunGit(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        RemoveInheritedGitEnvironment(start);
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start);
        Assert.NotNull(process);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
            try { process.WaitForExit(1_000); }
            catch (InvalidOperationException) { }
            Assert.Fail($"git {string.Join(" ", arguments)} timed out after 10 seconds.");
        }
        var error = stderr.GetAwaiter().GetResult();
        _ = stdout.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, $"git {string.Join(" ", arguments)} failed:\n{error}");
    }

    private static void RemoveInheritedGitEnvironment(ProcessStartInfo start)
    {
        foreach (var variable in gitEnvironmentVariables)
            start.Environment.Remove(variable);
    }

    private static void DeleteTemporaryDirectory(string root)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try
        {
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            foreach (var directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(directory, FileAttributes.Normal);
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }

        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }

        Assert.True(!Directory.Exists(root), $"temporary directory was not deleted: {root}");
    }

    internal static IReadOnlyList<string> EnumerateTextFiles(string root)
    {
        return EnumerateTextFiles(root, out _);
    }

    internal static IReadOnlyList<string> EnumerateTextFiles(string root, out bool usedFolderWalk)
    {
        return EnumerateTextFiles(root, out usedFolderWalk, forceGitOutsideRepository: false);
    }

    internal static IReadOnlyList<string> EnumerateTextFiles(
        string root,
        out bool usedFolderWalk,
        bool forceGitOutsideRepository)
    {
        usedFolderWalk = false;
        try
        {
            var start = new ProcessStartInfo("git")
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            RemoveInheritedGitEnvironment(start);
            if (forceGitOutsideRepository)
            {
                var parent = Path.GetDirectoryName(Path.GetFullPath(root));
                if (!string.IsNullOrEmpty(parent))
                    start.Environment["GIT_CEILING_DIRECTORIES"] = parent;
            }
            start.ArgumentList.Add("ls-files");
            start.ArgumentList.Add("-z");
            start.ArgumentList.Add("--cached");
            start.ArgumentList.Add("--others");
            start.ArgumentList.Add("--exclude-standard");

            using var process = Process.Start(start);
            if (process is null)
            {
                usedFolderWalk = true;
                return TextFiles(root).ToArray();
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                }
                usedFolderWalk = true;
                return TextFiles(root).ToArray();
            }

            var output = stdout.GetAwaiter().GetResult();
            _ = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                usedFolderWalk = true;
                return TextFiles(root).ToArray();
            }

            var fullRoot = Path.GetFullPath(root);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = entry.Replace('/', '\\');
                var fullPath = Path.GetFullPath(Path.Combine(fullRoot, normalized));
                if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!File.Exists(fullPath))
                    continue;

                var relative = Path.GetRelativePath(fullRoot, fullPath).Replace('\\', '/');
                var relativeSegments = relative.Split('/');
                var directorySegments = relativeSegments.Take(relativeSegments.Length - 1);
                if (directorySegments.Any(segment =>
                    excludedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase)))
                    continue;

                var extension = Path.GetExtension(fullPath);
                if (extension.Length == 0 && Path.GetFileName(fullPath).StartsWith('.'))
                    extension = Path.GetFileName(fullPath);
                if (textExtensions.Contains(extension))
                    files.Add(fullPath);
            }

            return files.ToArray();
        }
        catch (Win32Exception)
        {
            usedFolderWalk = true;
            return TextFiles(root).ToArray();
        }
        catch (InvalidOperationException)
        {
            usedFolderWalk = true;
            return TextFiles(root).ToArray();
        }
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
