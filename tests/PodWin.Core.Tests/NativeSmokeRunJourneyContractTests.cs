using System.Text.RegularExpressions;
using PodWin.App;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeRunJourneyContractTests
{
    private const string scriptName = "Test-Startup.ContainerRun.ps1";
    private const string guideTitle = "Run an image as a container";
    private const string configurationTitle = "Ordinary Run review";

    private static readonly string[] syntheticReferences =
    [
        NativeSmokeRuntime.RunRunningReference, NativeSmokeRuntime.RunLoopbackReference,
        NativeSmokeRuntime.RunWildcardReference, NativeSmokeRuntime.RunQuickExitReference,
        NativeSmokeRuntime.RunNameConflictReference, NativeSmokeRuntime.RunPortConflictReference,
        NativeSmokeRuntime.RunStartFailureReference, NativeSmokeRuntime.RunSessionLostReference,
        NativeSmokeRuntime.RunListFailureReference, NativeSmokeRuntime.RunImageChangedReference,
        NativeSmokeRuntime.RunImageMissingReference
    ];

    // The honest-state list: one scenario image each, and the exact resource strings that state the outcome.
    private static readonly (string Reference, string[] Keys)[] honestOutcomes =
    [
        (NativeSmokeRuntime.RunRunningReference, ["ContainerRunOutcomeRunningTitle"]),
        (NativeSmokeRuntime.RunLoopbackReference, ["ContainerRunResultOpenInBrowser"]),
        (NativeSmokeRuntime.RunWildcardReference, ["ContainerRunOutcomeRunningTitle"]),
        (NativeSmokeRuntime.RunQuickExitReference, ["ContainerRunOutcomeExitedQuicklyTitle"]),
        (NativeSmokeRuntime.RunNameConflictReference, ["ContainerRunOutcomeCreateNameConflictMessage"]),
        (NativeSmokeRuntime.RunPortConflictReference,
            ["ContainerRunOutcomeCreatedStartFailedTitle", "ContainerRunOutcomeContainerId"]),
        (NativeSmokeRuntime.RunSessionLostReference, ["ContainerRunOutcomeUnknownTitle"]),
        (NativeSmokeRuntime.RunListFailureReference, ["ContainerRunOutcomeRefusedTitle"]),
        (NativeSmokeRuntime.RunImageChangedReference, ["ContainerRunOutcomeImageChangedTitle"])
    ];

    [Fact]
    public void ScriptDefinesTheJourneyEntryPoint()
    {
        string script = Script();

        Assert.Contains("function Assert-ContainerRun {", script);
        Assert.Contains("Send-Chord", script);
        Assert.Contains("ContainerRunReviewDialog", script);
    }

    [Fact]
    public void EveryAutomationIdTheScriptUsesExistsInTheApp()
    {
        string script = Script();
        string app = AppSource();
        var ids = Regex.Matches(script, @"(?:By-Id|By-IdPrefix|Invoke-Button)\s+'(?<id>[A-Za-z_]+)'")
            .Select(match => match.Groups["id"].Value)
            .Concat(Regex.Matches(script, @"StartsWith\('(?<id>[A-Za-z_]+)'")
                .Select(match => match.Groups["id"].Value))
            .Concat(Regex.Matches(script, @"foreach \(\$id in (?<list>'[^\r\n]+)\)")
                .SelectMany(match => Regex.Matches(match.Groups["list"].Value, @"'([A-Za-z]+)'")
                    .Select(item => item.Groups[1].Value)))
            .Distinct(StringComparer.Ordinal).ToArray();

        Assert.Contains("ContainerRunReview", ids);
        Assert.Contains("ImageRunAction_", ids);
        Assert.All(ids, id => Assert.True(
            app.Contains($"\"{id}\"", StringComparison.Ordinal) ||
            app.Contains($"AutomationId=\"{id}", StringComparison.Ordinal),
            $"Unknown AutomationId in the Run journey: {id}"));
    }

    [Fact]
    public void ScriptNeverInvokesAWslWslcDockerOrExternalProgram()
    {
        string script = Script();
        var code = string.Join('\n', script.ReplaceLineEndings("\n").Split('\n')
            .Where(line => !line.TrimStart().StartsWith('#')));

        Assert.DoesNotMatch(@"(?i)(?<![\w.-])(wsl|wslc|docker|podman)(\.exe)?(?![\w.-])", code);
        Assert.DoesNotMatch(@"(?i)\b(Start-Process|Invoke-Expression|Invoke-WebRequest|Invoke-RestMethod|iex)\b", code);
        Assert.DoesNotMatch(@"(?i)(Set-Content|Out-File|Add-Content|New-Item|Remove-Item)", code);
    }

    [Fact]
    public void ScriptNamesOnlySyntheticImagesThatTheSmokeFixtureOwns()
    {
        string script = Script();
        var named = Regex.Matches(script, @"run-[a-z-]+:fixture").Select(match => match.Value).Distinct().ToArray();
        var owned = syntheticReferences.Select(reference => reference[(reference.LastIndexOf('/') + 1)..]).ToArray();

        Assert.NotEmpty(named);
        Assert.All(named, name => Assert.Contains(name, owned));
        Assert.Contains("$prefix = 'example.invalid/podwin/'", script);
        Assert.DoesNotMatch(@"(?i)docker\.io|mcr\.microsoft\.com|ghcr\.io|quay\.io|library/|:latest", script);
    }

    [Fact]
    public void ScriptAssertsEveryHonestOutcomeWithItsExactResourceText()
    {
        string script = Script();
        string resources = ReadRepoFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw");

        Assert.All(honestOutcomes, outcome =>
        {
            Assert.Contains(outcome.Reference[(outcome.Reference.LastIndexOf('/') + 1)..], script);
            Assert.All(outcome.Keys, key =>
            {
                Assert.Contains($"'{key}'", script);
                Assert.Contains($"<data name=\"{key}\"", resources);
            });
        });
        Assert.Contains("ContainerRunOutcomeCreateFailedTitle", script);
        Assert.Contains("ContainerRunOutcomeImageChangedMessage", script);
        Assert.Contains("ContainerRunPortNone", script);
        Assert.Contains("ContainerRunConsentExplanation", script);
        foreach (string forbidden in new[] { "'Delete'", "'Retry'", "'Run again'" })
            Assert.Contains(forbidden, script);
        Assert.Contains("Esc to close the review without effect", script);
        Assert.Contains("Esc to close the form without effect", script);
        Assert.Contains("Cancel to close the review without effect", script);
    }

    [Fact]
    public void ScriptAndRunDocsUseStoreOnlyWording()
    {
        string wording = string.Join('\n', Script(), GuideSection(), ConfigurationSection());

        Assert.DoesNotMatch(@"(?i)velopack|\bdirect\b|installer|standalone|sideload|unpackaged|\.msix\b", wording);
    }

    [Fact]
    public void RunDocsStateTheHonestStoreStatusAndBoundaries()
    {
        string guide = Flat(GuideSection());
        string configuration = Flat(ConfigurationSection());

        foreach (string text in new[] { guide, configuration })
        {
            Assert.Contains("not available in Microsoft Store builds", text);
            Assert.Contains("never downloads", text);
            Assert.Contains("never deletes or retries", text);
            Assert.Contains("127.0.0.1", text);
        }
        Assert.Contains("exact-target review", guide);
        Assert.Contains("one per line", guide);
        Assert.Contains("no shell", guide);
        Assert.Contains("outcome unknown", guide);
        Assert.Contains("not been qualified on a real WSLc runtime", guide);
        Assert.DoesNotMatch(@"(?i)\.\. (figure|image)::|screenshot", guide + configuration);
        Assert.DoesNotMatch(@"(?i)\b(now|already|currently) available|will be available|coming soon|\bsoon\b|\bin 20\d\d\b|\bnext (release|version)\b",
            guide + configuration);
        Assert.Equal(
            Regex.Count(guide + configuration, @"\bavailable\b"),
            Regex.Count(guide + configuration, @"\bnot available\b"));
    }

    private static string Script() => ReadRepoFile("tools", scriptName);

    private static string GuideSection() => Section(ReadRepoFile("docs", "user-guide.rst"), guideTitle);

    private static string ConfigurationSection() =>
        Section(ReadRepoFile("docs", "run-configuration.rst"), configurationTitle);

    private static string Section(string rst, string title)
    {
        var lines = rst.ReplaceLineEndings("\n").Split('\n');
        int start = Array.FindIndex(lines, line => string.Equals(line, title, StringComparison.Ordinal));
        Assert.True(start >= 0, $"Missing docs section: {title}");
        int end = Enumerable.Range(start + 2, lines.Length - start - 2)
            .FirstOrDefault(index => index + 1 < lines.Length && lines[index].Length > 0 &&
                Regex.IsMatch(lines[index + 1], @"^([-=~^])\1{3,}$"), lines.Length);
        return string.Join('\n', lines[start..end]);
    }

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    private static string AppSource()
    {
        string src = Path.GetDirectoryName(Path.GetDirectoryName(RepoFilePath("src", "PodWin.App", "MainWindow.xaml.cs")))!;
        return string.Join('\n', Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".xaml", StringComparison.Ordinal) ||
                file.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(File.ReadAllText));
    }

    private static string ReadRepoFile(params string[] segments) => File.ReadAllText(RepoFilePath(segments));

    private static string RepoFilePath(params string[] segments)
    {
        string relative = Path.Combine(segments);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException($"Could not locate {relative} under {AppContext.BaseDirectory}.");
    }
}
