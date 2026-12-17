using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class PhysicalReleaseValidationDocsTests
{
    private const string procedurePath = @"docs\distribution\physical-release-validation.rst";
    private const string resourcesPath = @"src\PodWin.App\Strings\en-US\Resources.resw";

    [Fact]
    public void ProcedureExistsAndIsLinkedFromTheDocsIndex()
    {
        var procedure = SourceTree.Read(procedurePath);
        var index = SourceTree.Read(@"docs\README.rst");

        Assert.Contains("Physical release validation with Microsoft Scout", procedure,
            StringComparison.Ordinal);
        Assert.Contains("physical-release-validation.rst", index, StringComparison.Ordinal);
    }

    [Fact]
    public void EachTrackOwnsItsNumberedStepsAndReportsEveryStepObservably()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadTrack(procedure, "x64", "Track ARM64");
        var arm64 = ReadTrack(procedure, "ARM64", "Earlier qualification evidence");

        Assert.StartsWith("Track x64", x64, StringComparison.Ordinal);
        Assert.Contains("Use a physical x64 Windows PC.", x64, StringComparison.Ordinal);
        Assert.DoesNotContain("Use a physical ARM64 Windows PC.", x64, StringComparison.Ordinal);
        Assert.Contains("Use a physical ARM64 Windows PC.", arm64, StringComparison.Ordinal);
        Assert.DoesNotContain("Use a physical x64 Windows PC.", arm64, StringComparison.Ordinal);
        Assert.DoesNotContain("podwin-qual-arm64", x64, StringComparison.Ordinal);
        Assert.DoesNotContain("podwin-qual-x64", arm64, StringComparison.Ordinal);

        var x64Steps = ReadSteps(x64);
        var arm64Steps = ReadSteps(arm64);
        Assert.Equal(Enumerable.Range(1, 25), x64Steps.Keys);
        Assert.Equal(Enumerable.Range(1, 21), arm64Steps.Keys);

        foreach (var (number, text) in x64Steps.Concat(arm64Steps))
        {
            Assert.Contains("Expected result:", text, StringComparison.Ordinal);
            Assert.Contains("Stop rule:", text, StringComparison.Ordinal);
            Assert.True(text.Length > 180,
                $"Step {number} must give a literal executor observable actions and outcomes.");
        }
    }

    [Fact]
    public void SafetyAndReleaseRulesRemainExplicit()
    {
        var procedure = NormalizeWhitespace(SourceTree.Read(procedurePath));

        Assert.Contains("after every release", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("one physical x64 PC and one physical ARM64 PC", procedure,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("A human is watching and must approve each consent-bearing step.",
            procedure, StringComparison.Ordinal);
        Assert.Contains(WslShutdownRule(), procedure, StringComparison.Ordinal);
        Assert.Contains("PodWin did not create for this test", procedure, StringComparison.Ordinal);
        Assert.Contains("No secrets, tokens, environment values, container logs, inspect payloads",
            procedure, StringComparison.Ordinal);
        Assert.Contains("If Developer Mode is off", procedure, StringComparison.Ordinal);
        Assert.Contains("If makeappx.exe is not found", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryStrongUiTokenEqualsAnEnglishResourceValue()
    {
        var procedure = SourceTree.Read(procedurePath);
        var root = ReadResources();
        var values = root.Descendants("data")
            .Select(element => element.Element("value")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToHashSet(StringComparer.Ordinal);
        var tokens = Regex.Matches(
            procedure,
            @"\*\*(?<token>.+?)\*\*",
            RegexOptions.Singleline | RegexOptions.CultureInvariant)
            .Select(match => NormalizeWhitespace(match.Groups["token"].Value));

        foreach (var token in tokens)
        {
            Assert.True(values.Contains(token),
                $"Strong token '{token}' is neither an exact en-US resource value nor an allowed non-UI token. " +
                "The procedure intentionally uses decoded resource values exactly; it does not normalize accelerators or ellipses.");
        }
    }

    [Fact]
    public void ResourceLabelsAreBoundInsideTheStepThatUsesThem()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));
        var root = ReadResources();

        AssertBindings(root, x64, arm64,
        [
            new("SessionLaunchCreateButton.Content", 6, 6),
            new("SessionSetupDialog.Title", 6, 6),
            new("SessionSetupDialog.PrimaryButtonText", 6, 6),
            new("SessionLaunchCreateConnectTitle", 6, 6),
            new("SessionLaunchCreateConnectConfirm", 6, 6),
            new("SessionFlyoutRetainedSession", 6, 6),
            new("SessionLaunchReconnectButton.Content", 6, 6),
            new("SessionLaunchReconnectConnectTitle", 6, 6),
            new("SessionLaunchReconnectConnectConfirm", 6, 6),
            new("SessionStorageEmptyPrivateRoot", 6, 6),
            new("SessionStatusRetainedUnusable", 6, 6),
            new("ImagesPullOpenIdleLabel", 7, 7),
            new("ImagePullDialog.PrimaryButtonText", 7, 7),
            new("ImagePullConfirmButton", 7, 7),
            new("ImageRunAction.Text", 9, 9),
            new("ImageRunAction.AutomationProperties.Name", 9, 9),
            new("ContainerRunDialog.Title", 9, 9),
            new("ContainerRunDialog.PrimaryButtonText", 9, 9),
            new("ContainerRunName.Header", 9, 9),
            new("ContainerRunArguments.Header", 9, 9),
            new("ContainerRunArgumentsHelp.Text", 9, 9),
            new("ContainerRunPublish.Header", 9, 9),
            new("ContainerRunPublish.OnContent", 9, 9),
            new("ContainerRunHostPort.Header", 9, 9),
            new("ContainerRunContainerPort.Header", 9, 9),
            new("ContainerRunErrorNameRequired", 9, 9),
            new("ContainerRunErrorNameInvalid", 9, 9),
            new("ContainerRunErrorCommandArgumentEmpty", 9, 9),
            new("ContainerRunErrorPortMappingRequired", 9, 9),
            new("ContainerRunPublish.OffContent", 10, 10),
            new("ConsentFieldSession", 11, 11),
            new("ContainerRunConsentTitle", 11, 11),
            new("ContainerRunFieldImage", 11, 11),
            new("ContainerRunFieldImageId", 11, 11),
            new("ContainerRunFieldName", 11, 11),
            new("ContainerRunFieldCommand", 11, 11),
            new("ContainerRunFieldNetwork", 11, 11),
            new("ContainerRunFieldPort", 11, 11),
            new("ContainerRunNetworkBridged", 11, 11),
            new("ContainerRunConsentPrimary", 11, 11),
            new("ContainerRunPortExplicit", 14, 13),
            new("ContainerRunPortNone", 11, 11),
            new("ContainerRunOutcomeRunningTitle", 12, 12),
            new("ContainerRunOutcomeRunningMessage", 12, 12),
            new("ContainerLogsFollowLabel.Text", 13, 12),
            new("ContainerLogsFollowPrompt.Content", 13, 12),
            new("ContainersRestartTitle", 15, 14),
            new("ContainersRestartConfirm", 15, 14),
            new("ContainersStopTitle", 15, 14),
            new("ContainersStopConfirm", 15, 14),
            new("ContainersStartTitle", 15, 14),
            new("ContainersStartConfirm", 15, 14),
            new("ContainersDeleteTitle", 16, 15),
            new("ContainersDeleteConfirm", 16, 15),
            new("ResourceUsageConsentTitle", 17, 16),
            new("ResourceUsageConsentConfirm", 17, 16),
            new("ContainerReadResourceUsage.Content", 17, 16),
            new("SessionEventsAction.Content", 18, 16),
            new("SessionEventsDialog.PrimaryButtonText", 18, 16),
            new("NetworksDeleteTitle", 19, 17),
            new("NetworksDeleteConfirm", 19, 17),
            new("ImageRemoveAction.Text", 23, 20),
            new("ImagesRemoveTitle", 23, 20),
            new("ImagesRemoveConfirm", 23, 20),
            new("SessionLaunchTerminateButton.Content", 23, 20),
            new("SessionLaunchTerminateTitle", 23, 20),
            new("SessionLaunchTerminateConfirm", 23, 20),
        ]);
    }

    [Fact]
    public void CreateAndReconnectHaveUnambiguousStopRulesInBothTracks()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        foreach (var (steps, architecture) in new[]
        {
            (x64, "x64"),
            (arm64, "arm64"),
        })
        {
            var step = steps[6];
            Assert.Matches(
                $@"If the retained session name shown in the confirmation is not\s+``podwin-qual-{architecture}``,\s*STOP:\s*do not reconnect and do not terminate;\s*ask the watcher\.",
                step);
            Assert.Contains("A retained PodWin session exists on this PC.", step,
                StringComparison.Ordinal);
            Assert.Contains("**Reconnect** is enabled", step, StringComparison.Ordinal);
            Assert.Contains("**An empty private session folder is blocking creation. Remove the empty folder, then choose Create session.**",
                step, StringComparison.Ordinal);
            Assert.Contains("**Retained PodWin session data cannot be reused**", step,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RunValidationPinsToggleOrderErrorsAndDecidablePortCases()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[9];
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"))[9];

        foreach (var step in new[] { x64, arm64 })
        {
            var on = step.IndexOf("Turn **Publish one port to this PC only** **On**",
                StringComparison.Ordinal);
            var firstPortCase = step.IndexOf("Host port 0", StringComparison.Ordinal);
            Assert.True(on >= 0 && firstPortCase > on,
                "Port publishing must be turned on before the first port-value test.");
            Assert.Contains("Host port 0 while Container port is 80", step,
                StringComparison.Ordinal);
            Assert.Contains("Host port 70000 while Container port is 80", step,
                StringComparison.Ordinal);
            Assert.Contains("Container port 0 while Host port is 18080", step,
                StringComparison.Ordinal);
            Assert.Contains("Container port 70000 while Host port is 18080", step,
                StringComparison.Ordinal);
            Assert.Contains("Host port is 18080 and Container port is empty", step,
                StringComparison.Ordinal);
            Assert.Contains("Container port is 80 and Host port is empty", step,
                StringComparison.Ordinal);
            Assert.Contains("**Enter both a host port and a container port.**", step,
                StringComparison.Ordinal);
            Assert.Contains("clamps to 1", step, StringComparison.Ordinal);
            Assert.Contains("clamps to 65535", step, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Arm64NativeProcessCheckFollowsInstallAndLaunchAndAboutMakesNoArchitectureClaim()
    {
        var rawProcedure = SourceTree.Read(procedurePath);
        var procedure = NormalizeWhitespace(rawProcedure);
        var arm64 = ReadSteps(ReadTrack(rawProcedure, "ARM64", "Earlier qualification evidence"));

        var install = arm64[3];
        var taskManager = arm64[4];
        Assert.Contains("install", install, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("launch", install, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("After PodWin is running", taskManager, StringComparison.Ordinal);
        Assert.Contains("Task Manager", taskManager, StringComparison.Ordinal);
        Assert.Contains("native ARM64", taskManager, StringComparison.Ordinal);
        Assert.DoesNotMatch(
            new Regex(
                @"Settings > About[^.\r\n]*(?:shows|records|reports|verifies)(?!\s+no\b)[^.\r\n]*architecture",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            procedure);
        Assert.Contains("Settings > About shows no architecture", procedure,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CleanupTerminatesOnlyTheNamedFixtureAndRetainsItsDisks()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[23];
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"))[20];

        foreach (var (step, architecture) in new[] { (x64, "x64"), (arm64, "arm64") })
        {
            Assert.Contains("this track created or reconnected", step,
                StringComparison.Ordinal);
            Assert.Contains($"``podwin-qual-{architecture}``", step, StringComparison.Ordinal);
            Assert.Contains("Never terminate any other pre-existing session", step,
                StringComparison.Ordinal);
            Assert.Matches(
                $@"If the selected session is not ``podwin-qual-{architecture}``,\s*STOP:\s*do not terminate it and leave it unchanged",
                step);
            Assert.Contains("**Terminate** (Alt+Y)", step, StringComparison.Ordinal);
            Assert.Contains("**Terminate {0} (ID {1})?**", step, StringComparison.Ordinal);
            Assert.Contains("**Terminate session**", step, StringComparison.Ordinal);
            Assert.Contains("Disks are retained", step, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TracksAreLiteralAndDoNotDelegateStepsAcrossTheArchitectureBoundary()
    {
        var procedure = SourceTree.Read(procedurePath);
        var tracks = new[]
        {
            ReadTrack(procedure, "x64", "Track ARM64"),
            ReadTrack(procedure, "ARM64", "Earlier qualification evidence"),
        };

        foreach (var track in tracks)
        {
            Assert.DoesNotMatch(
                new Regex(
                    @"\b(?:same as|as above)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                track);
            Assert.DoesNotContain("the other track", track, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("same phase-specific method", track,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("same single CLI", track, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void RunArgumentsUseThreeLinesAndNoShellQuotedOneLine()
    {
        var procedure = SourceTree.Read(procedurePath);
        var block = @"[ \t]+sh\r?\n[ \t]+-c\r?\n[ \t]+i=0; while true; do echo tick \$i; i=\$\(\(i\+1\)\); sleep 2; done";

        Assert.Equal(4, Regex.Count(
            procedure,
            @"(?m)^" + block + "\r?$",
            RegexOptions.CultureInvariant));
        Assert.DoesNotContain("sh -c \"i=0;", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureUsesNoPinnedStoreVersionLiteral()
    {
        var procedure = SourceTree.Read(procedurePath);
        var runbook = SourceTree.Read(@"docs\distribution\store-submission-runbook.rst");
        var pin = Regex.Match(
            runbook,
            @"(?m)^The complete (?<version>[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+) pin set is:",
            RegexOptions.CultureInvariant);

        Assert.True(pin.Success, "The Store runbook pin heading was not found.");
        Assert.DoesNotContain(pin.Groups["version"].Value, procedure, StringComparison.Ordinal);
    }

    private static string ReadTrack(string procedure, string track, string nextHeading)
    {
        var heading = Regex.Match(
            procedure,
            $@"(?m)^Track {Regex.Escape(track)}\r?\n-+\r?\n",
            RegexOptions.CultureInvariant);
        Assert.True(heading.Success, $"Track {track} heading was not found.");
        var end = procedure.IndexOf($"\n{nextHeading}", heading.Index, StringComparison.Ordinal);
        Assert.True(end >= 0, $"The end marker '{nextHeading}' was not found after Track {track}.");
        return procedure[heading.Index..end].TrimEnd();
    }

    private static SortedDictionary<int, string> ReadSteps(string track)
    {
        var matches = Regex.Matches(
            track,
            @"(?m)^(?<number>[1-9][0-9]*)\. (?<title>[^\r\n]+)\r?$",
            RegexOptions.CultureInvariant);
        Assert.NotEmpty(matches);
        var steps = new SortedDictionary<int, string>();

        for (var index = 0; index < matches.Count; index++)
        {
            var match = matches[index];
            var end = index + 1 < matches.Count ? matches[index + 1].Index : track.Length;
            var number = int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
            Assert.True(steps.TryAdd(number, NormalizeWhitespace(track[match.Index..end])),
                $"Step {number} is duplicated.");
        }

        return steps;
    }

    private static XElement ReadResources() =>
        XDocument.Parse(SourceTree.Read(resourcesPath)).Root
        ?? throw new InvalidOperationException("English Resources.resw has no root.");

    private static string ResourceValue(XElement root, string key)
    {
        var value = root.Descendants("data")
            .SingleOrDefault(element => (string?)element.Attribute("name") == key)
            ?.Element("value")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(value), $"English resource '{key}' was not found.");
        return value!;
    }

    private static void AssertBindings(
        XElement root,
        SortedDictionary<int, string> x64,
        SortedDictionary<int, string> arm64,
        IEnumerable<ResourceBinding> bindings)
    {
        foreach (var binding in bindings)
        {
            var expected = $"**{ResourceValue(root, binding.Key)}**";
            Assert.Contains(expected, x64[binding.X64Step], StringComparison.Ordinal);
            Assert.Contains(expected, arm64[binding.Arm64Step], StringComparison.Ordinal);
        }
    }

    private static string WslShutdownRule() =>
        "Never run ``" + new string(['w', 's', 'l', ' ', '-', '-', 's', 'h', 'u', 't', 'd', 'o', 'w', 'n', '`', '`']);

    private static string NormalizeWhitespace(string value) =>
        Regex.Replace(value, @"\s+", " ", RegexOptions.CultureInvariant).Trim();

    private sealed record ResourceBinding(string Key, int X64Step, int Arm64Step);
}
