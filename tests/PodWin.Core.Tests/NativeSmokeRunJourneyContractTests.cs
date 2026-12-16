using System.Reflection;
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

    [Fact]
    public void EveryScenarioIsPairedWithTheS6aFixtureOutcomeIdAndLink()
    {
        var table = FixtureTable();
        var scenarios = ParseScenarios(Script());

        Assert.Equal(
            honestOutcomes.Select(outcome => outcome.Reference),
            scenarios.Select(scenario => ReferenceOf(scenario.Image)));
        Assert.Equal(scenarios.Length, scenarios.Select(scenario => scenario.Name).Distinct().Count());
        Assert.All(scenarios, scenario =>
        {
            string reference = ReferenceOf(scenario.Image);
            var (outcome, failure, hasId) = table[reference];
            var (title, messages) = ExpectedKeys(outcome, failure);

            Assert.True(hasId == scenario.Id, $"{scenario.Name}: Id expectation {scenario.Id} contradicts the S6a fixture ({hasId}).");
            Assert.True(
                (reference == NativeSmokeRuntime.RunLoopbackReference) == scenario.Link,
                $"{scenario.Name}: Link expectation {scenario.Link} contradicts the S6a fixture.");
            Assert.True(scenario.Texts.Contains(title), $"{scenario.Name} must assert its outcome title {title}.");
            Assert.All(scenario.Texts.Where(text => text != title), text => Assert.True(
                messages.Contains(text), $"{scenario.Name} asserts {text}, which is not its outcome message."));
            Assert.True(
                (scenario.Port is not null) == (reference is NativeSmokeRuntime.RunLoopbackReference or NativeSmokeRuntime.RunWildcardReference),
                $"{scenario.Name}: only the loopback and wildcard scenarios publish a port.");
        });
    }

    [Fact]
    public void OutcomeAssertionKeepsItsKeyIdLinkAndForbiddenOfferChecksLive()
    {
        string body = FunctionBody(Script(), "Assert-ContainerRunOutcome");

        Assert.Contains("foreach ($key in $Scenario.Texts) {\r\n        if (-not $text.Contains((Get-ResourceValue $key))) { throw", body);
        Assert.Contains("if ([bool] ($text -match $idPattern) -ne [bool] $Scenario.Id) {", body);
        Assert.Contains("if ($hasLink -ne [bool] $Scenario.Link) { throw", body);
        Assert.Contains("foreach ($forbidden in 'Delete', 'Retry', 'Run again') {\r\n        if ($text.Contains($forbidden)) { throw", body);
    }

    [Fact]
    public void ScenarioLoopSetsTheFormOnEveryOpenAndProvesZeroEffectForEscAndCancel()
    {
        string script = Script();
        string loop = LoopBody(script);
        var steps = new[]
        {
            @"Initialize-ContainerRunForm \$scenario \$name",
            @"Invoke-Button 'ContainerRunReview'",
            @"Assert-ContainerRunReview \$scenario \$name",
            @"Send-Chord \(\[uint16\[\]\] @\(\)\) \(\[uint16\] 0x1B\)",
            @"Wait-ForUi \{ -not \(By-Id 'ContainerRunReviewDialog'\) \} 'Esc to close the review without effect'",
            @"Assert-ContainerRunCalls \$baseline 'Esc on the review'",
            @"Initialize-ContainerRunForm \$scenario \$name",
            @"Invoke-Button 'ContainerRunReview'",
            @"Invoke-Button 'CloseButton'",
            @"Wait-ForUi \{ -not \(By-Id 'ContainerRunReviewDialog'\) \} 'Cancel to close the review without effect'",
            @"Assert-ContainerRunCalls \$baseline 'Cancel on the review'",
            @"Initialize-ContainerRunForm \$scenario \$name",
            @"Send-Chord \(\[uint16\[\]\] @\(\)\) \(\[uint16\] 0x1B\)",
            @"Wait-ForUi \{ -not \(By-Id 'ContainerRunDialog'\) \} 'Esc to close the form without effect'",
            @"Assert-ContainerRunCalls \$baseline 'Esc on the form'",
            @"Initialize-ContainerRunForm \$scenario \$name",
            @"Invoke-Button 'ContainerRunReview'",
            @"Assert-ContainerRunReview \$scenario \$name",
            @"Invoke-Button 'PrimaryButton'",
            @"Assert-ContainerRunOutcome \$scenario",
            @"\$confirmed\+\+",
            @"\$baseline = Assert-ContainerRunDispatched \$confirmed "
        };
        var lines = loop.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).ToArray();
        int cursor = 0;
        foreach (string step in steps)
        {
            int found = Array.FindIndex(lines, cursor, line => Regex.IsMatch(line, @"^(?:\$null = )?" + step));
            Assert.True(found >= 0, $"The scenario loop is missing or misorders the step: {step}");
            cursor = found + 1;
        }

        string code = CodeOnly(script);
        Assert.Equal(1, Regex.Count(code, @"Invoke-Button 'PrimaryButton'"));
        Assert.Equal(2, Regex.Count(code, @"\[uint16\] 0x1B"));
        Assert.Equal(4, Regex.Count(loop, @"Initialize-ContainerRunForm \$scenario \$name"));
        Assert.Equal(1, Regex.Count(code, @"Open-ContainerRunDialog \$"));
        Assert.Contains("$name = 'smoke-' + ($scenario.Name -replace ' ', '-')", loop);

        string initialize = FunctionBody(script, "Initialize-ContainerRunForm");
        Assert.Contains("Open-ContainerRunDialog $Scenario.Image", initialize);
        Assert.Contains("SetValue($Name)", initialize);
        Assert.Contains("if ($Scenario.ContainsKey('Port')) { Set-ContainerRunPort $Scenario.Port }", initialize);
    }

    [Fact]
    public void ZeroEffectAssertionsReadTheSmokeTraceAndCountOnlyRunCalls()
    {
        string script = Script();
        string calls = FunctionBody(script, "Get-ContainerRunCalls");

        Assert.Contains("By-Id 'PageTitle'", calls);
        Assert.Contains(".Current.ItemStatus", calls);
        Assert.Contains("Test-UiElementUnavailable", calls);
        Assert.Contains("owned:run-", calls);
        Assert.Contains("owned:run-list", FunctionBody(script, "Assert-ContainerRunDispatched"));
        Assert.Contains("throw", FunctionBody(script, "Assert-ContainerRunCalls"));
        Assert.Contains("-ne $Baseline", FunctionBody(script, "Assert-ContainerRunCalls"));
        Assert.Contains("-ne $Confirmed", FunctionBody(script, "Assert-ContainerRunDispatched"));
        Assert.Contains("Start-Sleep -Milliseconds 500", FunctionBody(script, "Assert-ContainerRunCalls"));
        Assert.Contains("Invoke-Button 'ImageRunAction_' -Prefix -Popup", script);
    }

    [Fact]
    public void ReviewAssertionExpectsThePortTextOfItsScenario()
    {
        string review = FunctionBody(Script(), "Assert-ContainerRunReview");

        Assert.Contains("if ($Scenario.ContainsKey('Port'))", review);
        Assert.Contains("(Get-ResourceValue 'ContainerRunPortExplicit') -f $Scenario.Port, $Scenario.Port", review);
        Assert.Contains("Get-ResourceValue 'ContainerRunPortNone'", review);
        Assert.Contains("$Scenario.Image", review);
        Assert.Contains("$Name", review);
    }

    [Fact]
    public void ScriptNeverReadsAnOptionalScenarioKeyWithoutContainsKey()
    {
        string script = Script();
        var scenarios = ParseScenarios(script);
        string[] required = ["Name", "Image", "Id", "Link", "Texts"];
        string code = CodeOnly(script);

        Assert.Equal(["Port"], scenarios.Where(scenario => scenario.Port is not null).Select(_ => "Port").Distinct());
        Assert.All(Regex.Matches(code, @"\$[Ss]cenario\.(?<key>[A-Za-z]+)").Select(match => match.Groups["key"].Value).Distinct(),
            key => Assert.Contains(key, required.Append("Port").Append("ContainsKey")));
        foreach (string function in Regex.Matches(code, @"(?m)^function (?<name>[A-Za-z-]+)").Select(match => match.Groups["name"].Value))
        {
            string body = FunctionBody(script, function);
            if (Regex.IsMatch(body, @"\$[Ss]cenario\.Port\b"))
                Assert.True(body.Contains("ContainsKey('Port')", StringComparison.Ordinal),
                    $"{function} reads the optional Port key of a scenario without ContainsKey (strict-mode PropertyNotFound).");
        }
    }

    [Fact]
    public void EveryImageTheScriptNamesLivesUnderTheSyntheticPrefix()
    {
        string code = CodeOnly(Script());

        Assert.Equal(1, Regex.Count(code, @"\$prefix = 'example\.invalid/podwin/'"));
        Assert.All(Regex.Matches(code, @"Image = (?<image>[^;\r\n]+)").Select(match => match.Groups["image"].Value.Trim()),
            image => Assert.Matches(@"^""\$\{prefix\}run-[a-z-]+:fixture""$", image));
        // Any other registry-looking literal (host.tld/path) is a real reference, not the synthetic fixture.
        Assert.Equal(
            ["example.invalid/podwin/"],
            Regex.Matches(code, @"['""](?<ref>[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+/[^'""]*)['""]").Select(match => match.Groups["ref"].Value));
    }

    [Fact]
    public void JourneyScriptAndUserGuideKeepTheirBomAndTheScriptKeepsCrlf()
    {
        byte[] script = File.ReadAllBytes(RepoFilePath("tools", scriptName));
        byte[] guide = File.ReadAllBytes(RepoFilePath("docs", "user-guide.rst"));
        string text = Script();

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, script.Take(3));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, guide.Take(3));
        Assert.DoesNotMatch(@"(?<!\r)\n", text);
    }

    [Fact]
    public void RunDocsDoNotClaimStoreAvailabilityBeyondTheNotAvailableYetStatement()
    {
        foreach (string text in new[] { Flat(GuideSection()), Flat(ConfigurationSection()) })
        {
            Assert.Equal(
                Regex.Count(text, "Microsoft Store"),
                Regex.Count(text, "not available in Microsoft Store builds yet"));
            Assert.DoesNotMatch(@"(?i)\b(works|ships|shipped|released|live|today)\b", text);
        }
    }

    [Fact]
    public void RunGuideDescribesTheReviewAndTheLoopbackRequestHonestly()
    {
        string guide = Flat(GuideSection());
        string configuration = Flat(ConfigurationSection());

        Assert.Contains("The review names the image and its ID, the session, the container name", guide);
        Assert.DoesNotContain("full ID", guide);
        Assert.DoesNotContain("describes the behavior being qualified", guide);
        Assert.DoesNotContain("not from other computers", guide);
        Assert.Contains("asks for the port to be bound to ``127.0.0.1`` only", guide);
        Assert.DoesNotMatch(@"(?i)\bguarantee", guide + configuration);
    }

    [Theory]
    [InlineData("user-guide.rst")]
    [InlineData("run-configuration.rst")]
    public void EverySectionTitleInTheRunDocsFollowsABlankLine(string file)
    {
        var lines = ReadRepoFile("docs", file).ReplaceLineEndings("\n").Split('\n');
        var swallowed = Enumerable.Range(1, lines.Length - 2)
            .Where(index => lines[index].Length > 0 && !Regex.IsMatch(lines[index], @"^([-=~^])\1{3,}$") &&
                Regex.IsMatch(lines[index + 1], @"^([-=~^])\1{3,}$") && lines[index + 1].Length >= lines[index].Length &&
                lines[index - 1].Length > 0)
            .Select(index => $"{file}:{index + 1} '{lines[index]}'")
            .ToArray();

        Assert.True(swallowed.Length == 0, "Section titles not preceded by a blank line: " + string.Join("; ", swallowed));
    }

    private sealed record ScenarioRow(string Name, string Image, bool Id, bool Link, int? Port, string[] Texts);

    private static Dictionary<string, (OrdinaryContainerRunOutcome Outcome, OrdinaryContainerRunFailure Failure, bool HasId)> FixtureTable()
    {
        var method = typeof(NativeSmokeRuntimeTests).GetMethod("ContainerRunScenarioYieldsTheExactResultOfTheRealExecutor")!;
        return method.GetCustomAttributes<InlineDataAttribute>()
            .Select(attribute => attribute.GetData(method).Single())
            .ToDictionary(
                row => (string)row[0],
                row => ((OrdinaryContainerRunOutcome)row[1], (OrdinaryContainerRunFailure)row[2], (bool)row[3]));
    }

    private static (string Title, string[] Messages) ExpectedKeys(OrdinaryContainerRunOutcome outcome, OrdinaryContainerRunFailure failure) =>
        (outcome, failure) switch
        {
            (OrdinaryContainerRunOutcome.Running, _) => ("ContainerRunOutcomeRunningTitle", ["ContainerRunOutcomeRunningMessage"]),
            (OrdinaryContainerRunOutcome.ExitedQuickly, _) => ("ContainerRunOutcomeExitedQuicklyTitle",
                ["ContainerRunOutcomeExitedQuicklyMessage", "ContainerRunOutcomeExitedQuicklyCodeMessage"]),
            (OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.NameConflict) =>
                ("ContainerRunOutcomeCreateFailedTitle", ["ContainerRunOutcomeCreateNameConflictMessage"]),
            (OrdinaryContainerRunOutcome.CreatedStartFailed, _) =>
                ("ContainerRunOutcomeCreatedStartFailedTitle", ["ContainerRunOutcomeCreatedStartFailedMessage"]),
            (OrdinaryContainerRunOutcome.Unknown, _) => ("ContainerRunOutcomeUnknownTitle", ["ContainerRunOutcomeUnknownMessage"]),
            (OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.Unclassified) =>
                ("ContainerRunOutcomeRefusedTitle", ["ContainerRunOutcomeRefusedUnclassifiedMessage"]),
            (OrdinaryContainerRunOutcome.ImageChanged, _) =>
                ("ContainerRunOutcomeImageChangedTitle", ["ContainerRunOutcomeImageChangedMessage"]),
            _ => throw new InvalidOperationException($"No journey scenario drives {outcome}/{failure}.")
        };

    private static string ReferenceOf(string image) =>
        syntheticReferences.Single(reference => reference.EndsWith("/" + image, StringComparison.Ordinal));

    private static ScenarioRow[] ParseScenarios(string script)
    {
        string block = Regex.Match(script, @"\$scenarios = @\((?<body>.*?)\r?\n    \)", RegexOptions.Singleline).Groups["body"].Value;
        return Regex.Matches(block, @"@\{(?<entry>(?:\$\{prefix\}|[^}])*)\}").Select(match =>
        {
            string entry = match.Groups["entry"].Value;
            string Required(string pattern) => Regex.Match(entry, pattern) is { Success: true } found
                ? found.Groups[1].Value
                : throw new Xunit.Sdk.XunitException($"Scenario entry does not match {pattern}: {entry.Trim()}");
            var port = Regex.Match(entry, @"Port = (\d+)");
            return new ScenarioRow(
                Required(@"Name = '([^']+)'"),
                Required(@"Image = ""\$\{prefix\}(run-[a-z-]+:fixture)"""),
                Required(@"Id = \$(true|false)") == "true",
                Required(@"Link = \$(true|false)") == "true",
                port.Success ? int.Parse(port.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null,
                Regex.Matches(Required(@"Texts = ((?:'[A-Za-z]+'(?:,\s*)?)+)"), @"'([A-Za-z]+)'")
                    .Select(item => item.Groups[1].Value).ToArray());
        }).ToArray();
    }

    private static string FunctionBody(string script, string name)
    {
        var match = Regex.Match(script, @"(?ms)^function " + Regex.Escape(name) + @"\b.*?^}", RegexOptions.None);
        Assert.True(match.Success, $"Missing function {name}.");
        return match.Value;
    }

    private static string LoopBody(string script)
    {
        var match = Regex.Match(script, @"(?ms)^    foreach \(\$scenario in \$scenarios\) \{(?<body>.*?)^    \}");
        Assert.True(match.Success, "Missing the scenario loop.");
        return match.Groups["body"].Value;
    }

    private static string CodeOnly(string script) => string.Join('\n', script.ReplaceLineEndings("\n").Split('\n')
        .Where(line => !line.TrimStart().StartsWith('#')));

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
