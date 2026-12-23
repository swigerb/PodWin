using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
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
    public async Task ContainerActionScenarioUsesAFullIdAndCountsOnlyDispatchedMutations()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument]);
        var inventory = await fake.RunAsync(
            ["--session", "UI smoke", "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);

        Assert.Contains(NativeSmokeRuntime.ContainerActionsId, inventory.StandardOutput,
            StringComparison.Ordinal);
        Assert.Equal(64, NativeSmokeRuntime.ContainerActionsId.Length);
        Assert.Equal(0, fake.ContainerMutations);

        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        foreach (var arguments in new[]
        {
            ContainerLifecycleCommandBuilder.BuildStop(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context),
            ContainerLifecycleCommandBuilder.BuildRestart(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context),
            ContainerLifecycleCommandBuilder.BuildRemove(
                new(69, "UI smoke"), NativeSmokeRuntime.ContainerActionsId, context, true, true)
        })
            await fake.RunAsync(arguments, default);

        Assert.Equal(3, fake.ContainerMutations);
    }

    [Fact]
    public void ContainerActionsUseAQualifiedNativeSmokeContextWithoutChangingTheRealGate()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.ContainerActionsArgument]);
        var method = typeof(NativeSmokeRuntime).GetMethod(
            "ContainerActionsCapabilityContext",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        var context = Assert.IsType<RuntimeCapabilityContext>(
            method.Invoke(fake, [RuntimeChannel.Direct]));

        Assert.Equal(
            new RuntimeCapabilityContext(
                "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300,
                RuntimeArchitecture.X64, RuntimeChannel.Direct),
            context);
        Assert.True(RuntimeCapabilities.Evaluate(
            context, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);

        var hosted = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26100,
            RuntimeArchitecture.X64, RuntimeChannel.Direct);
        Assert.False(RuntimeCapabilities.Evaluate(
            hosted, RuntimeOperation.ContainerCreateStartStopDelete).IsAvailable);

        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        var start = source.IndexOf(
            "private RuntimeCapabilityContext ContainerCapabilityContext()",
            StringComparison.Ordinal);
        var end = source.IndexOf(
            "private ImageTagViewModel CreateImageTagViewModel(",
            start,
            StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var methodBody = source[start..end];
        Assert.Contains(
            "#if PODWIN_UI_SMOKE\n        _ = viewModel;\n        return NativeSmokeRuntime.Instance.ContainerActionsCapabilityContext(",
            methodBody,
            StringComparison.Ordinal);
        Assert.Contains("#else\n        return new(", methodBody, StringComparison.Ordinal);
        Assert.Contains("#endif", methodBody, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerActionNativeJourneyCancelsStopAndDeleteWithDefaultOffOptions()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ContainerActions", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-container-actions", script, StringComparison.Ordinal);
        Assert.Contains("foreach ($action in 'Stop', 'Delete')", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDeleteForce", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDeleteVolumes", script, StringComparison.Ordinal);
        Assert.Contains("Save-HoverTooltipScreenshot 'container-delete-confirm-dark'", script,
            StringComparison.Ordinal);
        Assert.Contains("zero container mutations", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerActionsStatusUsesTheLocalizedResourcePattern()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-ContainerActions"],
        """
        $function = (Get-Command Assert-ContainerActions).ScriptBlock.Ast
        $calls = @($function.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.CommandAst] -and
                $node.GetCommandName() -ceq 'Assert-SessionStatusName'
        }, $true))
        if ($calls.Count -ne 1) {
            throw "Expected one container-actions status assertion; found $($calls.Count)."
        }
        $argument = $calls[0].CommandElements[1]
        if ($argument -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
            throw 'The container-actions status assertion must not use a literal.'
        }
        if (-not $argument.Extent.Text.Contains("Get-ResourceValue 'SessionStatusConnected'") -or
            -not $argument.Extent.Text.Contains('Get-ExpectedUiText')) {
            throw "Container-actions status is not resource-derived: $($argument.Extent.Text)"
        }
        """);

        Assert.True(run.ExitCode == 0, $"Container-actions localized status failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public async Task ContainerStartScenarioCountsOneStartAndRefreshObservesRunning()
    {
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerStartArgument]);
        var session = new RuntimeSession(69, "UI smoke");
        var context = new RuntimeCapabilityContext(
            "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
        var stopped = await fake.RunAsync(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);
        var stoppedInspect = await fake.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json",
                NativeSmokeRuntime.ContainerActionsId],
            default);

        Assert.Contains("\"State\":\"exited\"", stopped.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(0, stoppedInspect.ExitCode);
        Assert.Contains(NativeSmokeRuntime.ContainerActionsId, stoppedInspect.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains("\"Status\":\"exited\"", stoppedInspect.StandardOutput,
            StringComparison.Ordinal);
        await fake.RunAsync(
            ContainerLifecycleCommandBuilder.BuildStart(
                session, NativeSmokeRuntime.ContainerActionsId, context),
            default);
        var runningInspect = await fake.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json",
                NativeSmokeRuntime.ContainerActionsId],
            default);
        var running = await fake.RunAsync(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);

        Assert.Equal(1, fake.ContainerMutations);
        Assert.Contains("container-start", fake.Trace, StringComparison.Ordinal);
        Assert.DoesNotContain("container-restart", fake.Trace, StringComparison.Ordinal);
        Assert.Contains("\"Status\":\"running\"", runningInspect.StandardOutput,
            StringComparison.Ordinal);
        Assert.Contains("\"State\":\"running\"", running.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerStartNativeJourneyIsPinnedToRowAndDetailsStart()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        Assert.Contains("[switch] $ContainerStart", script, StringComparison.Ordinal);
        Assert.Contains("--native-smoke-container-start", script, StringComparison.Ordinal);
        Assert.Contains("ContainerDetailsStart", script, StringComparison.Ordinal);
        Assert.Contains("ContainerStartAction_", script, StringComparison.Ordinal);
        Assert.Contains("one exact Start produced an observed Running refresh with no Restart",
            script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResourceUsageNativeScenarioCountsOnlyConfirmedFiniteReads()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        await service.CreateAsync(
            NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedRequest, default);
        var target = new RuntimeSession(70, "PodWin");

        Assert.Equal(0, fake.ResourceUsageReads);
        var rows = await fake.ReadResourceUsageAsync(target, default);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, fake.ResourceUsageReads);
        Assert.EndsWith(",owned:stats", fake.Trace, StringComparison.Ordinal);
    }

    [Fact]
    public void ResourceUsageNativeJourneyPinsOpenCancelReadAndRefreshDispatches()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var journey = FunctionBody(script, "function Assert-OwnedSessionJourney {");

        Assert.Contains("Invoke-Button 'ContainerReadResourceUsage'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $networkTrace", journey, StringComparison.Ordinal);
        Assert.Contains("'Not reported'", journey, StringComparison.Ordinal);
        Assert.Contains("'0.00%'", journey, StringComparison.Ordinal);
        Assert.Contains("'0 B / 1 GiB'", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'ContainerResourceUsageRefresh'", journey, StringComparison.Ordinal);
        Assert.Contains("$statsTrace = \"$statsTrace,owned:stats\"", journey, StringComparison.Ordinal);
        Assert.Contains("Cancel dispatched zero; each confirmed read dispatched exactly once",
            journey, StringComparison.Ordinal);
    }
}
