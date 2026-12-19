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
        Assert.DoesNotMatch(
            new Regex(@"\p{P} {2,}Stop rule:", RegexOptions.CultureInvariant),
            procedure);

        Assert.StartsWith("Track x64", x64, StringComparison.Ordinal);
        Assert.Contains("Use a physical x64 Windows PC.", x64, StringComparison.Ordinal);
        Assert.DoesNotContain("Use a physical ARM64 Windows PC.", x64, StringComparison.Ordinal);
        Assert.Contains("Use a physical ARM64 Windows PC.", arm64, StringComparison.Ordinal);
        Assert.DoesNotContain("Use a physical x64 Windows PC.", arm64, StringComparison.Ordinal);
        Assert.DoesNotContain("podwin-qual-arm64", x64, StringComparison.Ordinal);
        Assert.DoesNotContain("podwin-qual-x64", arm64, StringComparison.Ordinal);

        var x64Steps = ReadSteps(x64);
        var arm64Steps = ReadSteps(arm64);
        Assert.Equal(Enumerable.Range(1, 26), x64Steps.Keys);
        Assert.Equal(Enumerable.Range(1, 21), arm64Steps.Keys);

        foreach (var (number, text) in x64Steps.Concat(arm64Steps))
        {
            Assert.Contains("Expected result:", text, StringComparison.Ordinal);
            Assert.Contains("Stop rule:", text, StringComparison.Ordinal);
            Assert.DoesNotContain("  Stop rule:", text, StringComparison.Ordinal);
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
        Assert.Contains(
            "The only software installation allowed is the named PodWin package of the selected phase, installed by the watcher or by Scout with the watcher's explicit approval of the exact command.",
            procedure, StringComparison.Ordinal);
        Assert.Contains("Install no other software.", procedure, StringComparison.Ordinal);
        Assert.Contains(
            "The only CLI mutation allowed is the named network fixture command in the optional extended check.",
            procedure, StringComparison.Ordinal);
        Assert.Contains("If Developer Mode is off", procedure, StringComparison.Ordinal);
        Assert.Contains("If makeappx.exe is not found", procedure, StringComparison.Ordinal);
        Assert.Contains("keep the environment values hidden", procedure,
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("if environment values become visible", procedure,
            StringComparison.OrdinalIgnoreCase);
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
                $"Strong token '{token}' is not an exact en-US resource value. " +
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
            new("SessionLaunchCreateButton.Content", 7, 6),
            new("SessionSetupDialog.Title", 7, 6),
            new("SessionSetupDialog.PrimaryButtonText", 7, 6),
            new("SessionSetupMemory.Header", 7, 6),
            new("SessionLaunchCreateConnectTitle", 7, 6),
            new("SessionLaunchCreateConnectConfirm", 7, 6),
            new("SessionFlyoutRetainedSession", 7, 6),
            new("SessionLaunchReconnectButton.Content", 7, 6),
            new("SessionLaunchReconnectConnectTitle", 7, 6),
            new("SessionLaunchReconnectConnectConfirm", 7, 6),
            new("SessionStorageEmptyPrivateRoot", 7, 6),
            new("SessionStatusRetainedUnusable", 7, 6),
            new("ImagesPullOpenIdleLabel", 8, 7),
            new("ImagePullReference.Header", 8, 7),
            new("ImagePullDialog.PrimaryButtonText", 8, 7),
            new("ImagePullConfirmationTitle", 8, 7),
            new("ImagePullConfirmButton", 8, 7),
            new("ImagePullReference.Header", 9, 8),
            new("ImagePullDialog.PrimaryButtonText", 9, 8),
            new("ImagePullConfirmationTitle", 9, 8),
            new("ImagePullConfirmButton", 9, 8),
            new("ImageRunAction.Text", 10, 9),
            new("ImageRunAction.AutomationProperties.Name", 10, 9),
            new("ContainerRunDialog.Title", 10, 9),
            new("ContainerRunDialog.PrimaryButtonText", 10, 9),
            new("ContainerRunName.Header", 10, 9),
            new("ContainerRunArguments.Header", 10, 9),
            new("ContainerRunArgumentsHelp.Text", 10, 9),
            new("ContainerRunPublish.Header", 10, 9),
            new("ContainerRunPublish.OnContent", 10, 9),
            new("ContainerRunHostPort.Header", 10, 9),
            new("ContainerRunContainerPort.Header", 10, 9),
            new("ContainerRunErrorNameRequired", 10, 9),
            new("ContainerRunErrorNameInvalid", 10, 9),
            new("ContainerRunErrorCommandArgumentEmpty", 10, 9),
            new("ContainerRunErrorPortHostPortOutOfRange", 10, 9),
            new("ContainerRunErrorPortContainerPortOutOfRange", 10, 9),
            new("ContainerRunPublish.OffContent", 11, 10),
            new("ConsentFieldSession", 12, 11),
            new("ContainerRunConsentTitle", 12, 11),
            new("ContainerRunFieldImage", 12, 11),
            new("ContainerRunFieldImageId", 12, 11),
            new("ContainerRunFieldName", 12, 11),
            new("ContainerRunFieldCommand", 12, 11),
            new("ContainerRunFieldNetwork", 12, 11),
            new("ContainerRunFieldPort", 12, 11),
            new("ContainerRunNetworkBridged", 12, 11),
            new("ContainerRunConsentPrimary", 12, 11),
            new("ContainerRunPortExplicit", 15, 13),
            new("ContainerRunPortNone", 12, 11),
            new("ContainerRunOutcomeRunningTitle", 13, 12),
            new("ContainerRunOutcomeRunningMessage", 13, 12),
            new("ContainerLogsFollowLabel.Text", 14, 12),
            new("ContainerLogsFollowPrompt.Content", 14, 12),
            new("ContainersRestartTitle", 16, 14),
            new("ContainersRestartConfirm", 16, 14),
            new("ContainersStopTitle", 16, 14),
            new("ContainersStopConfirm", 16, 14),
            new("ContainersStartTitle", 16, 14),
            new("ContainersStartConfirm", 16, 14),
            new("ContainersDeleteTitle", 17, 15),
            new("ContainersDeleteConfirm", 17, 15),
            new("ResourceUsageConsentTitle", 18, 16),
            new("ResourceUsageConsentConfirm", 18, 16),
            new("ContainerReadResourceUsage.Content", 18, 16),
            new("VolumesReadInventoryAction", 21, 18),
            new("NetworksRead.Content", 20, 17),
            new("NetworksConfirmRead", 20, 17),
            new("SessionEventsAction.Content", 19, 16),
            new("SessionEventsDialog.PrimaryButtonText", 19, 16),
            new("NetworksDeleteTitle", 20, 17),
            new("NetworksDeleteConfirm", 20, 17),
            new("ImageRemoveAction.Text", 24, 20),
            new("ImagesRemoveTitle", 24, 20),
            new("ImagesRemoveConfirmOne", 24, 20),
            new("SessionLaunchTerminateButton.Content", 24, 20),
            new("SessionLaunchTerminateTitle", 24, 20),
            new("SessionLaunchTerminateConfirm", 24, 20),
        ]);
    }

    [Fact]
    public void CreateAndReconnectHaveUnambiguousStopRulesInBothTracks()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        foreach (var (steps, architecture, number) in new[]
        {
            (x64, "x64", 7),
            (arm64, "arm64", 6),
        })
        {
            var step = steps[number];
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
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[10];
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"))[9];

        foreach (var step in new[] { x64, arm64 })
        {
            var on = step.IndexOf("Turn **Publish one port to this PC only** **On**",
                StringComparison.Ordinal);
            var firstPortCase = step.IndexOf("Host port 0", StringComparison.Ordinal);
            Assert.True(on >= 0 && firstPortCase > on,
                "Port publishing must be turned on before the first port-value test.");
            Assert.DoesNotContain("**Enter both a host port and a container port.**", step,
                StringComparison.Ordinal);
            Assert.Matches(
                @"Host port 0 while Container port is 80: .*?clamps to 1 and \*\*Review\*\* remains enabled because both ports are then valid\.",
                step);
            Assert.Matches(
                @"Host port 70000 while Container port is 80: .*?clamps to 65535 and \*\*Review\*\* remains enabled because both ports are then valid\.",
                step);
            Assert.Matches(
                @"Container port 0 while Host port is 18080: .*?clamps to 1 and \*\*Review\*\* remains enabled because both ports are then valid\.",
                step);
            Assert.Matches(
                @"Container port 70000 while Host port is 18080: .*?clamps to 65535 and \*\*Review\*\* remains enabled because both ports are then valid\.",
                step);
            Assert.Matches(
                @"Host port is 18080 and Container port is empty: expect \*\*Enter a container port from 1 to 65535\.\*\* and disabled \*\*Review\*\*\.",
                step);
            Assert.Matches(
                @"Container port is 80 and Host port is empty: expect \*\*Enter a host port from 1 to 65535\.\*\* and disabled \*\*Review\*\*\.",
                step);
            Assert.Equal(2, Regex.Count(step, @"clamps to 1\b", RegexOptions.CultureInvariant));
            Assert.Equal(2, Regex.Count(step, @"clamps to 65535\b", RegexOptions.CultureInvariant));
            Assert.DoesNotContain("never clamps", step, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void NetworkMutationCommandsNameTheExactFixtureSessionAndRequireReadConsent()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[20];
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"))[17];

        Assert.Contains("wslc --session podwin-qual-x64 network create podwin-qual-net1",
            x64, StringComparison.Ordinal);
        Assert.Contains("wslc --session podwin-qual-arm64 network create podwin-qual-net1",
            arm64, StringComparison.Ordinal);

        foreach (var step in new[] { x64, arm64 })
        {
            Assert.Contains("watcher approval before running it", step,
                StringComparison.OrdinalIgnoreCase);
            Assert.Contains("choose **Read networks**", step, StringComparison.Ordinal);
            Assert.Contains("approve its consent", step, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("owner-provided and is not documented by Microsoft Learn", step,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("not verified by the repository or Microsoft Learn", step,
                StringComparison.OrdinalIgnoreCase);
            Assert.Contains("do not improvise a replacement", step,
                StringComparison.OrdinalIgnoreCase);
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
        Assert.Contains("Settings > About shows no running-process architecture", procedure,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ScoutPhaseBRecordsStoreUpdateResetAndRetention()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        foreach (var (steps, number) in new[] { (x64, 25), (arm64, 21) })
        {
            Assert.Contains("Update in place", steps[number],
                StringComparison.Ordinal);
            Assert.Contains("Settings > Apps > PodWin > Reset", steps[number],
                StringComparison.Ordinal);
            Assert.Contains("Never delete retained session data.", steps[number],
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ScoutRowsR34R35R39AndAltQNameRemainPinned()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        Assert.Contains("Clean up the owned session and images", x64[24],
            StringComparison.Ordinal);
        Assert.Contains("Update in place", x64[25],
            StringComparison.Ordinal);
        Assert.Contains("Update in place", arm64[21],
            StringComparison.Ordinal);

        foreach (var step in new[] { x64[20], arm64[17] })
        {
            Assert.Contains(
                "Delete is unavailable because built-in networks cannot be deleted.",
                step, StringComparison.Ordinal);
        }

        Assert.Contains("inventory is displayed without a volume mutation", x64[21],
            StringComparison.Ordinal);
        Assert.Contains("inventory is read-only", arm64[18],
            StringComparison.Ordinal);
        Assert.Contains("record read-only inventory", x64[21],
            StringComparison.Ordinal);
        Assert.Contains("record read-only inventory", arm64[18],
            StringComparison.Ordinal);
        Assert.Contains("keep the environment values hidden", x64[14],
            StringComparison.Ordinal);
        Assert.Contains("keep the environment values hidden", arm64[12],
            StringComparison.Ordinal);

        Assert.Contains("**WSLc session status**", procedure,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Open the session status button", procedure,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutabilityNotesPinControlLocationsAndActionWording()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        foreach (var step in new[] { x64[20], arm64[17] })
        {
            var read = step.IndexOf("On Networks, choose **Read networks** and approve its consent",
                StringComparison.Ordinal);
            var menu = step.IndexOf("open the row actions menu of a built-in network",
                StringComparison.Ordinal);
            var unavailable = step.IndexOf(
                "``Delete is unavailable because built-in networks cannot be deleted.``",
                StringComparison.Ordinal);
            Assert.True(read >= 0 && menu > read && unavailable > menu,
                "The built-in network notice must follow the network read and name its row-menu location.");
        }

        foreach (var (steps, number) in new[] { (x64, 21), (arm64, 18) })
        {
            Assert.Contains("On Volumes, choose **Read volume inventory**",
                steps[number], StringComparison.Ordinal);
        }

        Assert.Contains(
            "Open **WSLc session status** (Alt+Q), then choose **Watch session events**",
            x64[19], StringComparison.Ordinal);
        Assert.Contains(
            "Open **WSLc session status** (Alt+Q), then optionally choose **Watch session events**",
            arm64[16], StringComparison.Ordinal);
        foreach (var step in new[] { x64[19], arm64[16] })
        {
            Assert.Contains(
                "if **Watch session events** is not shown or stays disabled while PodWin shows the owned connected session, " +
                "record ``Fail`` with the exact on-screen state and stop; do not improvise",
                step, StringComparison.Ordinal);
            Assert.DoesNotContain("In the main window header, choose **Watch session events**",
                step, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(
            new Regex(
                @"\bopen \*\*Run image\*\*|\bOpen [^\r\n]* in \*\*Run image\*\*",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            procedure);
        Assert.Contains("choose **Run…**. In the **Run image** dialog", x64[11],
            StringComparison.Ordinal);
        Assert.Contains("choose **Run…**. In the **Run image** dialog", arm64[10],
            StringComparison.Ordinal);
    }

    [Fact]
    public void BothTracksMeasureProcessArchitectureAfterInstallAndLaunch()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[4];
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"))[4];

        foreach (var (step, architecture) in new[] { (x64, "x64"), (arm64, "ARM64") })
        {
            Assert.Contains("After PodWin is running from step 3", step, StringComparison.Ordinal);
            Assert.Contains("Task Manager > Details", step, StringComparison.Ordinal);
            Assert.Contains($"Architecture says ``{architecture}``", step, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CleanupTerminatesOnlyTheNamedFixtureAndRetainsItsDisks()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"))[24];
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
            Assert.DoesNotContain("select only", step, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("**Remove images**", step, StringComparison.Ordinal);
            Assert.Contains("remove each image separately", step,
                StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void PullFlowsTypeIntoTheReferenceFieldAndVerifyTheExactConfirmation()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        foreach (var (steps, alpineNumber, nginxNumber) in new[]
        {
            (x64, 8, 9),
            (arm64, 7, 8),
        })
        {
            AssertPullStep(steps[alpineNumber], "alpine:latest");
            AssertPullStep(steps[nginxNumber], "nginx:alpine");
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
            Assert.Single(Regex.Matches(
                track,
                @"(?m)^[A-Za-z][^\r\n]*\r?\n(?:-+|~+)\r?$",
                RegexOptions.CultureInvariant));
            Assert.DoesNotMatch(
                new Regex(
                    @"\b(?:same as|as above)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                track);
            Assert.DoesNotContain("the other track", track, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("same phase-specific method", track,
                StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("same single CLI", track, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Repeat x64 step", track, StringComparison.OrdinalIgnoreCase);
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
    public void ColdReadDetailsStayExecutableAndHonest()
    {
        var procedure = SourceTree.Read(procedurePath);
        var x64 = ReadSteps(ReadTrack(procedure, "x64", "Track ARM64"));
        var arm64 = ReadSteps(ReadTrack(procedure, "ARM64", "Earlier qualification evidence"));

        Assert.Contains("if present", x64[1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("between lines 1 and 2", x64[10], StringComparison.Ordinal);
        Assert.Contains("choose Cancel", x64[10], StringComparison.Ordinal);
        Assert.Contains("between lines 1 and 2", arm64[9], StringComparison.Ordinal);
        Assert.Contains("choose Cancel", arm64[9], StringComparison.Ordinal);
        Assert.Contains("On Containers, choose **Read resource usage**", arm64[16],
            StringComparison.Ordinal);
        Assert.Contains("case-insensitive", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Honest limits section", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("watcher confirms Developer Mode in Settings", procedure,
            StringComparison.Ordinal);
        Assert.Contains("Scout never changes it", procedure, StringComparison.Ordinal);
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

    private static void AssertPullStep(string step, string reference)
    {
        Assert.Contains($"type ``{reference}`` into **Image reference**", step,
            StringComparison.Ordinal);
        Assert.Contains("choose **Review pull…**", step, StringComparison.Ordinal);
        Assert.Contains($"verify **Pull this image?** names ``{reference}``", step,
            StringComparison.Ordinal);
        Assert.Contains("choose **Pull image**", step, StringComparison.Ordinal);
    }

    private static string WslShutdownRule() =>
        "Never run ``" + new string(['w', 's', 'l', ' ', '-', '-', 's', 'h', 'u', 't', 'd', 'o', 'w', 'n', '`', '`']);

    private static string NormalizeWhitespace(string value) =>
        Regex.Replace(value, @"\s+", " ", RegexOptions.CultureInvariant).Trim();

    private sealed record ResourceBinding(string Key, int X64Step, int Arm64Step);
}
