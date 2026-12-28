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
        NativeSmokeRuntime.RunImageMissingReference, NativeSmokeRuntime.RunRefreshFailedReference,
        NativeSmokeRuntime.RunCreateFailureReference, NativeSmokeRuntime.RunCreateLeftoverReference,
        NativeSmokeRuntime.RunCreateUnreadReference, NativeSmokeRuntime.RunShellReference
    ];

    // The honest-state list: one scenario image each, and the exact resource strings that state the outcome.
    private static readonly (string Reference, string[] Keys)[] honestOutcomes =
    [
        (NativeSmokeRuntime.RunRunningReference, ["ContainerRunOutcomeRunningTitle"]),
        (NativeSmokeRuntime.RunLoopbackReference, ["ContainerRunResultOpenInBrowser"]),
        (NativeSmokeRuntime.RunWildcardReference, ["ContainerRunOutcomeRunningTitle"]),
        (NativeSmokeRuntime.RunQuickExitReference, ["ContainerRunOutcomeExitedQuicklyTitle"]),
        (NativeSmokeRuntime.RunShellReference, ["ContainerRunArgumentsShellNote", "ContainerRunOutcomeExitedQuicklyZeroReason"]),
        (NativeSmokeRuntime.RunNameConflictReference, ["ContainerRunOutcomeCreateNameConflictMessage"]),
        (NativeSmokeRuntime.RunPortConflictReference,
            ["ContainerRunOutcomeCreatedStartFailedTitle", "ContainerRunOutcomeContainerId"]),
        (NativeSmokeRuntime.RunSessionLostReference, ["ContainerRunOutcomeUnknownTitle"]),
        (NativeSmokeRuntime.RunListFailureReference, ["ContainerRunOutcomeRefusedTitle"]),
        (NativeSmokeRuntime.RunImageChangedReference, ["ContainerRunOutcomeImageChangedTitle"]),
        (NativeSmokeRuntime.RunRefreshFailedReference, ["ContainerRunOutcomeRunningTitle", "OutcomeRefreshNeeded"]),
        (NativeSmokeRuntime.RunCreateFailureReference, ["ContainerRunOutcomeCreateFailedTitle", "ContainerRunOutcomeTraceNone"]),
        (NativeSmokeRuntime.RunCreateLeftoverReference,
            ["ContainerRunOutcomeMayBeCreatedTitle", "ContainerRunOutcomeTraceNew", "ContainerRunResultViewInContainers"]),
        (NativeSmokeRuntime.RunCreateUnreadReference, ["ContainerRunOutcomeCreateFailedTitle", "ContainerRunOutcomeTraceNotRead"])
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
        var ids = Regex.Matches(script, @"(?:By-Id|By-IdPrefix|Invoke-Button|Invoke-ContainerRunButton)\s+'(?<id>[A-Za-z_]+)'")
            .Select(match => match.Groups["id"].Value)
            .Concat(Regex.Matches(script, @"StartsWith\('(?<id>[A-Za-z_]+)'")
                .Select(match => match.Groups["id"].Value))
            .Concat(Regex.Matches(script, @"foreach \(\$id in (?<list>'[^\r\n]+)\)")
                .SelectMany(match => Regex.Matches(match.Groups["list"].Value, @"'([A-Za-z]+)'")
                    .Select(item => item.Groups[1].Value)))
            .Distinct(StringComparer.Ordinal).ToArray();

        Assert.Contains("ContainerRunReview", ids);
        Assert.Contains("ImageRunAction_", ids);
        // OutcomeBar names its button after the banner.
        Assert.Contains("SetAutomationId(RefreshButton, value + \"Refresh\")", app, StringComparison.Ordinal);
        Assert.All(ids.Select(id => Regex.Replace(id, "(?<=Outcome)Refresh$", "")), id => Assert.True(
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
        // The one place that names it is the text that the journey puts in the command box of the form (#407).
        const string commandText = "    $start = 'docker run'\n    Set-ContainerRunField 'ContainerRunCommandBox' \"$start ";
        Assert.Equal(1, Regex.Count(code, Regex.Escape(commandText)));
        // That text and the command with a hidden value start with it, and nothing else uses it.
        Assert.Equal(2, Regex.Count(code, @"\$start\b(?! = )"));
        code = code.Replace(commandText, "", StringComparison.Ordinal);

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
    public void ScriptAndRunDocsAvoidRetiredDistributionWording()
    {
        string wording = string.Join('\n', Script(), GuideSection(), ConfigurationSection());

        Assert.DoesNotMatch(@"(?i)velopack|installer|standalone|sideload|unpackaged|\.msix\b", wording);
    }

    [Fact]
    public void RunDocsStateProductionAvailabilityAndTheBoundariesOfTheForm()
    {
        string guide = Flat(GuideSection());
        string configuration = Flat(ConfigurationSection());
        string configurationDoc = Flat(ReadRepoFile("docs", "run-configuration.rst"));

        foreach (string text in new[] { guide, configuration })
        {
            Assert.Contains("never downloads", text);
            Assert.Contains("never deletes or retries", text);
            Assert.Contains("127.0.0.1", text);
            Assert.DoesNotContain("not available in Microsoft Store builds", text);
            Assert.DoesNotContain("not been qualified", text);
        }
        Assert.Contains("**Run…** is in an image's menu while your PodWin session is connected.", guide);
        Assert.Contains("production flow", configurationDoc);
        Assert.Contains("exact-target review", guide);
        Assert.Contains("The form starts with the container name, the arguments and one published port.", guide);
        Assert.Contains("Run has no TTY, standard input, entry point, user, label, CPU or memory limit", guide);
        Assert.Contains("outcome unknown", guide);
        Assert.Contains("CapabilityUnavailable", configurationDoc);
        Assert.Contains("specific consent", configurationDoc);
        Assert.Contains("exact-session revalidation", configurationDoc);
        Assert.DoesNotMatch(@"(?i)\.\. (figure|image)::|screenshot", guide + configuration);
        Assert.DoesNotMatch(@"(?i)will be available|coming soon|\bsoon\b|\bin 20\d\d\b|\bnext (release|version)\b",
            guide + configuration);
    }

    // The numbers that the docs state are the numbers of the code, so a limit can't move without the docs.
    [Fact]
    public void RunDocsStateTheLimitsOfTheCodeAndEveryGroupOfTheForm()
    {
        string guide = Flat(GuideSection());
        string configurationDoc = Flat(ReadRepoFile("docs", "run-configuration.rst"));

        Assert.Equal(10, OrdinaryContainerRunPlan.MaximumPorts);
        Assert.Equal(50, OrdinaryContainerRunPlan.MaximumEnvironmentValues);
        Assert.Equal(10, OrdinaryContainerRunPlan.MaximumMounts);
        Assert.Equal(50, PodWin.Presentation.RunPresetLimits.MaximumPresets);
        Assert.Contains("Publish up to ten ports in all.", guide);
        Assert.Contains("Set up to 50 names and values.", guide);
        Assert.Contains("Share up to ten Windows folders and named volumes", guide);
        Assert.Contains("You can keep up to 50.", guide);
        Assert.Contains("up to ten TCP ports bound to ``127.0.0.1``", configurationDoc);
        Assert.Contains("up to 50 environment values, up to ten Windows folders and named volumes", configurationDoc);
        Assert.Contains("It holds up to 50 presets with unique names of 1 to 64 characters", configurationDoc);
        foreach (string group in new[] { "More ports", "Environment values", "Folders and volumes", "Advanced", "Presets" })
            Assert.Contains($"* **{group}:**", GuideSection(), StringComparison.Ordinal);
        foreach (string heading in new[]
        {
            "How a Run reaches WSLc", "Environment values and secrets", "Windows folders and volumes", "Host ports",
            "Run presets", "Filling in the form from code"
        })
            Assert.Contains($"\n{heading}\n{new string('-', heading.Length)}\n",
                ReadRepoFile("docs", "run-configuration.rst").ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheGuideAndTheDevelopmentGuideDescribeWhereRunPresetsLiveWhatRestartNeedsAndWhatTheJourneyProves()
    {
        string guide = Flat(ReadRepoFile("docs", "user-guide.rst"));
        string development = Flat(ReadRepoFile("docs", "development.rst"));

        Assert.Contains(
            "Your saved Run presets are there too, in ``run-presets.json``. A preset holds a hidden value only if you chose to " +
            "save it, and Windows encrypts that value for your account on this PC.", guide);
        Assert.Contains("**WSLc 3.1.0 or later:** A restart policy for Run needs it on the WSLc client and in the installed runtime.", guide);
        Assert.Contains("A restart policy can't be changed after the container is created", guide);
        Assert.Equal("run-presets.json", PodWin.Presentation.JsonRunPresetStore.FileName);
        Assert.Equal("3.1.0", OrdinaryRunRouter.CliRouteMinimumVersion.ToString(3));
        Assert.Contains("``-ContainerRun`` launches ``--native-smoke-container-run``", development);
        Assert.Contains("It never prints that value.", development);
        Assert.Contains("It rejects ``-Maximize``.", development);
        Assert.Contains("if ($ContainerRun -and $Maximize) { throw 'ContainerRun cannot be combined with Maximize.' }",
            Flat(File.ReadAllText(HarnessSource.SourceEntry)));
    }

    [Fact]
    public void RunDocsPinArgumentGrammar()
    {
        string guide = Flat(GuideSection());
        string configuration = Flat(ConfigurationSection());
        string configurationDoc = Flat(ReadRepoFile("docs", "run-configuration.rst"));

        Assert.Contains("Arguments are one per line, with no shell.", guide);
        Assert.Contains("Never join argv into shell text.", configurationDoc);
        Assert.Contains("The form takes a container name, one argv element per line", configuration);
    }

    [Fact]
    public void RunDocsPinClientAdmissionAndRuntimeCapabilityFloors()
    {
        string configuration = Flat(ReadRepoFile("docs", "run-configuration.rst"));

        Assert.Contains(
            "Ordinary Run admission composes ``BuildPreview``, preserves all of its errors, and requires an observed " +
            "WSLc client 3.0.3 or later. The production flow turns that validated plan into an operation under the held SDK " +
            "owner, through the SDK or, for a restart policy, through the WSLc command line, only after specific consent and " +
            "exact-session revalidation. The runtime capability gate requires a " +
            "recognized x64 or Arm64 architecture, a Direct or Store channel, Windows 11 build 26100 or later, " +
            $"exact SDK {WslcSdk.PackageVersion}, and an installed WSLc runtime at version 3.0.3 or later. On Windows builds 26100 and " +
            "26200, that gate requires installed runtime 3.0.5 or later. Newer client and Windows versions do not " +
            "block this policy check. A capability refusal produces ``CapabilityUnavailable`` before any native " +
            "create call.",
            configuration);
    }

    [Fact]
    public void EveryScenarioIsPairedWithTheS6aFixtureOutcomeIdAndLink()
    {
        var table = FixtureTable();
        var scenarios = ParseScenarios(Script());

        Assert.Equal(
            honestOutcomes.Select(outcome => outcome.Reference),
            scenarios.Select(scenario => ReferenceOf(scenario.Image)).Distinct());
        Assert.Equal(["shell image", "shell image with arguments"], scenarios
            .Where(scenario => ReferenceOf(scenario.Image) == NativeSmokeRuntime.RunShellReference).Select(scenario => scenario.Name));
        Assert.Equal(scenarios.Length, scenarios.Select(scenario => scenario.Name).Distinct().Count());
        Assert.All(scenarios, scenario =>
        {
            string reference = ReferenceOf(scenario.Image);
            // The shell image is the one that a scenario also runs with arguments, and then it keeps running.
            var (outcome, failure, hasId) = scenario.Name == "shell image with arguments"
                ? (OrdinaryContainerRunOutcome.Running, OrdinaryContainerRunFailure.None, true)
                : table[reference];
            var (title, messages) = reference == NativeSmokeRuntime.RunCreateLeftoverReference
                ? ("ContainerRunOutcomeMayBeCreatedTitle",
                    ["ContainerRunOutcomeCreateReportedErrorMessage", "ContainerRunOutcomeTraceNew", "ContainerRunResultViewInContainers"])
                : ExpectedKeys(outcome, failure);

            Assert.True(hasId == scenario.Id, $"{scenario.Name}: Id expectation {scenario.Id} contradicts the S6a fixture ({hasId}).");
            Assert.True(
                (reference == NativeSmokeRuntime.RunLoopbackReference) == scenario.Link,
                $"{scenario.Name}: Link expectation {scenario.Link} contradicts the S6a fixture.");
            Assert.True(scenario.Texts.Contains(title), $"{scenario.Name} must assert its outcome title {title}.");
            Assert.All(scenario.Texts.Where(text => text != title), text => Assert.True(
                messages.Contains(text) || reference == NativeSmokeRuntime.RunRefreshFailedReference && text == "OutcomeRefreshNeeded" ||
                    scenario.Name == "shell image" && text == "ContainerRunOutcomeExitedQuicklyZeroReason",
                $"{scenario.Name} asserts {text}, which is not its outcome message."));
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
            @"if \(\$scenario\.Name -eq 'loopback link'\) \{ Assert-ContainerRunArgumentsField \}",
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
        Assert.Equal(1, Regex.Count(loop, @"Invoke-Button 'PrimaryButton'"));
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
            key => Assert.Contains(key, required.Append("Port").Append("Arguments").Append("ContainsKey")));
        foreach (string function in Regex.Matches(code, @"(?m)^function (?<name>[A-Za-z-]+)").Select(match => match.Groups["name"].Value))
        {
            string body = FunctionBody(script, function);
            if (Regex.IsMatch(body, @"\$[Ss]cenario\.Arguments\b"))
                Assert.True(body.Contains("ContainsKey('Arguments')", StringComparison.Ordinal),
                    $"{function} reads the optional Arguments key of a scenario without ContainsKey (strict-mode PropertyNotFound).");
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
    public void RunDocsDoNotClaimRealHostOrAccessibilityQualification()
    {
        foreach (string text in new[] { Flat(GuideSection()), Flat(ConfigurationSection()) })
        {
            Assert.DoesNotMatch(@"(?i)\b(real.host|real WSLc|Narrator|qualified physically|works on ARM64)\b", text);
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
        Assert.Contains("A published port is TCP and bound to ``127.0.0.1``, so only this PC can reach it.", guide);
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
            (OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.Unclassified) =>
                ("ContainerRunOutcomeCreateFailedTitle", ["ContainerRunOutcomeCreateFailedMessage",
                    "ContainerRunOutcomeTraceNone", "ContainerRunOutcomeTraceNotRead"]),
            (OrdinaryContainerRunOutcome.CreatedStartFailed, _) =>
                ("ContainerRunOutcomeCreatedStartFailedTitle", ["ContainerRunOutcomeCreatedStartFailedMessage"]),
            (OrdinaryContainerRunOutcome.Unknown, _) => ("ContainerRunOutcomeUnknownTitle", ["ContainerRunOutcomeUnknownMessage"]),
            (OrdinaryContainerRunOutcome.Refused, OrdinaryContainerRunFailure.Unclassified) =>
                ("ContainerRunOutcomeRefusedTitle", ["ContainerRunOutcomeRefusedUnclassifiedMessage"]),
            (OrdinaryContainerRunOutcome.ImageChanged, _) =>
                ("ContainerRunOutcomeImageChangedTitle", ["ContainerRunOutcomeImageChangedMessage"]),
            _ => throw new InvalidOperationException($"No journey scenario drives {outcome}/{failure}.")
        };

    [Fact]
    public void ContainerRunSwitchIsDispatchedOnlyWithTheExactLaunchArgumentAndEntryPoint()
    {
        string startup = File.ReadAllText(HarnessSource.SourceEntry).ReplaceLineEndings("\n");

        Assert.Contains("    [switch] $ContainerRun,\n", startup, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(startup,
            @"(?m)^    if \(\$ContainerRun\) \{ \$startInfo\.Arguments = '" + Regex.Escape(NativeSmokeRuntime.ContainerRunArgument) + @"' \}$"));
        Assert.Equal(1, Regex.Count(startup, @"\bAssert-ContainerRun\b"));
        Assert.Contains(
            "if ($ContainerRun) { $phase = 'synthetic log viewer' Assert-LogViewer $phase = 'synthetic container run' Assert-ContainerRun $phase = 'synthetic log viewer from a failed Run' Assert-LogViewerFromRun return }",
            Flat(startup), StringComparison.Ordinal);
        // The app accepts the argument alone, so the resolver must refuse -UnknownArchitecture before any journey runs.
        Assert.Contains(
            "if ($boundScenarios -contains 'ContainerRun' -and $BoundParameters.ContainsKey('UnknownArchitecture')) { throw 'Invalid native smoke scenario combination: -ContainerRun -UnknownArchitecture.' }",
            Flat(startup), StringComparison.Ordinal);
    }

    [Fact]
    public void WorkflowRunsTheContainerRunJourneyOnlyInTheDispatchOnlyNativeSmokeJob()
    {
        string workflow = ReadRepoFile(".github", "workflows", "build-and-test.yml").ReplaceLineEndings("\n");
        var job = Regex.Match(workflow, @"(?ms)^  native-smoke:\n.*?(?=^  [a-z-]+:\n|\z)").Value;

        // Only the job header (before steps:) counts; a step-level if must not satisfy the dispatch-only gate.
        string header = job[..job.IndexOf("\n    steps:\n", StringComparison.Ordinal)];
        Assert.Matches(@"(?m)^    if: github\.event_name == 'workflow_dispatch'$", header);
        Assert.Equal(1, Regex.Count(workflow, "ContainerRun"));
        Assert.Equal(1, Regex.Count(job, @"(?m)^\s+'-ContainerRun'$"));
        Assert.Equal(Regex.Count(workflow, @"Test-Startup\.ps1"), Regex.Count(job, @"Test-Startup\.ps1"));
    }

    [Fact]
    public void ContainerRunIsTheLastScenarioInTheWorkflowListBecauseItHasNeverRunNatively()
    {
        string workflow = ReadRepoFile(".github", "workflows", "build-and-test.yml").ReplaceLineEndings("\n");
        var list = Regex.Match(workflow, @"\$scenarios = @\(\n(?<items>(?:\s+'-[A-Za-z0-9]+'\n)+)\s+\)").Groups["items"].Value;
        var items = Regex.Matches(list, @"'(-[A-Za-z0-9]+)'").Select(match => match.Groups[1].Value).ToArray();

        Assert.NotEmpty(items);
        Assert.Equal("-ContainerRun", items[^1]);
        Assert.Equal(1, items.Count(item => item == "-ContainerRun"));
        Assert.Contains("-UnknownArchitecture", items);
    }

    [Fact]
    public async Task ContainerRunValidationRejectsIncompatibleModifiersAndPreservesWorkflowCombinations()
    {
        string startupPath = HarnessSource.SourceEntry.Replace("'", "''");
        string workflowPath = Path.Combine(SourceTree.Root(), ".github", "workflows",
            "build-and-test.yml").Replace("'", "''");
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-validation-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, $$"""
            $startupTokens = $null
            $startupErrors = $null
            $startupAst = [System.Management.Automation.Language.Parser]::ParseFile(
                '{{startupPath}}', [ref]$startupTokens, [ref]$startupErrors)
            if ($startupErrors.Count -ne 0) { throw ($startupErrors | Out-String) }
            $resolver = @($startupAst.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Resolve-NativeSmokeScenario'
            }, $true))
            if ($resolver.Count -ne 1) { throw "Expected one Resolve-NativeSmokeScenario AST, found $($resolver.Count)." }
            . ([scriptblock]::Create($resolver[0].Extent.Text))

            function Invoke-Resolver([string[]] $Names) {
                $bound = @{}
                foreach ($name in $Names) { $bound[$name] = $true }
                Resolve-NativeSmokeScenario $bound
            }

            function Assert-Rejected([string[]] $Names, [string] $Expected) {
                try {
                    $null = Invoke-Resolver $Names
                }
                catch {
                    if ($_.Exception.Message -ne $Expected) {
                        throw "Wrong validation for $($Names -join ','): $($_.Exception.Message)"
                    }
                    return
                }
                throw "Validation unexpectedly accepted: $($Names -join ',')"
            }

            Assert-Rejected -Names @('ContainerRun', 'RightToLeft') `
                -Expected 'Invalid native smoke scenario combination: -ContainerRun -RightToLeft.'
            Assert-Rejected -Names @('ContainerRun', 'Language') `
                -Expected 'Invalid native smoke scenario combination: -ContainerRun -Language.'
            Assert-Rejected -Names @('ContainerRun', 'UnknownArchitecture') `
                -Expected 'Invalid native smoke scenario combination: -ContainerRun -UnknownArchitecture.'
            Assert-Rejected -Names @('SandboxDestinations', 'UnknownArchitecture') `
                -Expected 'Invalid native smoke scenario combination: -SandboxDestinations -UnknownArchitecture.'
            Assert-Rejected -Names @('SandboxDestinations', 'RightToLeft') `
                -Expected 'Invalid native smoke scenario combination: -SandboxDestinations -RightToLeft.'
            Assert-Rejected -Names @('SandboxDestinations', 'Language') `
                -Expected 'Invalid native smoke scenario combination: -SandboxDestinations -Language.'

            $sandboxDestinations = Invoke-Resolver @('SandboxDestinations')
            if ($sandboxDestinations -ne 'SandboxDestinations') {
                throw "SandboxDestinations default resolution returned '$sandboxDestinations'."
            }

            $workflow = Get-Content -LiteralPath '{{workflowPath}}' -Raw
            $scenarioList = [regex]::Match($workflow,
                '(?ms)^\s*\$scenarios\s*=\s*@\((?<body>.*?)^\s*\)')
            if (-not $scenarioList.Success) { throw 'Could not parse the workflow scenario list.' }
            $scenarios = @([regex]::Matches(
                $scenarioList.Groups['body'].Value, "'-(?<name>[A-Za-z0-9]+)'") |
                ForEach-Object { $_.Groups['name'].Value })
            if ($scenarios.Count -eq 0) { throw 'The workflow scenario list was empty.' }

            $evidenceList = [regex]::Match($workflow,
                '(?ms)\$scenario\s+-in\s+@\((?<body>.*?)\)')
            if (-not $evidenceList.Success) { throw 'Could not parse the workflow evidence scenarios.' }
            $evidenceScenarios = @([regex]::Matches(
                $evidenceList.Groups['body'].Value, "'-(?<name>[A-Za-z0-9]+)'") |
                ForEach-Object { $_.Groups['name'].Value })

            $validCombinations = 0
            foreach ($scenario in $scenarios) {
                $names = @('Executable', 'FailureRecordPath', $scenario)
                if ($evidenceScenarios -contains $scenario) { $names += 'EvidenceDirectory' }
                $null = Invoke-Resolver $names
                $validCombinations++
            }

            $combinedList = [regex]::Match($workflow,
                '(?ms)^\s*\$combinedScenarios\s*=\s*@\((?<body>.*?)^\s*\)')
            if (-not $combinedList.Success) { throw 'Could not parse the workflow combined scenario list.' }
            $combinedEntries = [regex]::Matches(
                $combinedList.Groups['body'].Value,
                "(?m)^\s*\[pscustomobject\]@\{[^\r\n]+")
            if ($combinedEntries.Count -eq 0) { throw 'The workflow combined scenario list was empty.' }
            foreach ($entry in $combinedEntries) {
                $argsMatch = [regex]::Match(
                    $entry.Value,
                    "Arguments = @\((?<args>[^)]*)\)")
                if (-not $argsMatch.Success) { continue }
                $argumentNames = @([regex]::Matches(
                    $argsMatch.Groups['args'].Value,
                    "'-(?<name>[A-Za-z0-9]+)'") |
                    ForEach-Object { $_.Groups['name'].Value })
                $names = @('Executable', 'FailureRecordPath') + $argumentNames
                $null = Invoke-Resolver $names
                $validCombinations++
            }

            if ($combinedEntries.Count -lt 10) {
                throw "Expected at least 10 combined workflow scenarios, found $($combinedEntries.Count)."
            }
            Write-Output "VALIDATION-CONTRACT=$validCombinations"
            """, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Contains("VALIDATION-CONTRACT=", output, StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheNativeSmokeExitAnswersTheOwnedSessionExitConsentForTheRunJourney()
    {
        string startup = File.ReadAllText(HarnessSource.SourceEntry).ReplaceLineEndings("\n");
        var path = Path.Combine(Path.GetTempPath(), "podwin-exit-consent-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, $$"""
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile('{{HarnessSource.SourceEntry.Replace("'", "''")}}', [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }
            $found = $false
            foreach ($binary in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.BinaryExpressionAst] }, $true)) {
                if ($binary.Operator -ne [System.Management.Automation.Language.TokenKind]::Or) { continue }
                foreach ($side in @($binary.Left, $binary.Right)) {
                    if ($side -is [System.Management.Automation.Language.VariableExpressionAst] -and
                        $side.VariablePath.UserPath -eq 'ContainerRun') { $found = $true }
                }
            }
            if (-not $found) { throw 'ContainerRun is not a direct top-level -or operand of the exit-consent condition.' }
            Write-Output 'CONTAINER-RUN-TOP-LEVEL-OR'
            """, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                var output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Contains("CONTAINER-RUN-TOP-LEVEL-OR", output, StringComparison.Ordinal);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ContainerRunWaitTargetAndBadgeTextStayExact()
    {
        var script = Script();
        Assert.Matches(
            @"(?s)function Connect-ContainerRunOwnedSession \{.*?Wait-ForUi \{ Visible-Name \$createTitle \} 'Run journey create consent title'.*?\}",
            script);
        // The badge says the state and the name of the session in the language of the run, from the resources of the status.
        var setup = FunctionBody(script, "Connect-ContainerRunOwnedSession");
        Assert.Contains(
            "$connected = (Get-ResourceValue 'SessionStatusConnected') -f (Get-ResourceValue 'SessionStatusOwnedName')", setup,
            StringComparison.Ordinal);
        Assert.Contains("Assert-RunningOwnedSessionFlyout 'Run journey owned session' $connected", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("Connected · PodWin session", setup, StringComparison.Ordinal);
    }

    [Fact]
    public void JourneyCreatesAndConnectsTheOwnedSessionBeforeNavigatingToImages()
    {
        string script = Script();
        string journey = FunctionBody(script, "Assert-ContainerRun");
        string navigation = "Select-Navigation 'NavigateImages'";
        var setup = Regex.Match(script, @"(?ms)^function (?<name>Connect-[A-Za-z]+)\b.*?^}");

        Assert.True(setup.Success, "The journey has no owned-session setup function.");
        int call = journey.IndexOf(setup.Groups["name"].Value, StringComparison.Ordinal);
        Assert.True(call >= 0, "Assert-ContainerRun never calls the owned-session setup.");
        Assert.True(call < journey.IndexOf(navigation, StringComparison.Ordinal),
            "The owned session must be created and connected before the journey navigates to Images.");
        int cursor = 0;
        foreach (string step in new[]
        {
            "Open-SessionFlyout", "Invoke-Button 'CreateOwnedSessionButton'", "Continue-DefaultSessionSetup",
            "SessionLaunchCreateConnectTitle", "Invoke-Button 'PrimaryButton'", "Assert-RunningOwnedSessionFlyout",
            "Close-SessionFlyout"
        })
        {
            int found = setup.Value.IndexOf(step, cursor, StringComparison.Ordinal);
            Assert.True(found >= 0, $"The owned-session setup is missing or misorders: {step}");
            cursor = found + step.Length;
        }
    }

    [Fact]
    public async Task JourneyConnectsTheSessionFirstAndStopsWhenTheSetupThrowsInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        string functions = FunctionBody(script, "Assert-ContainerRun");
        foreach (var setup in Regex.Matches(script, @"(?ms)^function Connect-[A-Za-z]+\b.*?^}"))
            functions += "\n" + setup;
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-setup-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, setupHarness + "\n" + functions + "\n" + setupCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Equal(expectedSetupBehavior, ParseResults(output));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HostDiscoveryFailsLoudlyWhenPowerShell7IsNotOnPath()
    {
        var failure = Assert.ThrowsAny<Exception>(() => PowerShellHosts(string.Empty));

        Assert.Contains("pwsh.exe", failure.Message, StringComparison.Ordinal);
        Assert.Equal(2, PowerShellHosts().Length);
    }

    [Fact]
    public async Task HostRunnerKillsTheWholeProcessTreeWhenTheChildTimesOut()
    {
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-hang-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, "Start-Sleep -Seconds 600\n", new System.Text.UTF8Encoding(true));
        try
        {
            int started = 0;
            await Assert.ThrowsAsync<TimeoutException>(() =>
                RunHostAsync(PowerShellHosts()[0], path, TimeSpan.FromSeconds(3), id => started = id));

            Assert.NotEqual(0, started);
            using var process = System.Diagnostics.Process.GetProcesses().FirstOrDefault(item => item.Id == started);
            Assert.True(process is null || process.HasExited, "The timed-out PowerShell child was left running.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CancelPassWaitsForTheReviewToOpenBeforeClosingIt()
    {
        Assert.Matches(
            @"Invoke-Button 'ContainerRunReview'\s+\$null = Wait-ForUi \{ By-Id 'ContainerRunReviewDialog' \} '[^']+'\s+Invoke-Button 'CloseButton'",
            LoopBody(Script()));
    }

    [Fact]
    public void EachScenarioGetsItsOwnContainerNameAndTheIdMustBeAFullSha256()
    {
        string script = Script();
        var derived = ParseScenarios(script).Select(row => "smoke-" + row.Name.Replace(' ', '-')).ToArray();

        Assert.Equal(derived.Length, derived.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("$name = 'smoke-' + ($scenario.Name -replace ' ', '-')", LoopBody(script), StringComparison.Ordinal);
        Assert.Contains("[0-9a-f]{64}", FunctionBody(script, "Assert-ContainerRunOutcome"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task JourneyAssertionsFailOnRealRegressionsInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        string functions = string.Join("\n", behaviorFunctions.Select(name => FunctionBody(script, name)));
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-journey-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, behaviorHarness + "\n" + functions + "\n" + behaviorCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Equal(expectedBehavior, ParseResults(output));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ArgumentsFieldCheckProvesTheEmptyLineErrorAndRecoveryInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        Assert.Contains("[System.Windows.Automation.ValuePattern]::Pattern", FunctionBody(script, "Set-ContainerRunArguments"));
        Assert.Contains("ContainerRunErrorCommandArgumentEmpty", FunctionBody(script, "Assert-ContainerRunArgumentsField"));
        string functions = string.Join("\n", argumentsFunctions.Select(name => FunctionBody(script, name)));
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-arguments-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, argumentsHarness + "\n" + functions + "\n" + argumentsCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Equal(expectedArguments, ParseResults(output));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static readonly string[] revealReadingFunctions =
    [
        "Test-ContainerRunText", "Get-ContainerRunRevealReading", "Wait-ContainerRunMessage"
    ];

    private const string revealReading =
        "NativeSmokeReveal;Asked=1;Began=1;Target=T;Looks=72>136,108>-;Ended=ForeignScroll;View=524/1420;Message=640..660";

    private const string noReadingFailure = "the message did not come into view. The form published no reading of its reveal.";

    private static readonly Dictionary<string, string> expectedRevealReadings = new(StringComparer.Ordinal)
    {
        ["visible"] = "OK",
        ["hidden"] = "the message did not come into view. " + revealReading,
        ["no-viewer"] = noReadingFailure,
        ["unreadable"] = noReadingFailure,
        ["unpublished"] = noReadingFailure,
        ["crash"] = "PodWin crashed during the phase."
    };

    private const string revealReadingHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        $script:mode = 'visible'
        function Test-UiElementUnavailable($e) { $false }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            for ($i = 0; $i -lt 2; $i++) { $r = & $Block; if ($r) { return $r } }
            if ($script:mode -eq 'crash') { throw 'PodWin crashed during the phase.' }
            throw 'Native UI assertion timed out.'
        }
        function By-Id($id) {
            if ($id -eq 'M') {
                return [pscustomobject] @{ Current = [pscustomobject] @{ Name = 'text'; IsOffscreen = ($script:mode -ne 'visible') } }
            }
            if ($id -ne 'ContainerRunScroll') { return $null }
            switch ($script:mode) {
                'no-viewer' { return $null }
                'unreadable' { throw 'The viewer cannot be read.' }
                'unpublished' { return [pscustomobject] @{ Current = [pscustomobject] @{ ItemStatus = '' } } }
                default {
                    return [pscustomobject] @{ Current = [pscustomobject] @{
                        ItemStatus = 'NativeSmokeReveal;Asked=1;Began=1;Target=T;Looks=72>136,108>-;Ended=ForeignScroll;View=524/1420;Message=640..660' } }
                }
            }
        }
        """;

    private const string revealReadingCases = """
        function Case($name, $mode) {
            $script:mode = $mode
            try { Wait-ContainerRunMessage 'M' 'text' 'the message'; Write-Output "$name=OK" }
            catch { Write-Output "$name=$($_.Exception.Message)" }
        }
        Case 'visible' 'visible'
        Case 'hidden' 'hidden'
        Case 'no-viewer' 'no-viewer'
        Case 'unreadable' 'unreadable'
        Case 'unpublished' 'unpublished'
        Case 'crash' 'crash'
        """;

    // A message that the form brings into view itself and that does not come fails with the reading of its reveal, so that a
    // hosted run explains itself. Only the timeout of the wait is explained: a crash goes on as it was, and a reading that can't
    // be made never hides the failure.
    [Fact]
    public async Task AMessageThatDoesNotComeIntoViewFailsWithTheReadingOfItsRevealInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        string functions = string.Join("\n", revealReadingFunctions.Select(name => FunctionBody(script, name)));
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-reveal-reading-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, revealReadingHarness + "\n" + functions + "\n" + revealReadingCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                Assert.Equal(expectedRevealReadings, ParseResults(output));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EveryWaitForAMessageThatTheFormBringsIntoViewExplainsItselfAndTheHarnessStillDoesNotScrollToIt()
    {
        string script = Script().Replace("\r\n", "\n");
        string code = CodeOnly(script);
        string refusal = CodeOnly(FunctionBody(script, "Assert-ContainerRunRefusal"));
        string wait = FunctionBody(script, "Wait-ContainerRunMessage");
        string reading = FunctionBody(script, "Get-ContainerRunRevealReading");

        // The refusal beside a field and the result of a preset action are the messages that the form reveals.
        Assert.Contains("Wait-ContainerRunMessage $MessageId $BesideField \"the $What message beside its field\"", refusal, StringComparison.Ordinal);
        Assert.Contains("Wait-ContainerRunMessage 'ContainerRunPresetMessage' $saved 'the message that the preset was saved'", code, StringComparison.Ordinal);
        Assert.Contains("Wait-ContainerRunMessage 'ContainerRunPresetMessage' $applied 'the message that the preset was applied'", code, StringComparison.Ordinal);

        // It reads the one status that the app publishes on the form and names nothing else of the window.
        Assert.Contains("By-Id 'ContainerRunScroll'", reading, StringComparison.Ordinal);
        Assert.Contains("[string] $viewer.Current.ItemStatus", reading, StringComparison.Ordinal);
        Assert.Contains("-cne 'Native UI assertion timed out.'", wait, StringComparison.Ordinal);
        Assert.Contains("$reading = try { Get-ContainerRunRevealReading } catch { '' }", wait, StringComparison.Ordinal);

        // The message is waited for and never scrolled to: the form has to bring it.
        Assert.DoesNotContain("Wait-InViewport", wait, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollIntoView", wait, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-InViewport", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryContainerRunNameTheScriptUsesIsAnIdOrAResourceKeyOfTheApp()
    {
        string code = CodeOnly(Script());
        string app = AppSource();
        string resources = ReadRepoFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw");
        var names = Regex.Matches(code, @"'(?<name>(?:ContainerRun|Volumes|Navigate|Volume)[A-Za-z]*)'")
            .Select(match => Regex.Replace(match.Groups["name"].Value, "(?<=Outcome)Refresh$", ""))
            .Distinct(StringComparer.Ordinal).ToArray();

        Assert.Contains("ContainerRunGroupEnvironment", names);
        Assert.Contains("ContainerRunErrorMountFolderMissing", names);
        Assert.All(names, name => Assert.True(
            resources.Contains($"<data name=\"{name}\"", StringComparison.Ordinal) ||
            app.Contains($"AutomationId=\"{name}\"", StringComparison.Ordinal) ||
            app.Contains($"\"{name}\"", StringComparison.Ordinal),
            $"The Run journey names {name}, which is neither a resource key nor an AutomationId of the app."));
    }

    [Fact]
    public void EveryRowPartTheScriptNamesIsARowIdOfTheDialogAndFormsTheIdThatTheAppForms()
    {
        string script = Script().Replace("\r\n", "\n");
        string xaml = ReadRepoFile("src", "PodWin.App", "ContainerRunDialog.xaml");
        var parts = Regex.Matches(CodeOnly(script), @"Get-ContainerRunRowId '(?<part>[A-Za-z]+)' \d+")
            .Select(match => match.Groups["part"].Value).Distinct(StringComparer.Ordinal).ToArray();

        Assert.Contains("MountBrowse", parts);
        Assert.Contains("EnvValue", parts);
        Assert.All(parts, part => Assert.Contains($"ContainerRunDialog.RowId('{part}', Number", xaml, StringComparison.Ordinal));
        Assert.Contains("\"ContainerRun$Part$Number\"", FunctionBody(script, "Get-ContainerRunRowId"), StringComparison.Ordinal);
        Assert.Equal("ContainerRunEnvName1", PodWin.Presentation.RunRowIds.Of("EnvName", 1));
        Assert.Equal("ContainerRunPortHostError2", PodWin.Presentation.RunRowIds.Of("PortHostError", 2));
    }

    [Fact]
    public void TheFormJourneyUsesTheFoldersTheVolumeAndThePortThatTheSmokeFixtureFakes()
    {
        string code = CodeOnly(Script());

        Assert.Contains($"'{NativeSmokeRuntime.RunSmokeFolder}'", code, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.RunSmokeMissingFolder}'", code, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.RunSmokeAliasFolder}'", code, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.RunSmokeUnplacedFolder}'", code, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.SmokeVolumeName}'", code, StringComparison.Ordinal);
        Assert.Matches(@"'PortHost' 1\) " + NativeSmokeRuntime.RunSmokePortInUse + @"\n", code);
        Assert.Matches(@"'PortHost' 1\) " + NativeSmokeRuntime.RunSmokePortReserved + @"\n", code);
        Assert.Equal("3.1.1", NativeSmokeRuntime.RunSmokeWslcVersion);
    }

    // The hidden value is typed and looked for. It is never put into a text that is printed, a failure or a wait description.
    [Fact]
    public void TheFormJourneyUsesItsHiddenValueOnlyToTypeItAndToLookForIt()
    {
        string code = CodeOnly(Script());
        string[] allowed =
        [
            @"^\s*\$secret = 'smoke-secret-[0-9a-f]+'$",
            @"^\s*Assert-NoSecretInWindow \$secret '[^'$]+'$",
            @"^\s*Send-ContainerRunHiddenValue \(Get-ContainerRunRowId 'EnvValue' 2\) \$secret$",
            @"^function Send-ContainerRunHiddenValue\(\[string\] \$Id, \[string\] \$Secret\) \{$",
            @"^function Assert-NoSecretInWindow\(\[string\] \$Secret, \[string\] \$Where\) \{$",
            @"^\s*if \(\$text -and \$text\.Contains\(\$Secret\)\) \{ \$hit = \$true; \$hitId = \$current\.AutomationId \}$",
            @"^\s*Send-Text \$Secret$",
            @"^\s*Set-ContainerRunSecretCommand \$before \$secret \$after$",
            @"^function Set-ContainerRunSecretCommand\(\[string\] \$Before, \[string\] \$Secret, \[string\] \$After\) \{$",
            @"^\s*Set-ContainerRunField 'ContainerRunCommandBox' \(\$Before \+ \$Secret \+ \$After\)$"
        ];
        var lines = code.Split('\n').Where(line => line.Contains("$secret", StringComparison.OrdinalIgnoreCase)).ToArray();

        Assert.True(lines.Length >= 7, "The journey no longer types and looks for its hidden value.");
        Assert.All(lines, line => Assert.True(
            allowed.Any(pattern => Regex.IsMatch(line, pattern)),
            $"The hidden value of the journey is used in a way that is not allowed: {line.Trim()}"));
    }

    // A failure saves the window as it was, except from the moment that the hidden value is typed until a scan of the window finds
    // it in no text of UI Automation. The box shows bullets, as in the captures that a success saves. Each typing is followed by
    // that scan, and the capture comes back right after it, so a failure of any wait that follows is captured.
    [Fact]
    public void TheJourneyHoldsTheFailureCaptureFromTheTypingOfTheHiddenValueUntilAScanFindsItNowhere()
    {
        string script = Script().Replace("\r\n", "\n");
        string code = CodeOnly(script);
        string send = FunctionBody(script, "Send-ContainerRunHiddenValue");

        string paste = FunctionBody(script, "Set-ContainerRunSecretCommand");

        // Only the two functions that enter the value hold the capture, and they do so before the value is in the window.
        Assert.Equal(2, Regex.Count(code, @"Suspend-FailureCapture "));
        Assert.True(paste.IndexOf("Suspend-FailureCapture '", StringComparison.Ordinal) > 0);
        Assert.True(paste.IndexOf("Suspend-FailureCapture '", StringComparison.Ordinal) < paste.IndexOf("+ $Secret +", StringComparison.Ordinal));
        Assert.True(send.IndexOf("Suspend-FailureCapture '", StringComparison.Ordinal) > 0);
        Assert.True(send.IndexOf("Suspend-FailureCapture '", StringComparison.Ordinal) < send.IndexOf("Send-Text $Secret", StringComparison.Ordinal));

        // The capture comes back after each typing, and only after a scan that found the value nowhere.
        int typings = 0, resumes = 0;
        bool typed = false, scanned = false;
        foreach (string line in code.Split('\n').Select(text => text.Trim()))
        {
            if (line.StartsWith("Send-ContainerRunHiddenValue (Get-ContainerRunRowId 'EnvValue' 2) $secret", StringComparison.Ordinal) ||
                line == "Set-ContainerRunSecretCommand $before $secret $after")
            {
                Assert.False(typed, "The value was typed again before the capture came back.");
                typed = true;
                scanned = false;
                typings++;
            }
            else if (typed && line.StartsWith("Assert-NoSecretInWindow $secret", StringComparison.Ordinal))
                scanned = true;
            else if (line == "Resume-FailureCapture")
            {
                Assert.True(typed && scanned, "The capture came back with no scan of the window after the typing.");
                typed = false;
                resumes++;
            }
        }

        Assert.Equal(4, typings);
        Assert.Equal(4, resumes);
        Assert.False(typed, "The capture was never given back after the last typing.");
        Assert.Equal(4, Regex.Count(code, @"Resume-FailureCapture"));
    }

    [Fact]
    public async Task EveryCommandTheRunJourneyCallsIsDefinedByTheHarnessOrByPowerShell()
    {
        string scriptPath = RepoFilePath("tools", scriptName).Replace("'", "''");
        string tools = Path.GetDirectoryName(RepoFilePath("tools", scriptName))!.Replace("'", "''");
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-commands-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, $$"""
            $ErrorActionPreference = 'Stop'
            $known = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($file in Get-ChildItem -LiteralPath '{{tools}}' -Filter '*.ps1') {
                $tokens = $null; $errors = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref] $tokens, [ref] $errors)
                foreach ($function in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
                    [void] $known.Add($function.Name)
                }
            }
            $tokens = $null; $errors = $null
            $journey = [System.Management.Automation.Language.Parser]::ParseFile('{{scriptPath}}', [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { Write-Output 'syntax=journey' }
            foreach ($command in $journey.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] }, $true)) {
                $name = $command.GetCommandName()
                if (-not $name -or $name -notmatch '^[A-Za-z]+-[A-Za-z]+$') { continue }
                if ($known.Contains($name) -or (Get-Command $name -ErrorAction SilentlyContinue)) { continue }
                Write-Output "undefined=$name"
            }
            Write-Output 'checked=done'
            """, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                var output = (await RunHostAsync(host, path, TimeSpan.FromSeconds(120)))
                    .ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

                Assert.Equal(["checked=done"], output);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static readonly string[] formFunctions =
    [
        "Get-ContainerRunRowId", "Get-ContainerRunRowLine", "Send-ContainerRunHiddenValue",
        "Assert-NoSecretInWindow", "Get-ContainerRunWindowNames", "Assert-ContainerRunReviewTexts"
    ];

    private static readonly Dictionary<string, string> expectedForm = new(StringComparer.Ordinal)
    {
        ["row-id"] = "ContainerRunEnvName2",
        ["row-line"] = "[ContainerRunRowLabelPort]3: oops",
        ["secret-absent"] = "OK",
        ["secret-in-name"] = "THREW",
        ["secret-in-id"] = "THREW",
        ["secret-in-help"] = "THREW",
        ["secret-in-status"] = "THREW",
        ["secret-in-text-value"] = "THREW",
        ["secret-in-a-password-box-is-never-read"] = "OK",
        ["secret-failure-names-the-element-not-the-secret"] = "True",
        ["secret-scan-skips-a-vanished-element"] = "OK",
        ["secret-is-found-after-a-vanished-element"] = "True",
        ["secret-scan-rethrows-other-failures"] = "True",
        ["review-text-with-line-breaks"] = "OK",
        ["review-text-is-case-sensitive"] = "THREW",
        ["review-text-missing"] = "THREW",
        ["hidden-value-typed-after-focus"] = "sent=hidden",
        ["hidden-value-not-typed-when-focus-is-elsewhere"] = "THREW;sent=",
        ["hidden-value-not-typed-into-a-plain-box"] = "THREW;sent=",
        ["hidden-value-not-typed-into-a-box-that-cannot-take-the-focus"] = "THREW;sent=;focus=0",
        ["hidden-value-holds-the-failure-capture-before-it-is-typed"] = "sent=hidden;held=a hidden value is typed in the Run form",
        ["nothing-is-held-when-nothing-was-typed"] = "THREW;sent=;held="
    };

    private const string formHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $script:tree = @()
        $script:focusedId = ''
        $script:sent = @()
        $script:boxIsPassword = $true
        $script:boxIsFocusable = $true
        $script:focusCalls = 0
        $script:held = $null
        $script:heldWhenSent = $null
        function Test-UiElementUnavailable($e) {
            for ($c = $e; $c; $c = $c.InnerException) { if ($c.Message -eq 'unavailable') { return $true } }
            $false
        }
        function Get-ResourceValue($key) { if ($key -eq 'ContainerRunRowMessage') { '{0}: {1}' } else { "[$key]{0}" } }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            for ($i = 0; $i -lt 3; $i++) { $r = & $Block; if ($r) { return $r } }
            throw "timeout: $What"
        }
        function Send-Text([string] $Text) { $script:sent += $Text; $script:heldWhenSent = $script:held }
        function Suspend-FailureCapture([string] $Reason) { $script:held = $Reason }
        function New-Element($name, $id = '', $help = '', $status = '', $value = $null, [bool] $password = $false) {
            $e = [pscustomobject] @{
                Current = [pscustomobject] @{
                    Name = $name; AutomationId = $id; HelpText = $help; ItemStatus = $status; IsPassword = $password; IsKeyboardFocusable = $true
                }
                Value = $value
            }
            $e | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($pattern, [ref] $found)
                if ($null -eq $this.Value) { return $false }
                $found.Value = [pscustomobject] @{ Current = [pscustomobject] @{ Value = $this.Value } }
                $true
            }
            $e
        }
        # PowerShell turns an exception of a property getter into $null, so an element that vanished has empty properties and
        # fails where UI Automation fails for real: in a method call.
        function New-VanishedElement($message = 'unavailable') {
            $e = [pscustomobject] @{
                Current = [pscustomobject] @{ Name = $null; AutomationId = $null; HelpText = $null; ItemStatus = $null; IsPassword = $null }
                Message = $message
            }
            $e | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                param($pattern, [ref] $found)
                throw [System.Exception]::new($this.Message)
            }
            $e
        }
        $window = [pscustomobject] @{}
        $window | Add-Member -MemberType ScriptMethod -Name FindAll -Value { param($scope, $condition) $script:tree }
        function By-Id($id) {
            $box = New-Element 'box' $id '' '' $null $script:boxIsPassword
            $box.Current.IsKeyboardFocusable = $script:boxIsFocusable
            $box | Add-Member -MemberType ScriptMethod -Name SetFocus -Value { $script:focusCalls++ }
            $box
        }
        function Test-ContainerRunFocusedId([string] $Id) { $script:focusedId -ceq $Id }
        """;

    private const string formCases = """
        $marker = 'smoke-secret-9c41f7'
        function Case($name, [scriptblock] $body) {
            try { $value = & $body; Write-Output "$name=$value" } catch { Write-Output "$name=THREW" }
        }
        function Scan($tree) { $script:tree = $tree; Assert-NoSecretInWindow $marker 'in a test'; 'OK' }
        Case 'row-id' { Get-ContainerRunRowId 'EnvName' 2 }
        Case 'row-line' { Get-ContainerRunRowLine 'ContainerRunRowLabelPort' 3 'oops' }
        Case 'secret-absent' { Scan @((New-Element 'Run' 'ContainerRunReview'), (New-Element 'API_TOKEN: hidden' 'ConsentFieldValue6' 'help' 'status' 'smoke')) }
        Case 'secret-in-name' { Scan @((New-Element "value $marker")) }
        Case 'secret-in-id' { Scan @((New-Element 'x' "id$marker")) }
        Case 'secret-in-help' { Scan @((New-Element 'x' 'y' "help $marker")) }
        Case 'secret-in-status' { Scan @((New-Element 'x' 'y' '' "status $marker")) }
        Case 'secret-in-text-value' { Scan @((New-Element 'box' 'ContainerRunEnvValue1' '' '' "$marker")) }
        Case 'secret-in-a-password-box-is-never-read' { Scan @((New-Element 'box' 'ContainerRunEnvValue2' '' '' $marker $true)) }
        Case 'secret-failure-names-the-element-not-the-secret' {
            try { Scan @((New-Element 'x' 'ContainerRunEnvValue9' "help $marker")); 'no failure' }
            catch { ($_.Exception.Message -like '*ContainerRunEnvValue9*') -and ($_.Exception.Message -notlike "*$marker*") }
        }
        Case 'secret-scan-skips-a-vanished-element' { Scan @((New-VanishedElement), (New-Element 'Run' 'ContainerRunReview')) }
        Case 'secret-is-found-after-a-vanished-element' {
            try { Scan @((New-VanishedElement), (New-Element 'x' 'ContainerRunEnvValue8' "help $marker")); 'no failure' }
            catch { [bool] ($_.Exception.Message -like '*ContainerRunEnvValue8*') }
        }
        Case 'secret-scan-rethrows-other-failures' {
            try { Scan @((New-VanishedElement 'boom')); 'no failure' } catch { [bool] ($_.Exception.Message -like '*boom*') }
        }
        $script:tree = @((New-Element "Line one`r`nLine two"), (New-Element 'Other'))
        Case 'review-text-with-line-breaks' { Assert-ContainerRunReviewTexts @("Line one`r`nLine two", 'Other') 'a test'; 'OK' }
        Case 'review-text-is-case-sensitive' { Assert-ContainerRunReviewTexts @('other') 'a test'; 'OK' }
        Case 'review-text-missing' { Assert-ContainerRunReviewTexts @('Absent') 'a test'; 'OK' }
        Case 'hidden-value-typed-after-focus' {
            $script:sent = @(); $script:boxIsPassword = $true; $script:focusedId = 'ContainerRunEnvValue2'
            Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'
            "sent=$($script:sent -join '|')"
        }
        Case 'hidden-value-not-typed-when-focus-is-elsewhere' {
            $script:sent = @(); $script:boxIsPassword = $true; $script:focusedId = 'ContainerRunName'
            try { Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'; 'typed' } catch { "THREW;sent=$($script:sent -join '|')" }
        }
        Case 'hidden-value-not-typed-into-a-plain-box' {
            $script:sent = @(); $script:boxIsPassword = $false; $script:focusedId = 'ContainerRunEnvValue2'
            try { Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'; 'typed' } catch { "THREW;sent=$($script:sent -join '|')" }
        }
        Case 'hidden-value-not-typed-into-a-box-that-cannot-take-the-focus' {
            $script:sent = @(); $script:boxIsPassword = $true; $script:boxIsFocusable = $false; $script:focusCalls = 0; $script:focusedId = 'ContainerRunEnvValue2'
            try { Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'; 'typed' } catch { "THREW;sent=$($script:sent -join '|');focus=$($script:focusCalls)" }
        }
        Case 'hidden-value-holds-the-failure-capture-before-it-is-typed' {
            $script:sent = @(); $script:held = $null; $script:heldWhenSent = $null
            $script:boxIsPassword = $true; $script:boxIsFocusable = $true; $script:focusedId = 'ContainerRunEnvValue2'
            Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'
            "sent=$($script:sent -join '|');held=$($script:heldWhenSent)"
        }
        Case 'nothing-is-held-when-nothing-was-typed' {
            $script:sent = @(); $script:held = $null
            $script:boxIsPassword = $true; $script:boxIsFocusable = $true; $script:focusedId = 'ContainerRunName'
            try { Send-ContainerRunHiddenValue 'ContainerRunEnvValue2' 'hidden'; 'typed' } catch { "THREW;sent=$($script:sent -join '|');held=$($script:held)" }
        }
        """;

    [Fact]
    public async Task TheFormJourneyHelpersFindTheHiddenValueAndTypeItOnlyIntoItsBoxInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        string functions = string.Join("\n", formFunctions.Select(name => FunctionBody(script, name)));
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-form-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, formHarness + "\n" + functions + "\n" + formCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                string output = await RunHostAsync(host, path, TimeSpan.FromSeconds(60));
                var actual = ParseResults(output);
                var differences = expectedForm
                    .Where(pair => !actual.TryGetValue(pair.Key, out var value) || value != pair.Value)
                    .Select(pair => $"{pair.Key}: expected '{pair.Value}' but got '{(actual.TryGetValue(pair.Key, out var got) ? got : "<missing>")}'")
                    .Concat(actual.Keys.Except(expectedForm.Keys).Select(key => $"unexpected case {key}"))
                    .ToArray();

                Assert.True(differences.Length == 0, $"{Path.GetFileName(host)}: {string.Join("; ", differences)}");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static readonly string[] viewFunctions =
    [
        "Wait-ContainerRunFormElement", "Invoke-ContainerRunButton", "Get-ContainerRunFocusTarget", "Set-ContainerRunField",
        "Set-ContainerRunNumber", "Get-ContainerRunField", "Get-ContainerRunNumber", "Test-ContainerRunToggle", "Set-ContainerRunToggle"
    ];

    private const string waitForAddPort = "viewport:the ContainerRunAddPort button in the form";
    private const string waitForPortHost = "viewport:the ContainerRunPortHost1 box";
    private const string findTextBox = "find:Descendants:AutomationElementIdentifiers.ControlTypeProperty=ControlType.Edit";

    private static readonly Dictionary<string, string> expectedView = new(StringComparer.Ordinal)
    {
        ["number-box-takes-the-focus-in-its-text-box"] =
            $"{waitForPortHost}|{findTextBox}|focus:InputBox|RangeValue:ContainerRunPortHost1=8090",
        ["number-box-takes-the-focus-itself-when-it-can"] =
            $"{waitForPortHost}|focus:ContainerRunPortHost1|RangeValue:ContainerRunPortHost1=8090",
        ["number-box-whose-text-box-takes-no-focus-is-not-set"] = $"THREW;{waitForPortHost}|{findTextBox}",
        ["number-box-without-a-text-box-is-not-set"] = $"THREW;{waitForPortHost}|{findTextBox}",
        ["text-box-is-brought-into-view-before-its-text-is-set"] = "viewport:the ContainerRunName box|Value:ContainerRunName=web",
        ["button-is-brought-into-view-before-it-is-invoked"] = $"{waitForAddPort}|Invoke:ContainerRunAddPort",
        ["disabled-button-is-not-invoked"] = $"THREW;{waitForAddPort}",
        ["button-that-never-comes-into-view-is-not-invoked"] = $"THREW;{waitForAddPort}",
        ["button-that-was-replaced-is-waited-for-again"] =
            $"{waitForAddPort}|{waitForAddPort}|{waitForAddPort}|Invoke:ContainerRunAddPort",
        ["button-that-keeps-vanishing-is-given-up-after-three-tries"] = $"THREW;{waitForAddPort}|{waitForAddPort}|{waitForAddPort}",
        ["check-box-is-brought-into-view-before-it-is-switched"] =
            "viewport:the ContainerRunMountReadOnly1 check box|Toggle:ContainerRunMountReadOnly1",
        ["text-of-a-box-is-read"] = "[7]",
        ["text-of-a-box-that-vanished-is-nothing"] = "[]",
        ["number-of-a-box-that-vanished-is-nothing"] = "[]",
        ["another-failure-while-reading-a-box-is-not-hidden"] = "THREW;",
        ["check-box-that-vanished-is-not-switched"] = "False"
    };

    private const string viewHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $script:log = [System.Collections.Generic.List[string]]::new()
        $script:boxes = @{}
        $script:viewportFailures = 0
        $script:viewportFailure = 'unavailable'
        function Test-UiElementUnavailable($e) {
            for ($c = $e; $c; $c = $c.InnerException) { if ($c.Message -eq 'unavailable') { return $true } }
            $false
        }
        function By-Id([string] $Id) { if ($script:boxes.ContainsKey($Id)) { $script:boxes[$Id] } }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            for ($i = 0; $i -lt 3; $i++) { $r = & $Block; if ($r) { return $r } }
            throw "timeout: $What"
        }
        # Like the real one: the lookup runs inside, and the wait fails when the element does not show or was replaced.
        function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
            $script:log.Add("viewport:$Description")
            if ($script:viewportFailures -gt 0) {
                $script:viewportFailures--
                throw [System.Exception]::new($script:viewportFailure)
            }
            $element = & $Find
            if (-not $element) { throw "timeout: $Description" }
            $element
        }
        function New-Box([string] $Id, [bool] $Focusable = $true, [bool] $Enabled = $true, $Part = $null) {
            $box = [pscustomobject] @{
                Id = $Id; Part = $Part; Failure = ''; Toggled = $true
                Current = [pscustomobject] @{ AutomationId = $Id; IsKeyboardFocusable = $Focusable; IsEnabled = $Enabled }
            }
            # Like UI Automation, an element that can't take the focus refuses it.
            $box | Add-Member -MemberType ScriptMethod -Name SetFocus -Value {
                if (-not $this.Current.IsKeyboardFocusable) { throw [System.InvalidOperationException]::new('Target element cannot receive focus.') }
                $script:log.Add("focus:$($this.Id)")
            }
            $box | Add-Member -MemberType ScriptMethod -Name FindFirst -Value {
                param($scope, $condition)
                $type = [System.Windows.Automation.ControlType]::LookupById($condition.Value)
                $script:log.Add("find:${scope}:$($condition.Property.ProgrammaticName)=$($type.ProgrammaticName)")
                $this.Part
            }
            $box | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                param($pattern)
                if ($this.Failure) { throw [System.Exception]::new($this.Failure) }
                $state = if ($this.Toggled) { [System.Windows.Automation.ToggleState]::On } else { [System.Windows.Automation.ToggleState]::Off }
                $made = [pscustomobject] @{
                    Owner = $this; Kind = ($pattern.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '')
                    Current = [pscustomobject] @{ Value = 7; ToggleState = $state }
                }
                $made | Add-Member -MemberType ScriptMethod -Name SetValue -Value { param($value) $script:log.Add("$($this.Kind):$($this.Owner.Id)=$value") }
                $made | Add-Member -MemberType ScriptMethod -Name Invoke -Value { $script:log.Add("Invoke:$($this.Owner.Id)") }
                $made | Add-Member -MemberType ScriptMethod -Name Toggle -Value {
                    $script:log.Add("Toggle:$($this.Owner.Id)")
                    $this.Owner.Toggled = -not $this.Owner.Toggled
                }
                $made
            }
            $box
        }
        """;

    private const string viewCases = """
        function Entries { $script:log -join '|' }
        function Case($name, [scriptblock] $body) {
            $script:log.Clear()
            $script:boxes = @{}
            $script:viewportFailures = 0
            $script:viewportFailure = 'unavailable'
            try { $value = & $body; Write-Output "$name=$value" } catch { Write-Output "$name=THREW;$(Entries)" }
        }
        Case 'number-box-takes-the-focus-in-its-text-box' {
            $script:boxes['ContainerRunPortHost1'] = New-Box 'ContainerRunPortHost1' $false $true (New-Box 'InputBox')
            Set-ContainerRunNumber 'ContainerRunPortHost1' 8090
            Entries
        }
        Case 'number-box-takes-the-focus-itself-when-it-can' {
            $script:boxes['ContainerRunPortHost1'] = New-Box 'ContainerRunPortHost1'
            Set-ContainerRunNumber 'ContainerRunPortHost1' 8090
            Entries
        }
        Case 'number-box-whose-text-box-takes-no-focus-is-not-set' {
            $script:boxes['ContainerRunPortHost1'] = New-Box 'ContainerRunPortHost1' $false $true (New-Box 'InputBox' $false)
            Set-ContainerRunNumber 'ContainerRunPortHost1' 8090
            'set'
        }
        Case 'number-box-without-a-text-box-is-not-set' {
            $script:boxes['ContainerRunPortHost1'] = New-Box 'ContainerRunPortHost1' $false
            Set-ContainerRunNumber 'ContainerRunPortHost1' 8090
            'set'
        }
        Case 'text-box-is-brought-into-view-before-its-text-is-set' {
            $script:boxes['ContainerRunName'] = New-Box 'ContainerRunName'
            Set-ContainerRunField 'ContainerRunName' 'web'
            Entries
        }
        Case 'button-is-brought-into-view-before-it-is-invoked' {
            $script:boxes['ContainerRunAddPort'] = New-Box 'ContainerRunAddPort'
            Invoke-ContainerRunButton 'ContainerRunAddPort'
            Entries
        }
        Case 'disabled-button-is-not-invoked' {
            $script:boxes['ContainerRunAddPort'] = New-Box 'ContainerRunAddPort' $true $false
            Invoke-ContainerRunButton 'ContainerRunAddPort'
            'invoked'
        }
        Case 'button-that-never-comes-into-view-is-not-invoked' {
            $script:boxes['ContainerRunAddPort'] = New-Box 'ContainerRunAddPort'
            $script:viewportFailures = 9; $script:viewportFailure = 'boom'
            Invoke-ContainerRunButton 'ContainerRunAddPort'
            'invoked'
        }
        Case 'button-that-was-replaced-is-waited-for-again' {
            $script:boxes['ContainerRunAddPort'] = New-Box 'ContainerRunAddPort'
            $script:viewportFailures = 2
            Invoke-ContainerRunButton 'ContainerRunAddPort'
            Entries
        }
        Case 'button-that-keeps-vanishing-is-given-up-after-three-tries' {
            $script:boxes['ContainerRunAddPort'] = New-Box 'ContainerRunAddPort'
            $script:viewportFailures = 9
            Invoke-ContainerRunButton 'ContainerRunAddPort'
            'invoked'
        }
        Case 'check-box-is-brought-into-view-before-it-is-switched' {
            $script:boxes['ContainerRunMountReadOnly1'] = New-Box 'ContainerRunMountReadOnly1'
            Set-ContainerRunToggle 'ContainerRunMountReadOnly1' $false
            Entries
        }
        Case 'text-of-a-box-is-read' {
            $script:boxes['X'] = New-Box 'X'
            "[$(Get-ContainerRunField 'X')]"
        }
        Case 'text-of-a-box-that-vanished-is-nothing' {
            $script:boxes['X'] = New-Box 'X'; $script:boxes['X'].Failure = 'unavailable'
            "[$(Get-ContainerRunField 'X')]"
        }
        Case 'number-of-a-box-that-vanished-is-nothing' {
            $script:boxes['X'] = New-Box 'X'; $script:boxes['X'].Failure = 'unavailable'
            "[$(Get-ContainerRunNumber 'X')]"
        }
        Case 'another-failure-while-reading-a-box-is-not-hidden' {
            $script:boxes['X'] = New-Box 'X'; $script:boxes['X'].Failure = 'boom'
            Get-ContainerRunField 'X'
        }
        Case 'check-box-that-vanished-is-not-switched' {
            $script:boxes['X'] = New-Box 'X'; $script:boxes['X'].Failure = 'unavailable'
            Test-ContainerRunToggle 'X' $true
        }
        """;

    // The form scrolls, and so does the number box that is not focusable itself. Each control of the form is brought into view before
    // it is used, and a number box gets the focus through its text box. A single request for the focus left Add a port below the
    // visible part of the form at 200% text, and SetFocus on the number box failed with "Target element cannot receive focus."
    [Fact]
    public async Task TheFormJourneyBringsEveryControlIntoViewAndFocusesANumberBoxThroughItsTextBoxInWindowsPowerShellAndPwsh()
    {
        string script = Script().Replace("\r\n", "\n");
        string functions = string.Join("\n", viewFunctions.Select(name => FunctionBody(script, name)));
        string path = Path.Combine(Path.GetTempPath(), "podwin-run-view-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(path, viewHarness + "\n" + functions + "\n" + viewCases, new System.Text.UTF8Encoding(true));
        try
        {
            foreach (string host in PowerShellHosts())
            {
                var actual = ParseResults(await RunHostAsync(host, path, TimeSpan.FromSeconds(60)));
                var differences = expectedView
                    .Where(pair => !actual.TryGetValue(pair.Key, out var value) || value != pair.Value)
                    .Select(pair => $"{pair.Key}: expected '{pair.Value}' but got '{(actual.TryGetValue(pair.Key, out var got) ? got : "<missing>")}'")
                    .Concat(actual.Keys.Except(expectedView.Keys).Select(key => $"unexpected case {key}"))
                    .ToArray();

                Assert.True(differences.Length == 0, $"{Path.GetFileName(host)}: {string.Join("; ", differences)}");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static readonly string[] formStepFunctions =
        ["Assert-ContainerRunFormGroups", "Assert-ContainerRunFormPreset", "Assert-ContainerRunFormCommand", "Assert-ContainerRunFormMinimum"];

    private static readonly string[] buttonsOutsideTheScrollingPart =
        ["'CloseButton'", "'ContainerRunReview'", "'PrimaryButton'", "'VolumesRefreshButton'"];

    private static readonly string[] buttonsInTheScrollingPart =
    [
        "'ContainerRunAddPort'", "'ContainerRunAddEnvironment'", "'ContainerRunAddFolder'", "'ContainerRunAddVolume'",
        "'ContainerRunPresetSave'", "'ContainerRunPresetApply'", "'ContainerRunCommandFill'", "(Get-ContainerRunRowId 'PortRemove' 1)",
        "(Get-ContainerRunRowId 'MountBrowse' 1)"
    ];

    private static readonly string[] helpersThatBringTheControlIntoViewFirst =
    [
        "Invoke-ContainerRunButton", "Set-ContainerRunField", "Set-ContainerRunNumber", "Set-ContainerRunToggle",
        "Select-ContainerRunListItem"
    ];

    [Fact]
    public void TheFormJourneyKeepsInvokeButtonForTheButtonsThatDoNotScrollAndUsesTheScrollingHelperForTheRest()
    {
        string script = Script().Replace("\r\n", "\n");
        string form = string.Join("\n", formStepFunctions.Select(name => CodeOnly(FunctionBody(script, name))));
        var invoked = Regex.Matches(form, @"Invoke-Button (?<id>\S+)").Select(match => match.Groups["id"].Value).Distinct().ToArray();

        Assert.Contains("'ContainerRunReview'", invoked);
        Assert.All(invoked, id => Assert.True(
            buttonsOutsideTheScrollingPart.Contains(id), $"{id} is in the scrolling part of the form, so it needs Invoke-ContainerRunButton."));
        Assert.All(buttonsInTheScrollingPart, call => Assert.Contains($"Invoke-ContainerRunButton {call}", form, StringComparison.Ordinal));
        Assert.All(helpersThatBringTheControlIntoViewFirst, name =>
            Assert.Contains("Wait-ContainerRunFormElement", FunctionBody(script, name), StringComparison.Ordinal));
        Assert.Contains("Wait-InViewport", FunctionBody(script, "Wait-ContainerRunFormElement"), StringComparison.Ordinal);
    }

    private static readonly string[] argumentsFunctions =
    [
        "Set-ContainerRunArguments", "Test-ContainerRunText", "Assert-ContainerRunArgumentsField"
    ];

    private static readonly Dictionary<string, string> expectedArguments = new(StringComparer.Ordinal)
    {
        ["correct"] = "OK",
        ["review-never-disables"] = "THREW",
        ["error-never-shown"] = "THREW",
        ["hint-never-shown"] = "THREW",
        ["error-never-clears"] = "THREW",
        ["review-stays-disabled"] = "THREW",
        ["wrong-error-text"] = "THREW",
        ["error-offscreen"] = "THREW",
        ["error-shown-for-valid"] = "THREW"
    };

    private const string argumentsHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        Add-Type -AssemblyName UIAutomationClient
        $script:text = ''
        $script:mode = 'correct'
        function Test-UiElementUnavailable($e) { $false }
        function Get-ResourceValue($key) { "[$key]{0}" }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            for ($i = 0; $i -lt 3; $i++) { $r = & $Block; if ($r) { return $r } }
            throw "timeout: $What"
        }
        function Test-Blank { $script:text -match '(\r?\n){2}' }
        function New-Element($current, $pattern, $children) {
            $e = [pscustomobject] @{ Current = $current; Pattern = $pattern; Children = $children }
            $e | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value { param($p) $this.Pattern }
            $e | Add-Member -MemberType ScriptMethod -Name FindAll -Value { param($s, $c) $this.Children }
            $e
        }
        function By-Id($id) {
            if ($id -eq 'ContainerRunArguments') {
                $pattern = [pscustomobject] @{}
                $pattern | Add-Member -MemberType ScriptMethod -Name SetValue -Value { param($v) $script:text = $v }
                $box = New-Element ([pscustomobject] @{}) $pattern @()
                $box | Add-Member -MemberType ScriptMethod -Name SetFocus -Value { }
                return $box
            }
            if ($id -eq 'ContainerRunReview') {
                $enabled = switch ($script:mode) {
                    'review-never-disables' { $true }
                    'review-stays-disabled' { $false }
                    default { -not (Test-Blank) }
                }
                return New-Element ([pscustomobject] @{ IsEnabled = $enabled }) $null @()
            }
            if ($id -in 'ContainerRunArgumentsError', 'ContainerRunReviewHint') {
                $shown = switch ($script:mode) {
                    'error-never-shown' { $false }
                    'hint-never-shown' { $id -ne 'ContainerRunReviewHint' -and (Test-Blank) }
                    'error-never-clears' { $true }
                    'error-shown-for-valid' { $true }
                    default { Test-Blank }
                }
                $name = if ($script:mode -eq 'wrong-error-text') { 'Something else' } else { '[ContainerRunErrorCommandArgumentEmpty]2' }
                $off = $script:mode -eq 'error-offscreen'
                if ($shown) { return New-Element ([pscustomobject] @{ Name = $name; IsOffscreen = $off }) $null @() }
            }
        }
        """;

    private const string argumentsCases = """
        function Case($name, $mode) {
            $script:mode = $mode
            try { Assert-ContainerRunArgumentsField; Write-Output "$name=OK" } catch { Write-Output "$name=THREW" }
        }
        Case 'correct' 'correct'
        Case 'review-never-disables' 'review-never-disables'
        Case 'error-never-shown' 'error-never-shown'
        Case 'hint-never-shown' 'hint-never-shown'
        Case 'error-never-clears' 'error-never-clears'
        Case 'review-stays-disabled' 'review-stays-disabled'
        Case 'wrong-error-text' 'wrong-error-text'
        Case 'error-offscreen' 'error-offscreen'
        Case 'error-shown-for-valid' 'error-shown-for-valid'
        """;

    private static string[] PowerShellHosts(string? searchPath = null)
    {
        string windows = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        Assert.True(File.Exists(windows), $"Windows PowerShell 5.1 is required for the journey behavior tests: {windows}");
        string? pwsh = (searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, "pwsh.exe")).FirstOrDefault(File.Exists);
        Assert.True(pwsh is not null, "pwsh.exe (PowerShell 7) was not found on PATH; install it to run the journey behavior tests.");
        return [windows, pwsh];
    }

    private static Dictionary<string, string> ParseResults(string output) =>
        output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);

    private static async Task<string> RunHostAsync(string host, string path, TimeSpan timeout, Action<int>? started = null)
    {
        var start = new System.Diagnostics.ProcessStartInfo(host)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in hostArguments.Append(path))
            start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        started?.Invoke(process.Id);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            throw new TimeoutException($"{host} did not finish within {timeout.TotalSeconds:0} seconds.");
        }
        string text = await output;
        Assert.True(process.ExitCode == 0, $"{host}: {text}{await error}");
        return text;
    }

    private static readonly Dictionary<string, string> expectedSetupBehavior = new(StringComparer.Ordinal)
    {
        ["setup-order"] = "Open-SessionFlyout|Invoke-Button:CreateOwnedSessionButton|Continue-DefaultSessionSetup|" +
            "Invoke-Button:PrimaryButton|Assert-RunningOwnedSessionFlyout|Close-SessionFlyout|Select-Navigation:NavigateImages|" +
            "Wait=Run journey create consent title|Visible=[SessionLaunchCreateConnectTitle]PodWin|" +
            "Badge=Run journey owned session|BadgeText=[SessionStatusConnected][SessionStatusOwnedName]{0}",
        ["setup-throws"] = "THREW:setup boom;navigated=False",
        ["connect-assert-throws"] = "THREW:not running;navigated=False"
    };

    private const string setupHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        $script:calls = @()
        $script:throwIn = ''
        $script:waitDescriptions = @()
        $script:visibleNames = @()
        $script:badgeDescriptions = @()
        $script:badgeTexts = @()
        function Step($name) {
            $script:calls += $name
            if ($script:throwIn -eq $name) { throw 'setup boom' }
        }
        function Open-SessionFlyout { Step 'Open-SessionFlyout' }
        function Invoke-Button([string] $Id, [switch] $Prefix, [switch] $Popup) { Step "Invoke-Button:$Id" }
        function Continue-DefaultSessionSetup([string] $Description) { Step 'Continue-DefaultSessionSetup' }
        function Assert-RunningOwnedSessionFlyout([string] $Description, [string] $Text) {
            $script:calls += 'Assert-RunningOwnedSessionFlyout'
            $script:badgeDescriptions += $Description
            $script:badgeTexts += $Text
            if ($script:throwIn -eq 'Assert-RunningOwnedSessionFlyout') { throw 'not running' }
        }
        function Close-SessionFlyout { Step 'Close-SessionFlyout' }
        function Get-ResourceValue([string] $Key) { "[$Key]{0}" }
        function Visible-Name($text) { $script:visibleNames += $text; $true }
        function By-Id($id) { $true }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            $script:waitDescriptions += $What
            & $Block
        }
        function Select-Navigation([string] $Id, [string] $What) {
            $script:calls += "Select-Navigation:$Id"
            throw 'STOP-AT-NAVIGATION'
        }
        """;

    private const string setupCases = """
        function Case($name, [string] $throwIn) {
            $script:calls = @()
            $script:throwIn = $throwIn
            $result = 'COMPLETED'
            try { Assert-ContainerRun } catch { $result = "THREW:$($_.Exception.Message)" }
            if ($result -eq 'THREW:STOP-AT-NAVIGATION') {
                $result = ($script:calls -join '|') +
                    '|Wait=' + ($script:waitDescriptions -join ',') +
                    '|Visible=' + ($script:visibleNames -join ',') +
                    '|Badge=' + ($script:badgeDescriptions -join ',') +
                    '|BadgeText=' + ($script:badgeTexts -join ',')
            }
            else { $result = "$result;navigated=$([bool] ($script:calls -like 'Select-Navigation*'))" }
            Write-Output "$name=$result"
        }
        Case 'setup-order' ''
        Case 'setup-throws' 'Continue-DefaultSessionSetup'
        Case 'connect-assert-throws' 'Assert-RunningOwnedSessionFlyout'
        """;

    private static readonly string[] behaviorFunctions =
    [
        "Get-ContainerRunDialogText", "Get-ContainerRunCalls", "Assert-ContainerRunCalls",
        "Assert-ContainerRunDispatched", "Assert-ContainerRunReview", "Assert-ContainerRunFacts"
    ];

    private static readonly string[] hostArguments = ["-NoProfile", "-NonInteractive", "-File"];

    private static readonly Dictionary<string, string> expectedBehavior = new(StringComparer.Ordinal)
    {
        ["dispatched-one-run"] = "3",
        ["dispatched-two-runs-for-one-confirm"] = "THREW",
        ["dispatched-none"] = "THREW",
        ["dispatched-one-for-two-confirms"] = "THREW",
        ["dispatched-two-for-two"] = "4",
        ["calls-unchanged"] = "OK",
        ["calls-grew"] = "THREW",
        ["calls-shrank"] = "THREW",
        ["calls-transient-loss"] = "3",
        ["dialog-text-absorbs-unavailable"] = "NULL",
        ["dialog-text-rethrows-other"] = "THREW",
        ["review-port-text"] = "PORT 8080 8080",
        ["review-no-port-text"] = "[ContainerRunPortNone]",
        ["review-port-omits-none"] = "True",
        ["review-no-port-omits-explicit"] = "True",
        ["review-default-command"] = "[ContainerRunCommandImageDefault]",
        ["review-typed-arguments"] = "sleep|300",
        ["facts-exit-code"] = "OK",
        ["facts-exit-code-lost"] = "THREW",
        ["facts-exit-code-other"] = "THREW",
        ["facts-exit-code-unexpected"] = "THREW",
        ["facts-step-and-code"] = "OK",
        ["facts-step-lost"] = "THREW",
        ["facts-code-lost"] = "THREW",
        ["facts-code-unexpected"] = "THREW"
    };

    private const string behaviorHarness = """
        $ErrorActionPreference = 'Stop'
        Set-StrictMode -Version Latest
        $script:trace = ''
        $script:failFirst = 0
        $script:byIdMessage = 'unavailable'
        $script:seen = @()
        function Test-UiElementUnavailable($e) { $e.Message -eq 'unavailable' }
        function Start-Sleep { param([int] $Milliseconds) }
        function Wait-ForUi([scriptblock] $Block, [string] $What) {
            for ($i = 0; $i -lt 5; $i++) { $r = & $Block; if ($r) { return $r } }
            throw "timeout: $What"
        }
        function By-Id($id) {
            if ($script:failFirst -gt 0) { $script:failFirst--; throw $script:byIdMessage }
            [pscustomobject] @{ Current = [pscustomobject] @{ ItemStatus = ";Trace=$($script:trace);" } }
        }
        function Visible-Name($text) { $script:seen += $text; $true }
        $script:command = @()
        function Assert-ContainerRunReviewTexts([string[]] $Texts, [string] $What) { $script:command = $Texts }
        function Get-ResourceValue($key) { if ($key -eq 'ContainerRunPortExplicit') { 'PORT {0} {1}' } elseif ($key -like 'ContainerRunOutcome*') { "$key {0}." } else { "[$key]" } }
        """;

    private const string behaviorCases = """
        function Case($name, [scriptblock] $body) {
            try { $value = & $body; Write-Output "$name=$value" } catch { Write-Output "$name=THREW" }
        }
        $a = 'owned:run-list,owned:run-create,owned:run-start'
        Case 'dispatched-one-run' { $script:trace = $a; Assert-ContainerRunDispatched 1 'x' }
        Case 'dispatched-two-runs-for-one-confirm' { $script:trace = "$a,$a"; Assert-ContainerRunDispatched 1 'x' }
        Case 'dispatched-none' { $script:trace = ''; Assert-ContainerRunDispatched 1 'x' }
        Case 'dispatched-one-for-two-confirms' { $script:trace = $a; Assert-ContainerRunDispatched 2 'x' }
        Case 'dispatched-two-for-two' { $script:trace = 'owned:run-list,owned:run-create,owned:run-list,owned:run-create'; Assert-ContainerRunDispatched 2 'x' }
        Case 'calls-unchanged' { $script:trace = $a; Assert-ContainerRunCalls 3 'x'; 'OK' }
        Case 'calls-grew' { $script:trace = $a; Assert-ContainerRunCalls 0 'x'; 'OK' }
        Case 'calls-shrank' { $script:trace = ''; Assert-ContainerRunCalls 3 'x'; 'OK' }
        Case 'calls-transient-loss' { $script:trace = $a; $script:failFirst = 1; (Get-ContainerRunCalls).Count }
        Case 'dialog-text-absorbs-unavailable' { $script:failFirst = 1; $script:byIdMessage = 'unavailable'; if ($null -eq (Get-ContainerRunDialogText)) { 'NULL' } else { 'TEXT' } }
        Case 'dialog-text-rethrows-other' { $script:failFirst = 1; $script:byIdMessage = 'boom'; Get-ContainerRunDialogText }
        $script:failFirst = 0
        Case 'review-port-text' { $script:seen = @(); Assert-ContainerRunReview @{ Image = 'i'; Port = 8080 } 'n'; @($script:seen | Where-Object { $_ -like 'PORT*' })[0] }
        Case 'review-no-port-text' { $script:seen = @(); Assert-ContainerRunReview @{ Image = 'i' } 'n'; @($script:seen | Where-Object { $_ -like '*PortNone*' })[0] }
        Case 'review-port-omits-none' { $script:seen = @(); Assert-ContainerRunReview @{ Image = 'i'; Port = 8080 } 'n'; $script:seen -notcontains '[ContainerRunPortNone]' }
        Case 'review-no-port-omits-explicit' { $script:seen = @(); Assert-ContainerRunReview @{ Image = 'i' } 'n'; -not ($script:seen -like 'PORT*') }
        Case 'review-default-command' { Assert-ContainerRunReview @{ Image = 'i' } 'n'; $script:command -join ',' }
        Case 'review-typed-arguments' { Assert-ContainerRunReview @{ Image = 'i'; Arguments = 'sleep', '300' } 'n'; ($script:command -join ',') -replace "`r`n", '|' }
        $ended = @{ Name = 'x'; ExitCode = 0 }
        $failed = @{ Name = 'x'; Step = 'Create'; Code = '0x800700B7' }
        $step = 'ContainerRunOutcomeFailedStep [LogStepCreate].'
        $code = 'ContainerRunOutcomeErrorCode 0x800700B7.'
        Case 'facts-exit-code' { Assert-ContainerRunFacts $ended 'ContainerRunOutcomeExitedQuicklyCodeMessage 0.'; 'OK' }
        Case 'facts-exit-code-lost' { Assert-ContainerRunFacts $ended 'exited'; 'OK' }
        Case 'facts-exit-code-other' { Assert-ContainerRunFacts $ended 'ContainerRunOutcomeExitedQuicklyCodeMessage 3.'; 'OK' }
        Case 'facts-exit-code-unexpected' { Assert-ContainerRunFacts @{ Name = 'x' } 'ContainerRunOutcomeExitedQuicklyCodeMessage 0.'; 'OK' }
        Case 'facts-step-and-code' { Assert-ContainerRunFacts $failed "$step $code"; 'OK' }
        Case 'facts-step-lost' { Assert-ContainerRunFacts $failed $code; 'OK' }
        Case 'facts-code-lost' { Assert-ContainerRunFacts $failed $step; 'OK' }
        Case 'facts-code-unexpected' { Assert-ContainerRunFacts $ended "ContainerRunOutcomeExitedQuicklyCodeMessage 0. $code"; 'OK' }
        """;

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
