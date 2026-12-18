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
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    [Fact]
    public async Task SettingsAreIsolatedAndCanceledCallsDoNotDispatch()
    {
        var fake = new NativeSmokeRuntime();
        await fake.SaveAsync(new(Appearance.Dark), CancellationToken.None);
        Assert.Equal(Appearance.Dark, (await fake.LoadAsync(CancellationToken.None)).Settings.Appearance);
        Assert.Equal(Appearance.System, (await new NativeSmokeRuntime().LoadAsync(CancellationToken.None)).Settings.Appearance);
        await Assert.ThrowsAsync<OperationCanceledException>(() => fake.RunAsync(["info", "--format", "json"], new(true)));
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task PrerequisiteGateIsReadyWithoutProbingAndCancellationRecordsNothing()
    {
        var fake = new NativeSmokeRuntime();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
        Assert.Equal("", fake.Trace);
        var report = await fake.CheckAsync(RuntimeOperation.Logs, CancellationToken.None);
        Assert.True(report.IsReady);
        Assert.Empty(report.Issues);
        Assert.Equal("gate:Logs", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task GatedCompositionMatchesTheNativeOracleTrace()
    {
        var fake = new NativeSmokeRuntime();
        var client = new WslcClient(fake);
        var model = new MainViewModel(client, NullLogger<MainViewModel>.Instance, LocalizationTests.English, fake);
        await model.DiscoverCommand.ExecuteAsync(null);
        const string startup = "gate:Discover,info";
        Assert.Equal(startup, fake.Trace);
        var session = Assert.Single(model.Environment!.Sessions);

        var dialogs = new ScriptedDialogs(false, true);
        var connection = new ConnectionService(client, dialogs, fake);
        Assert.Null(await connection.ConnectAsync(session, CancellationToken.None));
        Assert.Equal(startup, fake.Trace);
        Assert.Equal(0, fake.InventoryReads);

        Assert.NotNull(await connection.ConnectAsync(session, CancellationToken.None));
        const string connected = startup + ",gate:Inventory,info,containers,images";
        Assert.Equal(connected, fake.Trace);
        Assert.Equal(2, fake.InventoryReads);

        var failure = await Assert.ThrowsAsync<WslcCommandException>(
            () => connection.RefreshAsync(session, CancellationToken.None));
        Assert.Equal(5, failure.ExitCode);
        Assert.Equal(connected + ",gate:Inventory,info,containers-fail", fake.Trace);
        Assert.Equal(3, fake.InventoryReads);
        Assert.Equal(2, dialogs.Prompts);
    }

    [Fact]
    public async Task PrerequisiteRetryBlocksDiscoveryThenRecoversThroughTheProductionCommand()
    {
        var fake = new NativeSmokeRuntime(prerequisiteRetry: true);
        var model = new MainViewModel(new WslcClient(fake), NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, fake);
        await model.DiscoverCommand.ExecuteAsync(null);
        var startupEnvironment = model.Environment;
        Assert.NotNull(startupEnvironment);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), Assert.Single(startupEnvironment.Sessions));
        const string startup = "gate:Discover,info";
        Assert.Equal(startup, fake.Trace);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.False(model.Discovery.HasHelpLink);

        var failure = await Assert.ThrowsAsync<RuntimePrerequisiteException>(
            () => model.DiscoverCommand.ExecuteAsync(null));
        Assert.Equal(PrerequisiteFailure.PlatformMissing, Assert.Single(failure.Report.Issues).Failure);
        Assert.Null(model.Environment);
        Assert.True(model.Discovery.IsError);
        Assert.Equal("Prerequisites need attention", model.Discovery.Title);
        var row = Assert.Single(model.Discovery.Checklist);
        Assert.Equal(PrerequisiteFailure.PlatformMissing, row.Failure);
        Assert.Equal("Virtual Machine Platform is missing", row.Title);
        Assert.Equal("Needs attention", row.Status);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.Equal("Microsoft WSL setup", model.Discovery.HelpLabel);
        Assert.Equal(DiscoveryNotice.WslInstallUri, model.Discovery.HelpUri);
        const string blocked = startup + ",gate:Discover,prerequisite:PlatformMissing";
        Assert.Equal(blocked, fake.Trace);
        Assert.Equal(0, fake.InventoryReads);

        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.NotNull(model.Environment);
        Assert.NotSame(startupEnvironment, model.Environment);
        Assert.Equal(new RuntimeSession(69, "UI smoke"), Assert.Single(model.Environment.Sessions));
        Assert.False(model.Discovery.IsError);
        Assert.Equal("Choose an existing session", model.Discovery.Title);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.False(model.Discovery.HasHelpLink);
        Assert.Equal(blocked + ",gate:Discover,info", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
    }

    [Fact]
    public async Task PrerequisiteRetryIsOptInAndEachInstanceHasItsOwnOneShotSequence()
    {
        var first = new NativeSmokeRuntime(prerequisiteRetry: true);
        var second = new NativeSmokeRuntime(prerequisiteRetry: true);
        var normal = new NativeSmokeRuntime();
        foreach (var fake in new[] { first, second })
        {
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
            Assert.Empty(fake.Trace);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => fake.CheckAsync(RuntimeOperation.Discover, new(true)));
            Assert.Equal("gate:Discover", fake.Trace);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Inventory, default)).IsReady);
            var blocked = await fake.CheckAsync(RuntimeOperation.Discover, default);
            Assert.Equal(PrerequisiteFailure.PlatformMissing, Assert.Single(blocked.Issues).Failure);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            Assert.True((await fake.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
            Assert.Equal("gate:Discover,gate:Inventory,gate:Discover,prerequisite:PlatformMissing," +
                "gate:Discover,gate:Discover", fake.Trace);
            Assert.Equal(0, fake.InventoryReads);
        }
        for (var attempt = 0; attempt < 4; attempt++)
            Assert.True((await normal.CheckAsync(RuntimeOperation.Discover, default)).IsReady);
        Assert.Equal("gate:Discover,gate:Discover,gate:Discover,gate:Discover", normal.Trace);
    }

    [Fact]
    public async Task UnknownArchitectureScenarioUsesThePrerequisiteReasonWithoutDispatchingRuntimeReads()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.UnknownArchitectureArgument]);

        var report = await fake.CheckAsync(RuntimeOperation.Discover, CancellationToken.None);

        Assert.Equal(PrerequisiteFailure.UnsupportedArchitecture, Assert.Single(report.Issues).Failure);
        Assert.Equal("gate:Discover,prerequisite:UnsupportedArchitecture", fake.Trace);
        Assert.Equal(0, fake.InventoryReads);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UnknownArchitectureArgument, NativeSmokeRuntime.LargeInventoryArgument]));
        Assert.DoesNotContain("arm64", NativeSmokeRuntime.UnknownArchitectureArgument, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownArchitectureHarnessUsesAnIsolatedNativeSmokeArgumentAndChecksEveryPage()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.UnknownArchitectureArgument}'";
        Assert.Contains(argument, source, StringComparison.Ordinal);
        Assert.Contains("Assert-UnknownArchitectureJourney", source, StringComparison.Ordinal);
        Assert.Contains(
            "Wait-VisiblePageContent $pageName $page[1]",
            source,
            StringComparison.Ordinal);
        var journey = FunctionBody(source.ReplaceLineEndings("\n"), "function Assert-UnknownArchitectureJourney {");
        Assert.Contains("Wait-VisiblePageContent $pageName $page[1]", journey,
            StringComparison.Ordinal);
        foreach (var resourceKey in new[]
        {
            "DiscoveryRuntimeUnavailableTitle",
            "DiscoveryRuntimeUnavailableSummary",
            "DiscoveryPrerequisiteUnsupportedArchitectureTitle",
            "DiscoveryPrerequisiteUnsupportedArchitectureMessage",
            "EnvironmentRuntimeUnavailableValue",
            "EnvironmentDiscoveryFailedValue"
        })
            Assert.Contains($"Get-ResourceValue '{resourceKey}'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ExpectedUiText (Get-ResourceValue", journey, StringComparison.Ordinal);
        Assert.Contains("Visible-Name $noticeTitle", journey, StringComparison.Ordinal);
        Assert.Contains("Visible-Name $noticeMessage", journey, StringComparison.Ordinal);
        Assert.Contains(
            "if ((Visible-Name $checklistTitle) -or (Visible-Name $checklistMessage))",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Visible-Name 'Container features are unavailable on this processor architecture'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "if (By-Id 'PrerequisiteChecklist')",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("$element = Wait-InViewport {", journey,
            StringComparison.Ordinal);
        foreach (var action in new[]
        {
            "ContainersConnectSession", "ImagesConnectSession", "VolumesConnectSession",
            "NetworksConnectSession", "AgentMcpEnable"
        })
            Assert.Contains(action, source, StringComparison.Ordinal);
        Assert.Contains("@('NavigateAgentSandboxes', 'AgentSandboxesPageReady', 'AgentMcpEnable',",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentMcpConnectSession", journey, StringComparison.Ordinal);
        Assert.Contains("Limits", source, StringComparison.Ordinal);
        Assert.Contains("prerequisite:UnsupportedArchitecture", source, StringComparison.Ordinal);
        foreach (var step in new[]
        {
            "foreach ($theme in @('Light', 'Dark'))",
            "Select-Navigation $page[0]",
            "Wait-VisiblePageContent $pageName $page[1]",
            "Assert-ButtonAbsentOrDisabled $page[2]",
            "Assert-RuntimeUnavailableGuide $page[3]",
            "Select-Navigation 'NavigateEnvironment'",
            "Assert-RuntimeUnavailableGuide 'Arm64LearnAboutSupport'",
            "if ($values.Count -ge 4)",
            "Assert-Calls 0 $startupTrace"
        })
            Assert.Contains(step, journey, StringComparison.Ordinal);
    }

    [Fact]
    public void PrerequisiteRetryHarnessUsesTheFixtureArgumentOnlyAfterCompiledPreflight()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        source = source.ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.PrerequisiteRetryArgument}'";
        Assert.Contains("if ($PrerequisiteRetry) { " + argument + " }", source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
        Assert.Contains("if ($PrerequisiteRetry) {\n        $phase = 'prerequisite failure and retry'\n" +
            "        Assert-PrerequisiteRetry\n        return\n    }",
            source.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        var normalized = source.ReplaceLineEndings("\n");
        Assert.Contains("without the legacy single-cause NoticeHelpLink", normalized, StringComparison.Ordinal);
        Assert.Contains("keyboard\nactivation of Check again for prerequisites", normalized, StringComparison.Ordinal);
        Assert.Contains("clears the checklist, and restores Discover without opening a help link",
            normalized, StringComparison.Ordinal);
        Assert.Contains("blocked prerequisites still exposed ContainersConnectSession",
            normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ImagesConnectSession", normalized, StringComparison.Ordinal);
        Assert.Contains("VolumesConnectSession", normalized, StringComparison.Ordinal);
        Assert.Contains("expected at least 12 DIP", normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("the recovered first-run setup card", normalized, StringComparison.Ordinal);
        Assert.Contains("the recovered setup card replacing the Containers Connect action",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-ForUi { By-Id 'ContainersConnectSession' } 'recovered Containers Connect action'",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-DisabledButton 'RefreshButton' 'Discovery recovery connected a session.'",
            normalized, StringComparison.Ordinal);
        Assert.DoesNotContain("Retry discovery stays available", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainersHarnessAcceptsOnlyVisiblePageOrSingleShellCta()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var helper = FunctionBody(source, "function Wait-VisiblePageContent(");
        Assert.Contains("Wait-ScaleAwarePageSentinel", helper,
            StringComparison.Ordinal);
        var sentinel = FunctionBody(source, "function Wait-ScaleAwarePageSentinel(");
        Assert.Contains("Get-ViewportChain $candidate", sentinel, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $bounds $chain.Rect", sentinel,
            StringComparison.Ordinal);
        Assert.Contains("sentinelDeadline", helper, StringComparison.Ordinal);
        Assert.Contains("cardDeadline", helper, StringComparison.Ordinal);
        Assert.Contains("'FirstRunSetupCard', 'RuntimeUnavailableActions'", helper,
            StringComparison.Ordinal);
        Assert.Contains("did not become stable and visible after scale-aware scroll", sentinel,
            StringComparison.Ordinal);
        Assert.Contains("if (By-Id 'ContainersConnectSession')", helper,
            StringComparison.Ordinal);
        Assert.Contains("'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton'",
            helper, StringComparison.Ordinal);
        Assert.Contains("MEASURED:", helper, StringComparison.Ordinal);

        var pseudo = FunctionBody(source, "function Assert-PseudoLocaleJourney(");
        var accessKeys = FunctionBody(source,
            "function Assert-AccessKeyTipsOnEveryDestination(");
        var unknownArchitecture = FunctionBody(source, "function Assert-UnknownArchitectureJourney {");
        Assert.Contains("Wait-VisiblePageContent $destination $readyId", pseudo,
            StringComparison.Ordinal);
        Assert.Contains("Wait-VisiblePageContent $expected[0] $expected[1]", accessKeys,
            StringComparison.Ordinal);
        Assert.Contains("Wait-VisiblePageContent $pageName $page[1]", unknownArchitecture,
            StringComparison.Ordinal);
    }
}
