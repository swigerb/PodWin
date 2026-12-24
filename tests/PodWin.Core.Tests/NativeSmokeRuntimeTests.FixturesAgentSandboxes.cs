using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task LargeInventoryServesTheSameThousandRowsOnEveryReadWithoutFailure()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.LargeInventoryArgument]);
        var client = new WslcClient(fake);
        var session = Assert.Single((await client.DiscoverAsync(CancellationToken.None)).Sessions);

        var first = await client.ReadInventoryAsync(session, CancellationToken.None);
        var second = await client.ReadInventoryAsync(session, CancellationToken.None);

        foreach (var inventory in new[] { first, second })
        {
            Assert.Equal(1000, inventory.Containers.Count);
            Assert.Equal(1000, inventory.Images.Count);
            Assert.Equal("smoke-web-0000", inventory.Containers[0].Name);
            Assert.Equal("smoke-web-0999", inventory.Containers[^1].Name);
            Assert.Equal("smoke-0000", inventory.Images[0].Repository);
            Assert.Equal("smoke-0999", inventory.Images[^1].Repository);
            Assert.Equal(1000, inventory.Containers.Select(container => container.Id).Distinct(StringComparer.Ordinal).Count());
        }

        Assert.Equal(first.Containers, second.Containers);
        Assert.Equal(first.Images, second.Images);
        Assert.Equal(4, fake.InventoryReads);
        Assert.DoesNotContain("-fail", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void RetainedReusableProbeIsOptInAndMatchesOnlyTheShippedRequest()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.RetainedReusableArgument]);
        var trace = fake.Trace;

        Assert.Equal(
            RetainedSessionProbeResult.Reusable,
            fake.ProbeRetainedSession(NativeSmokeRuntime.OwnedRequest));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("Other", 2, 2048)));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("PodWin", 4, 2048)));
        Assert.Equal(
            RetainedSessionProbeResult.Unusable,
            fake.ProbeRetainedSession(new("PodWin", 2, 4096)));
        Assert.Equal(trace, fake.Trace);
        Assert.Throws<NotSupportedException>(
            () => fake.OpenExisting(NativeSmokeRuntime.OwnedRequest));
        Assert.Equal(
            RetainedSessionProbeResult.None,
            NativeSmokeRuntime.FromArguments([]).ProbeRetainedSession(
                NativeSmokeRuntime.OwnedRequest));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartFailureArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void RetainedReusableRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.RetainedReusableArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.RetainedReusableArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartFailureArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void UpdateRestartRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.UpdateRestartArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.UpdateRestartArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void UpdateRestartFailureRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartFailureArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.UpdateRestartFailureArgument]));
    }

    [Fact]
    public void RetainedReusableHarnessRequiresExitWithinTenSecondsAndNeverConfirms()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER RetainedReusableCancelRaceClose", source,
            StringComparison.Ordinal);
        Assert.Contains("The close must be remembered, resume after the", source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("expected to fail before the production close-path fix lands",
            source, StringComparison.Ordinal);
        foreach (var scenario in new[]
                 {
                     "RetainedReusablePlainClose", "RetainedReusableClose",
                     "RetainedReusableSettingsClose", "RetainedReusableCancelRaceClose"
                 })
        {
            Assert.Contains($"if (${scenario} -and $Maximize)", source,
                StringComparison.Ordinal);
        }

        const string launch = "if ($RetainedReusablePlainClose -or $RetainedReusableClose -or " +
            "$RetainedReusableSettingsClose -or $RetainedReusableCancelRaceClose) " +
            "{ $startInfo.Arguments = '--native-smoke-retained-reusable' }";
        Assert.Equal(1, source.Split(launch).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(launch, StringComparison.Ordinal);
        var process = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && process > selection);

        var body = FunctionBody(source, "function Assert-RetainedReusableClose(");
        Assert.Contains("$script:phase =", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    $phase =", body, StringComparison.Ordinal);
        Assert.Contains("$window.Current.NativeWindowHandle", body, StringComparison.Ordinal);
        Assert.Contains("$process.Refresh()", body, StringComparison.Ordinal);
        Assert.Contains("$process.MainWindowHandle -ne $launchHandle", body,
            StringComparison.Ordinal);
        Assert.Contains("$process.CloseMainWindow()", body, StringComparison.Ordinal);
        Assert.Contains("while (-not $process.WaitForExit(100))", body, StringComparison.Ordinal);
        Assert.Contains("10000", body, StringComparison.Ordinal);
        Assert.Contains(
            "Visible-Name 'Close PodWin and release its session?'", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "Visible-Name 'Close PodWin and release its session after an unknown outcome?'",
            body, StringComparison.Ordinal);
        Assert.Contains("RetainedReusableCloseFailed;", body, StringComparison.Ordinal);
        Assert.Contains(
            "\"PodWin did not exit within 10 s after CloseMainWindow ($Variant).\"",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'PrimaryButton'", body, StringComparison.Ordinal);

        Assert.Contains("Assert-Calls 0 $startupTrace", body, StringComparison.Ordinal);

        var race = body.IndexOf("if ($Variant -eq 'CancelRace')", StringComparison.Ordinal);
        var canceled = body.IndexOf(
            "Invoke-Button 'CloseButton'", race, StringComparison.Ordinal);
        var close = body.IndexOf(
            "if (-not $process.CloseMainWindow())", canceled, StringComparison.Ordinal);
        var elseBranch = body.IndexOf("\n            else {", race, StringComparison.Ordinal);
        Assert.True(race >= 0 && canceled > race && close > canceled && elseBranch > close);
        var immediate = body[canceled..close];
        Assert.DoesNotContain("Wait-ForUi", immediate, StringComparison.Ordinal);
        Assert.Contains(
            "Invoke-Button 'CloseButton'\n                if (-not $process.CloseMainWindow())",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageMutationHarnessScenariosUseResolverAndRunAlone()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");

        Assert.Contains("\n    [switch] $ImageRemove,", source, StringComparison.Ordinal);
        Assert.Contains("\n    [switch] $ImagePrune,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("[Parameter(ParameterSetName", source, StringComparison.Ordinal);
        Assert.Contains("return $boundScenarios[0]", source, StringComparison.Ordinal);
        Assert.Contains("elseif ($resolvedScenario -eq 'Startup')", source,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($resolvedScenario -eq 'ImageTag') {\n" +
            "        $phase = 'owned image tag journey'\n" +
            "        Assert-ImageTagJourney\n" +
            "        return\n    }",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($ImageRemove) {\n        $phase = 'specific image remove consent'",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($ImagePrune) {\n        $phase = 'exact image prune consent'",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void AltF4CloseHarnessPinsForegroundKeyboardConsentAndCleanExits()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains(".PARAMETER AltF4Close", source, StringComparison.Ordinal);
        Assert.Contains("if ($AltF4Close -and $Maximize)", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"if \(\$AltF4Close\) \{ \$startInfo\.Arguments", source);
        Assert.Contains(
            "if ($AltF4Close) {\n        $phase = 'Alt+F4 close journeys'\n" +
            "        Assert-AltF4CloseJourney\n        return\n    }",
            source, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-AltF4CloseJourney {");
        var initialAnchor = journey.IndexOf(
            "$initialAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'initial Alt+F4 focus anchor'",
            StringComparison.Ordinal);
        var initialSetFocus = journey.IndexOf(
            "Show-Element $initialAnchor", initialAnchor, StringComparison.Ordinal);
        var initialForeground = journey.IndexOf(
            "Assert-ForegroundWindow", initialSetFocus, StringComparison.Ordinal);
        var open = journey.IndexOf("Open-SessionFlyout", initialForeground, StringComparison.Ordinal);
        var dismiss = journey.IndexOf(
            "Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", open, StringComparison.Ordinal);
        var dismissed = journey.IndexOf(
            "'Alt+F4 session flyout dismissed by Escape'", dismiss, StringComparison.Ordinal);
        var focus = journey.IndexOf(
            "Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after closing the session flyout'",
            dismissed, StringComparison.Ordinal);
        var firstForeground = journey.IndexOf("Assert-ForegroundWindow", focus, StringComparison.Ordinal);
        var firstAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", firstForeground,
            StringComparison.Ordinal);
        var firstExit = journey.IndexOf("Assert-NativeSmokeExit", firstAltF4, StringComparison.Ordinal);
        var relaunch = journey.IndexOf(
            "$ownedStart.Arguments = '--native-smoke-owned-session'", firstExit, StringComparison.Ordinal);
        var ownedWindow = journey.IndexOf(
            "'the owned-session Alt+F4 native window'", relaunch, StringComparison.Ordinal);
        var ownedAnchor = journey.IndexOf(
            "$ownedAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'owned-session Alt+F4 focus anchor'",
            ownedWindow, StringComparison.Ordinal);
        var ownedSetFocus = journey.IndexOf(
            "Show-Element $ownedAnchor", ownedAnchor, StringComparison.Ordinal);
        var ownedForeground = journey.IndexOf(
            "Assert-ForegroundWindow", ownedSetFocus, StringComparison.Ordinal);
        var ownedStartup = journey.IndexOf(
            "Assert-Calls 0 $startupTrace", ownedForeground, StringComparison.Ordinal);
        var stopped = journey.IndexOf(
            "Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session'",
            ownedStartup,
            StringComparison.Ordinal);
        var canceledAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", stopped,
            StringComparison.Ordinal);
        var cancel = journey.IndexOf("Invoke-NamedButton 'Cancel'", canceledAltF4, StringComparison.Ordinal);
        var stillRunning = journey.IndexOf("Assert-Running", cancel, StringComparison.Ordinal);
        var acceptedAltF4 = journey.IndexOf("Send-Chord @($vkMenu) $vkF4", stillRunning,
            StringComparison.Ordinal);
        var accept = journey.IndexOf("Invoke-NamedButton 'Release and close'", acceptedAltF4,
            StringComparison.Ordinal);
        var secondExit = journey.IndexOf("Assert-NativeSmokeExit", accept, StringComparison.Ordinal);
        Assert.True(initialAnchor >= 0 && initialSetFocus > initialAnchor &&
            initialForeground > initialSetFocus && open > initialForeground &&
            dismiss > open && dismissed > dismiss && focus > dismissed &&
            firstForeground > focus &&
            firstAltF4 > firstForeground && firstExit > firstAltF4 && relaunch > firstExit &&
            ownedWindow > relaunch && ownedAnchor > ownedWindow && ownedSetFocus > ownedAnchor &&
            ownedForeground > ownedSetFocus && ownedStartup > ownedForeground &&
            stopped > ownedStartup && canceledAltF4 > stopped && cancel > canceledAltF4 &&
            stillRunning > cancel && acceptedAltF4 > stillRunning && accept > acceptedAltF4 &&
            secondExit > accept);
        Assert.Equal(3,
            journey.Split("Send-Chord @($vkMenu) $vkF4").Length - 1);
        Assert.Equal(2, journey.Split("Assert-NativeSmokeExit").Length - 1);
        Assert.Contains("$vkMenu = [uint16] 0x12", journey, StringComparison.Ordinal);
        Assert.Contains("$vkF4 = [uint16] 0x73", journey, StringComparison.Ordinal);
        Assert.Equal(4,
            journey.Split("$exitConsent").Length - 1);
        Assert.Contains("Close PodWin and release its session?", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName 'Session stopped (connection stale)'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $terminateTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseMainWindow()", journey, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    public void LargeInventoryRejectsEveryOtherFixtureArgument(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.LargeInventoryArgument, other }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void VolumesRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.VolumesArgument, other }));
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { other, NativeSmokeRuntime.VolumesArgument }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    public void LongSessionNameRejectsEveryOtherFixtureArgument(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.LongSessionNameArgument, other }));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    public void ConsentPreviewRejectsEveryOtherFixtureArgumentInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.ConsentPreviewArgument, other }));
        Assert.Throws<ArgumentException>(() =>
            NativeSmokeRuntime.FromArguments(new[] { other, NativeSmokeRuntime.ConsentPreviewArgument }));
    }

    [Fact]
    public void AgentSandboxDefaultSnapshotStaysUnavailableWithoutConfiguration()
    {
        var snapshot = new NativeSmokeRuntime().AgentSandbox;

        Assert.Equal(AgentMcpState.Unavailable, snapshot.State);
        Assert.False(snapshot.IsEnabled);
        Assert.Equal("NativeSmoke: listener unavailable (fake only).", snapshot.Status);
        Assert.Equal("", snapshot.ClientConfiguration);
    }

    [Fact]
    public void AgentSandboxDisabledSnapshotSuppliesNoConfiguration()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesDisabledArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Disabled, snapshot.State);
        Assert.False(snapshot.IsEnabled);
        Assert.Equal("", snapshot.ClientConfiguration);
    }

    [Fact]
    public void AgentSandboxServingSnapshotUsesSyntheticControllerConfigShape()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.True(snapshot.IsEnabled);
        using var document = JsonDocument.Parse(snapshot.ClientConfiguration);
        Assert.Equal("PodWin.McpServer.exe", document.RootElement.GetProperty("command").GetString());
        Assert.Equal(
            new[] { "--pipe", NativeSmokeRuntime.SyntheticAgentPipeName, "--app-executable", NativeSmokeRuntime.SyntheticAgentAppExecutable },
            document.RootElement.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()).ToArray());
    }

    // A Store client starts the execution alias that comes with the package, never the bare sidecar name.
    [Theory]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    [InlineData(NativeSmokeRuntime.AgentOperationConsentArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public async Task AgentSandboxSnapshotNamesTheSidecarCommandOfTheBuildsChannel(string argument)
    {
        foreach (var channel in new[] { RuntimeChannel.Direct, RuntimeChannel.Store })
        {
            var fake = NativeSmokeRuntime.FromArguments([argument], channel: channel);
            if (argument == NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)
            {
                Assert.Equal("", fake.AgentSandbox.ClientConfiguration);
                await fake.EnableAgentMcpAsync(CancellationToken.None);
            }

            using var document = JsonDocument.Parse(fake.AgentSandbox.ClientConfiguration);
            var command = document.RootElement.GetProperty("command").GetString();
            Assert.Equal(NativeSmokeRuntime.SyntheticAgentCommandFor(channel), command);
            Assert.Equal(
                channel == RuntimeChannel.Store ? "podwin-mcp.exe" : "PodWin.McpServer.exe", Path.GetFileName(command));
        }
    }

    // The fixture follows the product: the Direct command is the product's own, and the Store alias has the product's name.
    [Fact]
    public void SyntheticSidecarCommandsMatchWhatTheProductIssuesForEachChannel()
    {
        Assert.Equal(NativeSmokeRuntime.SyntheticDirectAgentCommand, McpClientLaunch.CommandFor(RuntimeChannel.Direct));
        Assert.Equal(
            Path.GetFileName(McpClientLaunch.CommandFor(RuntimeChannel.Store)),
            Path.GetFileName(NativeSmokeRuntime.SyntheticStoreAgentCommand));
        Assert.NotEqual(NativeSmokeRuntime.SyntheticDirectAgentCommand, NativeSmokeRuntime.SyntheticStoreAgentCommand);
    }

    [Fact]
    public void AgentSandboxDisabledAndServingSnapshotsAreMutuallyExclusiveInEitherOrder()
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesDisabledArgument, NativeSmokeRuntime.AgentSandboxesServingArgument }));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesServingArgument, NativeSmokeRuntime.AgentSandboxesDisabledArgument }));
    }

    [Fact]
    public void AgentSandboxServingSnapshotHasNoSandboxes()
    {
        var snapshot = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.Empty(snapshot.SandboxList);
    }

    [Fact]
    public async Task AgentSandboxPopulatedSnapshotIsServingWithThreeFixedSandboxesInOrder()
    {
        var serving = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesServingArgument]).AgentSandbox;
        var runtime = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesPopulatedArgument]);
        var snapshot = runtime.AgentSandbox;

        Assert.Equal(AgentMcpState.Serving, snapshot.State);
        Assert.True(snapshot.IsEnabled);
        Assert.Equal(serving.ClientConfiguration, snapshot.ClientConfiguration);
        Assert.Equal(
            new[]
            {
                (Guid.Parse("12345678-0000-0000-0000-000000000001"), new string('a', 64), SandboxState.Running),
                (Guid.Parse("12345678-0000-0000-0000-000000000002"), new string('b', 64), SandboxState.Stopping),
                (Guid.Parse("9abcdef0-0000-0000-0000-000000000003"), new string('c', 64), SandboxState.Running)
            },
            snapshot.SandboxList.Select(sandbox => (sandbox.Id, sandbox.ContainerId, sandbox.State)).ToArray());
        Assert.Equal(1234, snapshot.SandboxList[0].TokensUsed);
        Assert.Null(snapshot.SandboxList[1].TokensUsed);

        Assert.NotNull(snapshot.Configurations);
        var configuration = Assert.Single(snapshot.Configurations);
        Assert.Equal(Guid.Parse("12345678-0000-0000-0000-000000000001"), configuration.Key);
        Assert.Equal("ubuntu:24.04", configuration.Value.Image);
        Assert.Equal("api.github.com", Assert.Single(configuration.Value.NetworkPolicy.AllowedHosts));
        Assert.NotNull(snapshot.OutputBytesUsed);
        Assert.Equal(
            [786432L, 0L, 33554432L],
            snapshot.SandboxList.Select(sandbox => snapshot.OutputBytesUsed![sandbox.Id]).ToArray());
        var client = new WslcClient(runtime);
        var environment = await client.DiscoverAsync(default);
        var inventory = await client.ReadInventoryAsync(Assert.Single(environment.Sessions), default);
        Assert.Equal(snapshot.SandboxList.Select(sandbox => sandbox.ContainerId),
            inventory.Containers.Select(container => container.Id));
    }

    [Fact]
    public async Task AgentSandboxKillFixtureDispatchesOneStopAndKeepsFailedCardWithoutDestroy()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesKillArgument]);
        var before = fake.AgentSandbox;
        var changes = 0;
        fake.AgentSandboxChanged += () => changes++;

        Assert.Equal(AgentMcpState.Serving, before.State);
        Assert.Equal(
            [NativeSmokeRuntime.AgentSandboxKillSuccessId, NativeSmokeRuntime.AgentSandboxKillFailureId],
            before.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.All(before.SandboxList, sandbox => Assert.Equal(SandboxState.Running, sandbox.State));
        Assert.Equal("", fake.Trace);
        Assert.Equal(0, changes);

        await fake.StopAgentSandboxAsync(NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None);

        Assert.Equal(
            $"agent:sandbox:stop:{NativeSmokeRuntime.AgentSandboxKillSuccessId:D}",
            fake.Trace);
        Assert.Equal([NativeSmokeRuntime.AgentSandboxKillFailureId],
            fake.AgentSandbox.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.Equal(1, changes);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fake.StopAgentSandboxAsync(NativeSmokeRuntime.AgentSandboxKillFailureId, CancellationToken.None));

        Assert.Equal(
            $"agent:sandbox:stop:{NativeSmokeRuntime.AgentSandboxKillSuccessId:D}," +
            $"agent:sandbox:stop-fail:{NativeSmokeRuntime.AgentSandboxKillFailureId:D}",
            fake.Trace);
        Assert.Equal([NativeSmokeRuntime.AgentSandboxKillFailureId],
            fake.AgentSandbox.SandboxList.Select(sandbox => sandbox.Id).ToArray());
        Assert.Equal(1, changes);
        Assert.DoesNotContain("destroy", fake.Trace, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AgentSandboxKillFixtureRefusesCancellationAndAnUnseededScenarioWithoutDispatch()
    {
        var kill = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentSandboxesKillArgument]);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            kill.StopAgentSandboxAsync(
                NativeSmokeRuntime.AgentSandboxKillSuccessId, new CancellationToken(true)));
        Assert.Equal("", kill.Trace);
        Assert.Equal(2, kill.AgentSandbox.SandboxList.Length);

        var refused = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            refused.StopAgentSandboxAsync(
                NativeSmokeRuntime.AgentSandboxKillSuccessId, CancellationToken.None));
        Assert.Equal("", refused.Trace);
        Assert.Empty(refused.AgentSandbox.SandboxList);
    }

    [Fact]
    public async Task AgentSandboxMcpEnableFixtureIsPerLaunchAndRecordsOnlyEnableAndDisable()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        var changes = 0;
        fake.AgentSandboxChanged += () => changes++;

        Assert.Equal(AgentMcpState.Disabled, fake.AgentSandbox.State);
        Assert.False(fake.AgentSandbox.IsEnabled);
        Assert.Equal("", fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("", fake.Trace);

        await fake.EnableAgentMcpAsync(CancellationToken.None);
        await fake.SaveAsync(new(
            AgentSandboxes: new(true, AgentSandboxSettings.DisabledDefaults.NetworkPolicy,
                AgentSandboxSettings.DisabledDefaults.Limits,
                AgentSandboxSettings.DisabledDefaults.CpuCount,
                AgentSandboxSettings.DisabledDefaults.MemorySizeInMB)), CancellationToken.None);

        Assert.Equal(AgentMcpState.Serving, fake.AgentSandbox.State);
        Assert.True(fake.AgentSandbox.IsEnabled);
        Assert.NotEmpty(fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("agent:mcp:enable", fake.Trace);
        Assert.Equal(1, changes);

        await fake.DisableAgentMcpAsync(CancellationToken.None);

        Assert.Equal(AgentMcpState.Disabled, fake.AgentSandbox.State);
        Assert.False(fake.AgentSandbox.IsEnabled);
        Assert.Equal("", fake.AgentSandbox.ClientConfiguration);
        Assert.Equal("agent:mcp:enable,agent:mcp:disable", fake.Trace);
        Assert.Equal(2, changes);

        var freshLaunch = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        Assert.Equal(AgentMcpState.Disabled, freshLaunch.AgentSandbox.State);
        Assert.False(freshLaunch.AgentSandbox.IsEnabled);
        Assert.Equal("", freshLaunch.AgentSandbox.ClientConfiguration);
        Assert.Null((await freshLaunch.LoadAsync(CancellationToken.None)).Settings.AgentSandboxes);
        Assert.Equal("", freshLaunch.Trace);
    }

    [Fact]
    public async Task AgentSandboxMcpEnableFixtureRefusesUnseededAndCanceledDispatch()
    {
        var unseeded = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            unseeded.EnableAgentMcpAsync(CancellationToken.None));
        Assert.Equal("", unseeded.Trace);

        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            fake.EnableAgentMcpAsync(new CancellationToken(true)));
        Assert.Equal("", fake.Trace);
        await fake.EnableAgentMcpAsync(CancellationToken.None);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            fake.DisableAgentMcpAsync(new CancellationToken(true)));
        Assert.Equal("agent:mcp:enable", fake.Trace);
        Assert.True(fake.AgentSandbox.IsEnabled);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesMcpEnableArgument)]
    public void AgentSandboxKillScenarioRunsAloneInEitherArgumentOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesKillArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.AgentSandboxesKillArgument]));
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.PrerequisiteRetryArgument)]
    [InlineData(NativeSmokeRuntime.OwnedSessionArgument)]
    [InlineData(NativeSmokeRuntime.OwnedStartFailureArgument)]
    [InlineData(NativeSmokeRuntime.LateTerminationArgument)]
    [InlineData(NativeSmokeRuntime.LargeInventoryArgument)]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.OffscreenPlacementArgument)]
    [InlineData(NativeSmokeRuntime.LongSessionNameArgument)]
    [InlineData(NativeSmokeRuntime.ConsentPreviewArgument)]
    [InlineData(NativeSmokeRuntime.RetainedReusableArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesPopulatedArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesKillArgument)]
    public void AgentSandboxMcpEnableScenarioRunsAloneInEitherArgumentOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentSandboxesMcpEnableArgument, other]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [other, NativeSmokeRuntime.AgentSandboxesMcpEnableArgument]));
    }

    // The status beside the "Agent connection" heading must be drawn whole at every text size. The smoke build of the page
    // publishes how its text was laid out, as it does for the labels that were once cut off, and the harness requires that text
    // not to be trimmed wherever the page is shown: on the default visit, before anything below the fold is asked for, and in
    // the MCP journey with MCP off and on. The harness is read without its comments, so a check that is commented out is not
    // found.
    [Fact]
    public void TheMcpStatusBesideTheConnectionHeadingIsProbedInTheSmokeBuildAndRequiredWholeByTheHarness()
    {
        var page = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "        InfoBarVoice.Prepare(EarlierConfigurationsNotice);\n#if PODWIN_UI_SMOKE\n" +
            "        NativeSmokeTextLayoutProbe.Attach(this, NativeSmokeTextLayoutProbe.AgentMcpBadgeAutomationId);\n#endif\n",
            page, StringComparison.Ordinal);
        Assert.Matches(
            @"public const string AgentMcpBadgeAutomationId\s*=\s*""AgentMcpBadge""\s*;",
            SourceTree.Read(@"src\PodWin.App\NativeSmokeTextLayoutProbe.cs"));

        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(source, @"function Assert-AgentMcpBadgeWhole\("));
        var whole = FunctionBody(source, "function Assert-AgentMcpBadgeWhole(");
        Assert.Contains("$element.Current.Name -ceq $ExpectedText", whole, StringComparison.Ordinal);
        Assert.Contains("StartsWith('NativeSmokeTextLayout;', [StringComparison]::Ordinal)", whole, StringComparison.Ordinal);
        Assert.Contains("Assert-NativeSmokeTextElementFits $badge $Label", whole, StringComparison.Ordinal);
        // The page stands where the last step left it, and UI Automation gives an element that is scrolled out of view an empty
        // rectangle. The status is scrolled into view first, without moving the focus; the oracle of Test-StartupDiagnostics
        // runs the check against a badge that is out of view.
        var scrolled = whole.IndexOf("Wait-InViewport $find \"$Label in view\" -PreserveFocus", StringComparison.Ordinal);
        var measured = whole.IndexOf("Assert-NativeSmokeTextElementFits $badge $Label", StringComparison.Ordinal);
        Assert.True(scrolled >= 0 && measured > scrolled, "the status is scrolled into view without moving the focus before it is measured");

        var journey = FunctionBody(source, "function Assert-AgentSandboxMcpEnableJourney {");
        var off = journey.IndexOf(
            "Assert-AgentMcpBadgeWhole $expectedOff \"$Theme Agent MCP off badge\"", StringComparison.Ordinal);
        var on = journey.IndexOf(
            "Assert-AgentMcpBadgeWhole $expectedOn 'Dark Agent MCP on badge'", StringComparison.Ordinal);
        Assert.True(off >= 0 && on > off, "the MCP journey requires the off badge and then the on badge to be whole");

        var visit = source.IndexOf(
            "Assert-AgentMcpBadgeWhole (Get-ResourceValue 'AgentSandboxesMcpBadgeUnavailable') " +
            "'the Agent Sandboxes MCP unavailable badge'", StringComparison.Ordinal);
        var fold = source.IndexOf("Assert-AgentSandboxesEmptyStateTitleReachable $mcpTheme", visit, StringComparison.Ordinal);
        Assert.True(visit > 0 && fold > visit, "the default visit requires the badge whole before the checks below the fold");
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.AgentSandboxesServingArgument)]
    [InlineData(NativeSmokeRuntime.AgentSandboxesDisabledArgument)]
    public void AgentSandboxPopulatedIsMutuallyExclusiveWithServingOrDisabledInEitherOrder(string other)
    {
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { NativeSmokeRuntime.AgentSandboxesPopulatedArgument, other }));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            new[] { other, NativeSmokeRuntime.AgentSandboxesPopulatedArgument }));
    }

    [Fact]
    public void AgentOperationConsentArgumentSelectsOneNativeSmokeOnlyScenario()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.AgentOperationConsentArgument]);
        Assert.True(runtime.IsAgentOperationConsent);
        Assert.Equal(AgentMcpState.Serving, runtime.AgentSandbox.State);
        Assert.Equal(0, runtime.AgentSandboxOperations);
        Assert.Contains(runtime.AgentSandbox.SandboxList,
            sandbox => sandbox.Id == NativeSmokeRuntime.AgentOperationExistingId);
        Assert.True(runtime.AgentSandbox.Configurations!.ContainsKey(
            NativeSmokeRuntime.AgentOperationExistingId));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument, NativeSmokeRuntime.VolumesArgument]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument, NativeSmokeRuntime.AgentSandboxesKillArgument]));
    }

    [Fact]
    public async Task AgentOperationConsentRecordsOnlyTheOperationWhoseConsentWasAccepted()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        runtime.AgentOperationThemeWait = TimeSpan.Zero;
        var session = new AgentSandboxSession();
        var dialogs = new AgentOperationDialogs(Decisions(accept: 8), runtime);
        var consent = new AgentSandboxConsent(session, dialogs, new InlineAgentDispatcher());
        var manager = new AgentOperationManager(() => consent, runtime);
        var scenario = new NativeSmokeAgentOperationConsentScenario(session, manager, runtime);

        await scenario.RunAsync(default);

        Assert.Equal(
            [SandboxOperation.Create, SandboxOperation.Execute, SandboxOperation.Destroy,
                SandboxOperation.Create, SandboxOperation.Create, SandboxOperation.Create, SandboxOperation.Create,
                SandboxOperation.Create, SandboxOperation.Create],
            dialogs.RequestedOperations.ToArray());
        Assert.Equal(1, runtime.AgentSandboxOperations);
        Assert.True(NativeSmokeRuntime.AgentOperationArgv.SequenceEqual(dialogs.Requests[1].Argv));
        Assert.True(session.IsEnabled);
    }

    // Every request is canceled except the one at the position that accepts, so that the scenario records one operation.
    private static bool[] Decisions(int accept) =>
        [.. Enumerable.Range(0, NativeSmokeAgentOperationConsentScenario.Requests.Length).Select(index => index == accept)];

    // The Create dialog that ships while the switch is off must keep a check in the journey: the first three requests are asked
    // in the 1.6.0 layout, and only the Create requests after them in the destinations layout. The layout is the answer that the
    // dialogs read when they are built, so it is read here at the moment each dialog is asked for.
    [Fact]
    public async Task AgentOperationConsentAsksTheFirstCreateExecuteAndDestroyInTheLayoutThatShipsAndTheRestWithDestinations()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        runtime.AgentOperationThemeWait = TimeSpan.Zero;
        var session = new AgentSandboxSession();
        var dialogs = new AgentOperationDialogs(Decisions(accept: 8), runtime);
        var manager = new AgentOperationManager(
            () => new AgentSandboxConsent(session, dialogs, new InlineAgentDispatcher()), runtime);
        Assert.False(runtime.AgentOperationDestinations);

        await new NativeSmokeAgentOperationConsentScenario(session, manager, runtime).RunAsync(default);

        Assert.Equal(
            [false, false, false, true, true, true, true, true, true],
            dialogs.Requests.Select(request => request.Destinations));
        Assert.False(runtime.AgentOperationDestinations);
        var legacy = AgentMcpText.Operation(
            LocalizationTests.English, SandboxOperation.Create, dialogs.Requests[0].Config, dialogs.Requests[0].Id, null, [],
            RuntimeChannel.Direct, dialogs.Requests[0].Destinations);
        Assert.Null(legacy.HostList);
        Assert.False(legacy.RequiresReadingToEnd);
        Assert.Contains(legacy.Fields, field => field.Label == "Allowed hosts" &&
            field.Value == "api.github.com (agent request for this sandbox only)");
        Assert.Contains("networking disabled", legacy.Explanation, StringComparison.Ordinal);
        foreach (var request in dialogs.Requests.Where(request => request.Destinations))
        {
            Assert.Equal(SandboxOperation.Create, request.Operation);
            Assert.True(SandboxRequestedDestinations.TryGet(request.Config, out _),
                "A Create in the destinations layout must come with the hosts that the agent asked for.");
        }
    }

    [Fact]
    public async Task AgentOperationConsentCreateRequestsAskForAllowedNotAllowedMixedAndNoHostsAndEndWithTheAcceptedOne()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        runtime.AgentOperationThemeWait = TimeSpan.Zero;
        var session = new AgentSandboxSession();
        var dialogs = new AgentOperationDialogs(Decisions(accept: 8), runtime);
        var manager = new AgentOperationManager(
            () => new AgentSandboxConsent(session, dialogs, new InlineAgentDispatcher()), runtime);

        await new NativeSmokeAgentOperationConsentScenario(session, manager, runtime).RunAsync(default);

        (string, ConsentHostMark)[] Rows(int request) => AgentMcpText.Operation(
                LocalizationTests.English, SandboxOperation.Create, dialogs.Requests[request].Config,
                dialogs.Requests[request].Id, null, [], RuntimeChannel.Direct, destinations: true)
            .HostList!.Hosts.Select(host => (host.Host, host.Mark)).ToArray();
        (string, ConsentHostMark)[] mixed =
            [("api.github.com", ConsentHostMark.Allowed), ("internal.example.com", ConsentHostMark.NotAllowed)];
        // The mixed request is asked three times: in the theme that the app starts in, and again in Light and in Dark.
        Assert.Equal(mixed, Rows(3));
        Assert.Equal(mixed, Rows(4));
        Assert.Equal(mixed, Rows(5));
        Assert.Same(NativeSmokeRuntime.AgentOperationMixedConfig, dialogs.Requests[3].Config);
        Assert.Same(NativeSmokeRuntime.AgentOperationMixedConfig, dialogs.Requests[4].Config);
        Assert.Same(NativeSmokeRuntime.AgentOperationMixedConfig, dialogs.Requests[5].Config);
        Assert.Equal([("internal.example.com", ConsentHostMark.NotAllowed)], Rows(6));
        Assert.Empty(Rows(7));
        Assert.Equal([("api.github.com", ConsentHostMark.Allowed)], Rows(8));
        Assert.Equal(["api.github.com"], dialogs.Requests[8].Config.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Empty(dialogs.Requests[6].Config.NetworkPolicy.AllowedHosts);
        Assert.Same(NativeSmokeRuntime.AgentOperationAllowedConfig, dialogs.Requests[8].Config);
    }

    // The same Create request is asked again in a theme that the journey chooses in the pause before it. The scenario waits for
    // the saved appearance, and asks the next request only then.
    [Fact]
    public async Task TheRepeatedCreateRequestsWaitForTheThemeThatTheJourneyChoosesAndTheWaitEndsWithoutOne()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        runtime.AgentOperationThemeWait = TimeSpan.FromSeconds(30);
        var session = new AgentSandboxSession();
        var dialogs = new AgentOperationDialogs(Decisions(accept: -1), runtime);
        var manager = new AgentOperationManager(
            () => new AgentSandboxConsent(session, dialogs, new InlineAgentDispatcher()), runtime);
        Assert.Equal(Appearance.System, runtime.SavedAppearance);

        var run = new NativeSmokeAgentOperationConsentScenario(session, manager, runtime).RunAsync(default);
        while (dialogs.Requests.Count < 4) await Task.Delay(10);
        await Task.Delay(300);

        Assert.Equal(4, dialogs.Requests.Count);
        Assert.False(run.IsCompleted);

        await runtime.SaveAsync(new AppSettings(Appearance.Light), default);
        while (dialogs.Requests.Count < 5) await Task.Delay(10);
        await Task.Delay(300);

        Assert.Equal(5, dialogs.Requests.Count);
        Assert.False(run.IsCompleted);

        await runtime.SaveAsync(new AppSettings(Appearance.Dark), default);
        await run.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(9, dialogs.Requests.Count);
        Assert.Equal(0, runtime.AgentSandboxOperations);

        var skipped = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.AgentOperationConsentArgument]);
        skipped.AgentOperationThemeWait = TimeSpan.FromMilliseconds(250);
        var skippedSession = new AgentSandboxSession();
        var skippedDialogs = new AgentOperationDialogs(Decisions(accept: -1), skipped);
        var skippedManager = new AgentOperationManager(
            () => new AgentSandboxConsent(skippedSession, skippedDialogs, new InlineAgentDispatcher()), skipped);
        await new NativeSmokeAgentOperationConsentScenario(skippedSession, skippedManager, skipped).RunAsync(default);
        Assert.Equal(9, skippedDialogs.Requests.Count);
    }

    // The journey asks the first Create without hosts to be listed, and then requires what the layout that ships has and
    // has not: none of the destinations controls, the text that says that networking is disabled, the primary action on.
    [Fact]
    public void TheOperationConsentJourneyChecksTheCreateDialogThatShipsBeforeTheDestinationsRequests()
    {
        var harness = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentOperationConsentJourney {");
        var legacy = journey.IndexOf("Assert-LegacyCreateDialogLayout $createTitle", StringComparison.Ordinal);
        var firstDialog = journey.IndexOf("Assert-AgentOperationDialog", StringComparison.Ordinal);
        var firstHosts = journey.IndexOf("-Hosts", StringComparison.Ordinal);
        Assert.True(firstDialog >= 0 && legacy > firstDialog && firstHosts > legacy,
            "the first Create is checked in the layout that ships, before any request that lists its hosts");
        Assert.DoesNotContain("-Hosts", journey[firstDialog..legacy], StringComparison.Ordinal);

        var check = FunctionBody(harness, "function Assert-LegacyCreateDialogLayout(");
        foreach (var id in new[]
            { "ConsentHostsHeading", "ConsentHostsNote", "ConsentHostsNone", "ConsentHost0", "ConsentReadToEnd" })
            Assert.Contains($"'{id}'", check, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxesCapability'", check, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentSandboxesCapabilityDestinations", check, StringComparison.Ordinal);
        Assert.Contains("-not $primary.Current.IsEnabled", check, StringComparison.Ordinal);
    }

    // At the smallest window the mixed request is longer than the window. The journey reads it once with the keyboard, which
    // leaves the focus on the text so that its Enter shows that Cancel is the default, and then asks it again in Light and in
    // Dark. Each gated dialog must be gated, must not open after one wheel notch, and must have its last text in view when its
    // primary action turns on. The dialogs that are measured are closed with the Cancel button, because UI Automation focuses
    // what it scrolls and the measurement scrolls the text; the dialog that was read with the keyboard is not measured.
    [Fact]
    public void TheOperationConsentJourneyReadsTheMixedRequestWithTheKeyboardOnceAndMeasuresItInLightAndDark()
    {
        var harness = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentOperationConsentJourney {");
        AssertOrdered(journey,
        [
            "-Hosts $mixedRequest -RequireGated:$SmallestWindow -ReadGatedWithKeyboard\n    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)\n",
            "    foreach ($theme in 'Light', 'Dark') {\n        Set-DialogAppearance $theme\n",
            "-Hosts $mixedRequest -RequireGated:$SmallestWindow -Theme $theme\n",
            "        Invoke-Button 'CloseButton'\n    }\n",
            "-Hosts $notAllowedRequest",
            "-Hosts @()",
            "-Hosts $allowedRequest"
        ], "the operation consent journey");

        // Only the scenario that runs at the smallest window requires the read-to-end gate: -HumanTrialBusy answers the same
        // requests in a window of the normal size, where the text fits at 100%. The agent's first request opens its dialog
        // while PodWin starts, and the title bar has no drag region under a dialog, so that resize does not measure it.
        var startup = SourceTree.Read(@"tools\Test-Startup.ps1").ReplaceLineEndings("\n");
        Assert.Contains("        Assert-AgentOperationConsentJourney -SmallestWindow\n", startup, StringComparison.Ordinal);
        Assert.Contains("    if ($AgentOperationConsent) { Set-MinimumWindow -UnderDialog }\n", startup, StringComparison.Ordinal);
        Assert.Contains("        Assert-AgentOperationConsentJourney\n", FunctionBody(harness, "function Connect-HumanSandboxTrialImages("),
            StringComparison.Ordinal);
        AssertOrdered(FunctionBody(harness, "function Set-MinimumWindow {"),
        [
            "    if ($UnderDialog) {\n",
            "        return\n    }\n    Assert-TitleBarCaptionAlignment 'minimum size'\n"
        ], "the smallest window under a dialog");

        var dialog = FunctionBody(harness, "function Assert-AgentOperationDialog(");
        AssertOrdered(dialog,
        [
            "Wait-ConsentReadGate $Title $Primary -RequireGated:$RequireGated",
            "Assert-ConsentGateHoldsAfterOneNotch \"$Title consent\" $Primary",
            "Read-ConsentTextWithKeyboard \"$Title consent\"",
            "Scroll-ConsentTextWithWheel \"$Title consent\"",
            "Assert-ConsentReadGateOpen $Title $gate $Primary",
            "if ($gate -ceq 'gated' -and $Theme) { Assert-ConsentDialogContained $Title $Theme }"
        ], "the operation dialog");
        Assert.Contains("if (-not $keyboardRead) { Assert-ConsentFocusedId 'CloseButton'", dialog, StringComparison.Ordinal);

        var gate = FunctionBody(harness, "function Wait-ConsentReadGate(");
        Assert.Contains("if ($RequireGated -and $state -cne 'gated') {", gate, StringComparison.Ordinal);
        var notch = FunctionBody(harness, "function Assert-ConsentGateHoldsAfterOneNotch(");
        Assert.Contains("Invoke-PointerWheel $x $y -1", notch, StringComparison.Ordinal);
        Assert.Contains("$button.Current.IsEnabled -or -not $hint", notch, StringComparison.Ordinal);
        var end = FunctionBody(harness, "function Assert-ConsentTextEndInView(");
        Assert.Contains("By-Id 'ConsentExplanation'", end, StringComparison.Ordinal);
        Assert.Contains("$bounds.Bottom -gt $chain.Rect.Bottom + 1", end, StringComparison.Ordinal);
    }

    // While approved destinations are off, a card has neither a network row nor a list of destinations. The populated journey
    // looks for both on every card, so a page that shows them before the switch is turned on fails it.
    [Fact]
    public void TheAgentSandboxesJourneyRequiresThatNoCardShowsANetworkRowOrAListOfDestinationsWhileTheyAreOff()
    {
        var harness = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentSandboxesJourney {");

        AssertOrdered(journey,
        [
            "foreach ($sandbox in $expectedSandboxes) {",
            "foreach ($networkId in \"AgentSandboxNetwork_$($sandbox.MachineId)\", \"AgentSandboxDestinations_$($sandbox.MachineId)\") {",
            "if (By-Id $networkId) {",
            "throw \"The populated Agent Sandboxes page showed '$networkId' while approved destinations are off.\""
        ], "the populated Agent Sandboxes journey");
    }

    [Theory]
    [InlineData(SandboxOperation.Create)]
    [InlineData(SandboxOperation.Execute)]
    [InlineData(SandboxOperation.Destroy)]
    public async Task NativeSmokeSandboxManagerRequiresAnAuthorizationLease(SandboxOperation operation)
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.AgentOperationConsentArgument]);
        var session = new AgentSandboxSession();
        var authorizer = new AgentOperationAuthorizer();
        var manager = new AgentOperationManager(() => authorizer, runtime);

        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            InvokeNativeSmokeOperationAsync(manager, operation));
        Assert.Equal(0, runtime.AgentSandboxOperations);

        authorizer.Granted = true;
        await InvokeNativeSmokeOperationAsync(manager, operation);
        Assert.Equal(1, runtime.AgentSandboxOperations);
        Assert.Equal(1, authorizer.Releases);
    }

    [Fact]
    public void NativeSmokeHumanAndAgentAdmissionsContendForTheSameFakeSlot()
    {
        var humanFirst = new NativeSmokeSandboxSlot();
        Assert.True(humanFirst.TryClaim(NativeSmokeSandboxSlotOwner.Human));
        Assert.True(humanFirst.RejectCrossAdmission(NativeSmokeSandboxSlotOwner.Agent));
        Assert.False(humanFirst.TryClaim(NativeSmokeSandboxSlotOwner.Agent));
        humanFirst.Release(NativeSmokeSandboxSlotOwner.Human);
        Assert.True(humanFirst.TryClaim(NativeSmokeSandboxSlotOwner.Agent));

        var agentFirst = new NativeSmokeSandboxSlot();
        Assert.True(agentFirst.TryClaim(NativeSmokeSandboxSlotOwner.Agent));
        Assert.True(agentFirst.RejectCrossAdmission(NativeSmokeSandboxSlotOwner.Human));
        Assert.False(agentFirst.TryClaim(NativeSmokeSandboxSlotOwner.Human));
        agentFirst.Release(NativeSmokeSandboxSlotOwner.Agent);
        Assert.True(agentFirst.TryClaim(NativeSmokeSandboxSlotOwner.Human));
    }

    [Fact]
    public void AgentOperationConsentUsesTheRealWinUiPathAndStaysOutOfRelease()
    {
        var project = XDocument.Load(RepoFile("src", "PodWin.App", "PodWin.App.csproj"));
        var releaseGroup = Assert.Single(project.Descendants("ItemGroup"),
            group => (string?)group.Attribute("Condition") == "'$(Configuration)' != 'NativeSmoke'");
        Assert.Contains(releaseGroup.Elements("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeRuntime.cs");
        Assert.Contains(releaseGroup.Elements("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeSandboxServices.cs");
        var nativeGroup = Assert.Single(project.Descendants("ItemGroup"),
            group => (string?)group.Attribute("Condition") == "'$(Configuration)' == 'NativeSmoke'" &&
                group.Elements("Compile").Any(element =>
                    (string?)element.Attribute("Include") == @"AgentSandboxes\WinUiSandboxConsent.cs"));
        Assert.Contains(nativeGroup.Elements("Compile"), element =>
            (string?)element.Attribute("Remove") == @"AgentSandboxes\*.cs");
        var payloadGate = File.ReadAllText(RepoFile("tools", "Test-UiSmokePayload.ps1"));
        Assert.DoesNotMatch(@"'AgentMcpHost', 'AgentMcpController', 'WinUiSandboxConsent'", payloadGate);
        Assert.DoesNotContain("'WinUiSandboxDispatcher'", payloadGate, StringComparison.Ordinal);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains("new AgentSandboxes.WinUiSandboxConsent(", services, StringComparison.Ordinal);
        Assert.DoesNotContain("IAgentSandboxDialogs>(p => p.GetRequiredService<NativeSmokeSandboxServices>())",
            services, StringComparison.Ordinal);
        Assert.Contains("services.ForwardSandboxUserOperations();", services,
            StringComparison.Ordinal);
        Assert.Contains("services.ForwardHumanSandboxTrialConfirmation", services,
            StringComparison.Ordinal);
        var runtime = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs");
        Assert.Contains("AgentOperationConsentArgument", runtime, StringComparison.Ordinal);
        Assert.Contains("NativeSmokeAgentOperationConsentScenario", runtime, StringComparison.Ordinal);
        var sandboxServices = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs");
        Assert.Contains("ISandboxUserOperations", sandboxServices, StringComparison.Ordinal);
        Assert.DoesNotContain("session.IsEnabled", sandboxServices, StringComparison.Ordinal);
        Assert.DoesNotContain("Sdk", sandboxServices, StringComparison.Ordinal);

        var harness = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentOperationConsentJourney {");
        Assert.Contains("Assert-AgentOperationDialog", journey, StringComparison.Ordinal);
        var dialog = FunctionBody(harness, "function Assert-AgentOperationDialog(");
        Assert.Equal(3, Regex.Count(dialog,
            @"Assert-ConsentFocusedId\s+'CloseButton'"));
        // UI Automation focuses what it scrolls. Only real input can show that Cancel keeps focus and that Enter cancels.
        Assert.DoesNotContain("Scroll-ConsentContentToEnd", dialog, StringComparison.Ordinal);
        Assert.Contains("Scroll-ConsentTextWithWheel \"$Title consent\"", dialog, StringComparison.Ordinal);
        Assert.Contains("$argv -ReadWithKeyboard\n    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$argv = '[\"/usr/bin/printf\",\"%s\",\"native-smoke-execute\"]'", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-AgentOperationCount) -ne 0", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'agent-operation-consent'", journey, StringComparison.Ordinal);
        Assert.Contains("agent:sandbox:create", journey, StringComparison.Ordinal);
        Assert.Contains(NativeSmokeRuntime.AgentOperationConsentArgument, harness, StringComparison.Ordinal);
    }

    // The Kill Switch tag sits under the button, so at large text it can lie below the part of the page that is on screen.
    // The journey scrolls to the tag first. Measure-KillTag then judges the tag and the button from that one snapshot and
    // names every condition that failed, so that a failure says which one.
    [Fact]
    public async Task TheKillSwitchTagIsMeasuredFromOneSnapshotAndEveryFailedConditionIsNamed()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Measure-KillTag", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            function Read-ElementText($Element) { $Element.Text }
            function New-Element([string] $Text, [string] $Help, [System.Windows.Rect] $Rect, [bool] $Offscreen = $false) {
                [pscustomobject]@{ Text = $Text; Current = [pscustomobject]@{ HelpText = $Help; BoundingRectangle = $Rect; IsOffscreen = $Offscreen } }
            }
            $tag = 'Stops now. Keeps data.'
            $help = 'Stops now. Keeps data. PodWin doesn''t ask you to confirm.'
            $viewport = [System.Windows.Rect]::new(100, 100, 800, 600)
            $kill = New-Element '' $help ([System.Windows.Rect]::new(700, 400, 150, 64))
            function Case([string] $Name, $TagElement, $KillElement = $kill) {
                $result = Measure-KillTag $KillElement $TagElement $viewport $tag $help 2.0
                [pscustomobject]@{ Name = $Name; Failed = @($result.Failed) }
            }
            function TagAt([double] $Top, [string] $Text = $tag, [bool] $Offscreen = $false) {
                New-Element $Text '' ([System.Windows.Rect]::new(620, $Top, 230, 32)) $Offscreen
            }
            @(
                Case 'under the button' (TagAt 480)
                Case 'a pixel under the button' (TagAt 465)
                Case 'half a pixel under the button' (TagAt 464.5)
                Case 'touching the button' (TagAt 464)
                Case 'overlapping the button' (TagAt 458)
                Case 'below the viewport' (TagAt 690)
                Case 'flagged off screen' (TagAt 480 $tag $true)
                Case 'without bounds' (New-Element $tag '' ([System.Windows.Rect]::Empty) $true)
                Case 'other text' (TagAt 480 'Stops now.')
                Case 'other description' (TagAt 480) (New-Element '' 'Stops now.' ([System.Windows.Rect]::new(700, 400, 150, 64)))
                Case 'no text and touching' (TagAt 464 '')
            ) | ConvertTo-Json -Compress -Depth 5
            """);

        Assert.True(run.ExitCode == 0, $"Kill tag probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(
            run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());
        var cases = document.RootElement.EnumerateArray().ToDictionary(
            element => element.GetProperty("Name").GetString()!,
            element => element.GetProperty("Failed").EnumerateArray().Select(name => name.GetString()!).ToArray());
        Assert.Equal([], cases["under the button"]);
        Assert.Equal([], cases["a pixel under the button"]);
        Assert.Equal(["TagBelowButton"], cases["half a pixel under the button"]);
        Assert.Equal(["TagBelowButton"], cases["touching the button"]);
        Assert.Equal(["TagBelowButton"], cases["overlapping the button"]);
        Assert.Equal(["TagInView"], cases["below the viewport"]);
        Assert.Equal(["TagInView"], cases["flagged off screen"]);
        Assert.Equal(["TagBounds"], cases["without bounds"]);
        Assert.Equal(["TagText"], cases["other text"]);
        Assert.Equal(["ButtonHelp"], cases["other description"]);
        Assert.Equal(["TagText", "TagBelowButton"], cases["no text and touching"]);
    }

    [Fact]
    public void TheAgentSandboxesJourneyScrollsToTheKillSwitchTagBeforeItMeasuresTheTagAndTheButton()
    {
        var harness = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(harness, "function Assert-AgentSandboxesJourney {");
        var scroll = journey.IndexOf("Wait-InViewport { By-Id $killTagId }", StringComparison.Ordinal);
        var button = journey.IndexOf("Wait-ForUi { By-Id $killId }", scroll, StringComparison.Ordinal);
        var measure = journey.IndexOf("Measure-KillTag $kill $killTag", button, StringComparison.Ordinal);
        var report = journey.IndexOf("Failed=$failedNames", measure, StringComparison.Ordinal);
        Assert.True(scroll >= 0 && button > scroll && measure > button && report > measure,
            "the tag is scrolled into view, the button is found again, both are measured, and the failed conditions are reported");
        // The tag is judged only after the scroll, never by the position that it had before the page scrolled to it.
        Assert.DoesNotContain("IntersectsWith($kill.Current.BoundingRectangle)", journey, StringComparison.Ordinal);
    }

    private sealed class InlineAgentDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action)
        {
            action();
            return true;
        }
    }

    private sealed class AgentOperationDialogs(IEnumerable<bool> decisions, NativeSmokeRuntime? runtime = null)
        : IAgentSandboxDialogs
    {
        private readonly Queue<bool> decisions = new(decisions);
        internal List<(SandboxOperation Operation, SandboxConfig Config, Guid Id,
            ImmutableArray<string> Argv, bool Destinations)> Requests { get; } = [];
        internal ImmutableArray<SandboxOperation> RequestedOperations =>
            Requests.Select(request => request.Operation).ToImmutableArray();
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token)
        {
            // The real dialogs read the layout at this moment, when the dialog is built.
            Requests.Add((operation, config, id, argv, runtime?.AgentOperationDestinations == true));
            return Task.FromResult(decisions.Dequeue());
        }
    }

    private sealed class AgentOperationManager : ISandboxManager
    {
        private readonly NativeSmokeSandboxOperationGate operations;
        public AgentOperationManager(Func<ISandboxAuthorizer> authorizer, NativeSmokeRuntime runtime) =>
            operations = new NativeSmokeSandboxOperationGate(authorizer, runtime);
#pragma warning disable CS0067
        public event EventHandler? Changed;
#pragma warning restore CS0067
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            operations.RunAsync(SandboxOperation.Create, config, NativeSmokeRuntime.AgentOperationCreateId, [],
                () => new SandboxInstance(NativeSmokeRuntime.AgentOperationCreateId, "", SandboxState.Running,
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1), null), token);
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            operations.RunAsync(SandboxOperation.Execute, NativeSmokeRuntime.AgentOperationConfig, id, command,
                () => new ExecResult(0, "", "", false), token);
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult<ImmutableArray<SandboxInstance>>([]);
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => operations.RunAsync(
            SandboxOperation.Destroy, NativeSmokeRuntime.AgentOperationConfig, id, [], () => { }, token);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static Task InvokeNativeSmokeOperationAsync(ISandboxManager manager, SandboxOperation operation) =>
        operation switch
        {
            SandboxOperation.Create => manager.CreateAsync(NativeSmokeRuntime.AgentOperationConfig, default),
            SandboxOperation.Execute => manager.ExecuteAsync(NativeSmokeRuntime.AgentOperationExistingId,
                NativeSmokeRuntime.AgentOperationArgv, default),
            SandboxOperation.Destroy => manager.DestroyAsync(
                NativeSmokeRuntime.AgentOperationExistingId, default),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };

    private sealed class AgentOperationAuthorizer : ISandboxAuthorizer
    {
        public bool Granted { get; set; }
        public int Releases { get; private set; }
        public Task<ISandboxAuthorizationLease?> AuthorizeAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) =>
            Task.FromResult<ISandboxAuthorizationLease?>(Granted ? new Lease(() => Releases++) : null);

        private sealed class Lease(Action release) : ISandboxAuthorizationLease
        {
            public ValueTask DisposeAsync()
            {
                release();
                return ValueTask.CompletedTask;
            }
        }
    }
}
