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
    public void DialogGeometryHarnessPinsTheSelectedContainerName()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("$inspectorName.Current.Name -ne 'smoke-web'", body, StringComparison.Ordinal);
        Assert.Contains("foreach ($actionId in 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerClearSelection')",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Visible-Name 'Selected: smoke-web'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void DialogGeometryHarnessMeasuresTheListAndInspectorViewportsPrecisely()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-DialogGeometryJourney {");

        Assert.Contains(
            "Get-ContainerInventoryScrollEvidence $status",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Rect]::Intersect($rowRect, $chain.Rect)",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "Test-ContainerRowFitDecision",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$innerScrollPattern.Current.VerticallyScrollable",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$viewportHeightDip -lt $requiredHeight",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$requiredHeight = [Math]::Max($headerHeight + $rowHeightDip, 92)",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "[Math]::Ceiling($innerViewportRect.Height / $rowScale.Rasterization)",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$inspectorTopElement = Wait-InViewport { By-Id 'ContainerInspectorId' }",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "$inspector = Wait-ForUi { By-Id 'ContainerInspector' }",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$inspectorHeight = [Math]::Max(0, $visibleBottom - $visibleTop)",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("$($viewportHeightDip:F1)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("$($inspectorHeight:F1)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectedOwnerJourneysUseHealthyFooterAndStaleStoppedProjection()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        var altF4 = FunctionBody(source, "function Assert-AltF4CloseJourney {");

        Assert.Contains("Assert-FooterSnapshotText 'Owned'", owned, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-FooterSnapshotText 'Default'", owned, StringComparison.Ordinal);
        Assert.DoesNotContain("footer snapshot reads connected", owned, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'",
            owned, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session' $true",
            owned, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session' $true",
            altF4, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName 'Session stopped (connection stale)'",
            altF4, StringComparison.Ordinal);
        var stoppedFlyout = FunctionBody(source, "function Assert-StoppedOwnedSessionFlyout(");
        Assert.Contains("-Present 'ObserveOwnedSessionButton', 'DisconnectButton'",
            stoppedFlyout, StringComparison.Ordinal);
        Assert.Contains("-Absent 'TerminateOwnedSessionButton', 'DiscoverButton'",
            stoppedFlyout, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagePullJourneyDisconnectsBeforeDiscoveringTheExternalSession()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-ImagePullJourney {");

        var disconnect = journey.IndexOf(
            "Invoke-Button 'DisconnectButton'", StringComparison.Ordinal);
        var discover = journey.IndexOf("Invoke-Button 'DiscoverButton'", StringComparison.Ordinal);
        Assert.True(disconnect >= 0 && discover > disconnect,
            "the connected owner must be explicitly detached before Discover becomes available");
        Assert.Contains(
            "Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning')",
            journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultJourneyStartsTheSwitchFromTheExternalNetworksEmptyStateAndCancelsWithoutDispatch()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var phase = source.IndexOf("$script:phase = 'external network session action'", StringComparison.Ordinal);
        var navigation = source.IndexOf("Select-Navigation 'NavigateNetworks'", phase, StringComparison.Ordinal);
        var action = source.IndexOf("Wait-ForUi { By-Id 'NetworksSwitchToPodWinSession' }", navigation, StringComparison.Ordinal);
        var invoke = source.IndexOf("Invoke-Button 'NetworksSwitchToPodWinSession'", action, StringComparison.Ordinal);
        var form = source.IndexOf("Visible-Name $setupFormTitle", invoke, StringComparison.Ordinal);
        var trace = source.IndexOf("Assert-Calls 2 $connectedTrace", form, StringComparison.Ordinal);
        var cancel = source.IndexOf("Invoke-Button 'CloseButton'", trace, StringComparison.Ordinal);
        var traceAfterCancel = source.IndexOf("Assert-Calls 2 $connectedTrace", cancel, StringComparison.Ordinal);

        Assert.True(phase >= 0 && navigation > phase && action > navigation && invoke > action &&
            form > invoke && trace > form && cancel > trace && traceAfterCancel > cancel,
            "the external Networks CTA must start the switch at its settings form, and Cancel must add no call");
        Assert.Contains("foreach ($readId in 'NetworksRead', 'NetworksEmptyStateRead')", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyDeclinesThenConfirmsTheNetworkReadBeforeTerminate()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains("$startupTrace = if ($UnknownArchitecture)", source, StringComparison.Ordinal);
        Assert.Contains("'gate:Discover,info'", source, StringComparison.Ordinal);
        Assert.Contains("'gate:Discover,prerequisite:UnsupportedArchitecture'", source,
            StringComparison.Ordinal);
        Assert.Contains("$createTrace = \"$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70\"", source, StringComparison.Ordinal);
        Assert.Contains("$observeTrace = \"$createTrace,info,owned:containers,owned:images,info\"", source, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedConnectTrace = \"$observeTrace,gate:Inventory,info,owned:containers,owned:images\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$rediscoveredTrace = \"$ownedConnectTrace,gate:Discover,info\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$detachedNetworkTrace = \"$rediscoveredTrace,owned:networks,owned:network-inspect\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$ownedReconnectTrace = \"$detachedNetworkTrace,gate:Inventory,info,owned:containers,owned:images\"",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "$networkTrace = \"$ownedReconnectTrace,gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect\"",
            source, StringComparison.Ordinal);
        Assert.Contains("$terminateTrace = \"$networkTrace,owner:terminate\"", source, StringComparison.Ordinal);
        Assert.Contains(
            "Invoke-Button 'EnvironmentDiscoverButton'", source, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-Calls 0 $rediscoveredTrace", source, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains(
            "[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("PROCESSOR_ARCHITECTURE", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("PROCESSOR_ARCHITEW6432", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("ARM64 network Delete unavailable reason", journey, StringComparison.Ordinal);

        var initialConnection = journey.IndexOf("'owned connection from OwnedSession'", StringComparison.Ordinal);
        var initialDisconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", initialConnection, StringComparison.Ordinal);
        var networkPhase = journey.IndexOf("$script:phase = 'owned network read'", initialDisconnect, StringComparison.Ordinal);
        var emptyStateRead = journey.IndexOf("Invoke-Button 'NetworksEmptyStateRead'", networkPhase, StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", emptyStateRead, StringComparison.Ordinal);
        var canceled = journey.IndexOf("By-Name 'Network read canceled. No current network inventory is available.'", decline, StringComparison.Ordinal);
        var toolbarRead = journey.IndexOf("Invoke-NamedButton 'Read networks of the PodWin session'", canceled, StringComparison.Ordinal);
        var confirmButton = journey.IndexOf("Invoke-Button 'PrimaryButton'", toolbarRead, StringComparison.Ordinal);
        var detachedTrace = journey.IndexOf("Assert-Calls 0 $detachedNetworkTrace", confirmButton, StringComparison.Ordinal);
        var reconnect = journey.IndexOf("'owned reconnect consent title'", detachedTrace, StringComparison.Ordinal);
        var connectedRead = journey.IndexOf("'connected network re-read consent title'", reconnect, StringComparison.Ordinal);
        var actions = journey.IndexOf("By-Id 'NetworkActions_0123456789ab'", connectedRead, StringComparison.Ordinal);
        var disabled = journey.IndexOf("$deleteAction.Current.IsEnabled", actions, StringComparison.Ordinal);
        var guardPass = journey.IndexOf("endpoint-bearing owned network read used the mutation inventory path",
            disabled, StringComparison.Ordinal);
        var deleteDialog = journey.IndexOf("Visible-Name 'Delete network podwin-empty?'", guardPass,
            StringComparison.Ordinal);
        var cancel = journey.IndexOf("Invoke-Button 'CloseButton'", deleteDialog, StringComparison.Ordinal);
        var noMutation = journey.IndexOf("Assert-Calls 0 $networkTrace", cancel, StringComparison.Ordinal);
        var confirmedDelete = journey.IndexOf(
            "'the confirmed network Delete dialog'\n    Invoke-Button 'PrimaryButton'", noMutation, StringComparison.Ordinal);
        var recovery = journey.IndexOf("Assert-FailedRefreshRecovery 'NetworksOutcome'", confirmedDelete, StringComparison.Ordinal);
        var finalDisconnect = journey.IndexOf("Invoke-Button 'DisconnectButton'", recovery, StringComparison.Ordinal);
        var terminate = journey.IndexOf("Invoke-Button 'TerminateOwnedSessionButton'", finalDisconnect, StringComparison.Ordinal);
        Assert.True(initialConnection >= 0 && initialDisconnect > initialConnection && networkPhase > initialDisconnect
            && emptyStateRead > networkPhase && decline > emptyStateRead && canceled > decline && toolbarRead > canceled
            && confirmButton > toolbarRead && detachedTrace > confirmButton && reconnect > detachedTrace
            && connectedRead > reconnect && actions > connectedRead && disabled > actions
            && guardPass > disabled && deleteDialog > guardPass && cancel > deleteDialog && noMutation > cancel
            && confirmedDelete > noMutation && recovery > confirmedDelete
            && finalDisconnect > recovery && terminate > finalDisconnect,
            "the owned journey must prove detached reads, reconnect and re-read, the endpoint guard, a canceled Delete, and a confirmed one");
        Assert.Contains("endpoint-bearing network action menu closed", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'network-delete-confirm-dark'", journey, StringComparison.Ordinal);
        Assert.Contains("Cancel was default and recorded zero mutations", journey, StringComparison.Ordinal);
        Assert.Contains("SKIP: owned network read and Delete dialog are x64-only on this host.", journey, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(journey, "owned:network-remove"));
    }

    [Fact]
    public void StoppedSessionJourneysUseBadgesGuidanceAndStateSpecificCloseCopy()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        foreach (var function in new[] {
                 "function Assert-AltF4CloseJourney {",
                 "function Assert-OwnedSessionJourney {",
                 "function Assert-LateTermination {",
                 "function Assert-ImagePullJourney {"
             })
        {
            var journey = FunctionBody(source, function);
            Assert.DoesNotContain("Read-OwnedStatus 'Running'", journey, StringComparison.Ordinal);
            Assert.DoesNotContain("Read-OwnedStatus 'Stopped'", journey, StringComparison.Ordinal);
            Assert.DoesNotContain("Read-OwnedStatus $stoppedText", journey, StringComparison.Ordinal);
        }

        Assert.Contains(
            "Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'",
            FunctionBody(source, "function Assert-OwnedSessionJourney {"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (cancel)'",
            FunctionBody(source, "function Assert-AltF4CloseJourney {"),
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StoppedOwnedSessionExitConsent 'Owned exit consent'",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CloseWithConsentDialogPinsVisibleNonPrimaryOwnerTraceContract()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");

        var journey = FunctionBody(source, "function Assert-CloseWithDialogJourney {");
        Assert.Contains("Prepare-CloseWithDialogOwnedSession", journey, StringComparison.Ordinal);
        Assert.Contains("Prepare-CloseWithDialogConsentOwner", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseConsentWhileVisible $closePath", journey, StringComparison.Ordinal);
        Assert.Contains("else {\n                    Request-CloseWithDialog $closePath", journey,
            StringComparison.Ordinal);

        var consentOwner = FunctionBody(source, "function Prepare-CloseWithDialogConsentOwner");
        Assert.Contains("Invoke-Button 'PrimaryButton'", consentOwner, StringComparison.Ordinal);
        Assert.Contains("Connected · PodWin session", consentOwner, StringComparison.Ordinal);

        var openDialog = FunctionBody(source, "function Open-CloseWithDialog");
        var consentOpen = openDialog.IndexOf("        'ConsentDialog' {", StringComparison.Ordinal);
        Assert.True(consentOpen >= 0, "The close-with-dialog harness must open a ConsentDialog case.");
        var consentBranchEnd = openDialog.IndexOf("        default {", consentOpen, StringComparison.Ordinal);
        var consentBranch = openDialog[consentOpen..consentBranchEnd];
        Assert.Contains("Invoke-Button 'TerminateOwnedSessionButton'", consentBranch,
            StringComparison.Ordinal);
        Assert.Contains("Visible-Name 'Terminate PodWin (ID 70)?'", consentBranch,
            StringComparison.Ordinal);
        Assert.Contains("Wait-ConsentPrimaryWithoutSessionFlyout", consentBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain("CloseButton", consentBranch, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", consentBranch, StringComparison.Ordinal);

        var journeyConsentLines = string.Join("\n", journey.Split("\n")
            .Where(line => line.Contains("ConsentDialog", StringComparison.Ordinal)));
        Assert.DoesNotContain("CloseButton", journeyConsentLines, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", journeyConsentLines, StringComparison.Ordinal);

        var closeConsent = FunctionBody(source, "function Assert-CloseConsentWhileVisible");
        Assert.DoesNotContain("CloseButton", closeConsent, StringComparison.Ordinal);
        Assert.Contains("ConsentDialog still visible at close time", closeConsent,
            StringComparison.Ordinal);
        Assert.Contains("Get-CloseConsentOwnerTrace", closeConsent, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseConsentOwnerExists $ownerSnapshot.Trace", closeConsent,
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", closeConsent, StringComparison.Ordinal);
        Assert.Contains("owner trace unchanged", closeConsent, StringComparison.Ordinal);
        Assert.Contains("Invoke-NamedButton 'Release and close'", closeConsent,
            StringComparison.Ordinal);
        var visible = closeConsent.IndexOf("$consent.Current.IsOffscreen", StringComparison.Ordinal);
        var request = closeConsent.IndexOf("Request-CloseWithDialog $ClosePath", StringComparison.Ordinal);
        var unchanged = closeConsent.IndexOf("Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", StringComparison.Ordinal);
        var release = closeConsent.IndexOf("Invoke-NamedButton 'Release and close'", StringComparison.Ordinal);
        Assert.True(visible >= 0 && visible < request && request < unchanged && unchanged < release,
            "The consent must remain visible at close, be proven unchanged before exit, then close explicitly.");
        var visibleToRequest = closeConsent[visible..request];
        Assert.DoesNotContain("Invoke-", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("SetFocus", visibleToRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel", visibleToRequest, StringComparison.Ordinal);
        var afterRequest = closeConsent[request..];
        Assert.DoesNotContain("$ownerSnapshot =", afterRequest, StringComparison.Ordinal);
        Assert.Contains("\n    Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace", afterRequest,
            StringComparison.Ordinal);

        var watchdog = FunctionBody(source, "function Start-CloseWithDialogWatchdog");
        Assert.Contains("Native smoke failed: watchdog", watchdog, StringComparison.Ordinal);
        Assert.Contains("new Timer(OnElapsed", watchdog, StringComparison.Ordinal);
        Assert.Contains("[PodWinNativeSmoke.CloseWithDialogWatchdog]::new($script:process, $watchdogSeconds)",
            watchdog, StringComparison.Ordinal);
        Assert.Contains("process.StartTime == target.StartTime", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Start-Process", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-Process -Id $PID", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain(" -Name", watchdog, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)Name\s*=", watchdog);
        Assert.DoesNotContain("Get-Process PodWin", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcessesByName", watchdog, StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcesses(", watchdog, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(watchdog, @"\.Kill\s*\("));
        Assert.Contains("killTree.Invoke(target.Process, new object[] { true })", watchdog,
            StringComparison.Ordinal);
        var descendantWalk = CSharpMemberBody(watchdog, "FindDescendants(Target root)");
        var outsideDescendantWalk = watchdog.Replace(descendantWalk, string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Process.GetProcessById", outsideDescendantWalk,
            StringComparison.Ordinal);
        Assert.Single(Regex.Matches(descendantWalk, @"Process\.GetProcessById"));
        Assert.Contains("new Target(Process.GetProcessById(relation.Key), parent)",
            descendantWalk, StringComparison.Ordinal);
        Assert.Contains("child.StartTime <= parent.StartTime", descendantWalk,
            StringComparison.Ordinal);
        Assert.Contains("targetsById.Add(relation.Key, child)", descendantWalk,
            StringComparison.Ordinal);
        var currentKill = CSharpMemberBody(watchdog, "KillIfCurrent(Target target)");
        Assert.Contains("process.StartTime == target.StartTime", currentKill,
            StringComparison.Ordinal);
        Assert.Contains("process.StartTime > target.Parent.StartTime", currentKill,
            StringComparison.Ordinal);
        Assert.Contains("if (-not $isFileEntryPoint)", watchdog, StringComparison.Ordinal);
        Assert.Contains("Write-Warning 'Close-with-dialog watchdog not armed", watchdog,
            StringComparison.Ordinal);
        Assert.Contains("return\n    }", watchdog, StringComparison.Ordinal);
        var dispose = CSharpMemberBody(watchdog, "Dispose()");
        Assert.Contains("lock (sync)\n            {\n                disposed = true;",
            dispose, StringComparison.Ordinal);
        Assert.Contains("timer.Dispose();", dispose, StringComparison.Ordinal);

        var astCheck = """
            param([string] $Path)
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }

            $mainTry = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TryStatementAst] -and
                    $node.Finally -and
                    $node.Extent.Text.Contains('Start-CloseWithDialogWatchdog')
            }, $true)) | Select-Object -Last 1
            if (-not $mainTry) { throw 'The main try must contain the watchdog trigger.' }
            $starts = @($mainTry.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -eq 'Start-CloseWithDialogWatchdog'
            }, $true))
            $stops = @($mainTry.Finally.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -eq 'Stop-CloseWithDialogWatchdog'
            }, $true))
            if ($starts.Count -ne 1) { throw 'The watchdog trigger must be one executable statement in the main try.' }
            if ($stops.Count -ne 1) { throw 'The watchdog stop must be one executable statement in finally.' }

            $startFunction = $ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq 'Start-CloseWithDialogWatchdog'
            }, $true)
            $limits = @($startFunction.Body.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                    $node.Left.Extent.Text -eq '$watchdogSeconds'
            }, $true))
            if ($limits.Count -ne 1 -or
                $limits[0].Right.Extent.Text -ne '[Math]::Max($TimeoutSeconds * 2, $TimeoutSeconds * ($runCount + 2))') {
                throw 'The close-with-dialog watchdog limit expression changed.'
            }
            """;
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-EncodedCommand");
        start.ArgumentList.Add(Convert.ToBase64String(
            System.Text.Encoding.Unicode.GetBytes($"& {{ {astCheck} }} '{Path.Combine(
                HarnessSource.ExpandedOutputPath()).Replace("'", "''")}'")));
        using var astProcess = System.Diagnostics.Process.Start(start)!;
        var astOutput = astProcess.StandardOutput.ReadToEndAsync();
        var astError = astProcess.StandardError.ReadToEndAsync();
        await astProcess.WaitForExitAsync();
        var astMessage = string.Concat(await astOutput, await astError);
        Assert.True(astProcess.ExitCode == 0, astMessage);

        var trace = FunctionBody(source, "function Get-CloseConsentOwnerTrace");
        Assert.Contains("NativeSmoke;Reads=(?<Reads>\\d+);Trace=(?<Trace>.*);Theme=", trace,
            StringComparison.Ordinal);
        Assert.Contains("Native smoke did not expose the owned-session trace", trace,
            StringComparison.Ordinal);
        Assert.Contains("Reads = [int] $match.Groups['Reads'].Value", trace,
            StringComparison.Ordinal);
        Assert.Contains("Trace = $match.Groups['Trace'].Value", trace, StringComparison.Ordinal);

        var ownerExists = FunctionBody(source, "function Assert-CloseConsentOwnerExists");
        Assert.Contains("@('storage:create', 'owner:create', 'owner:start')", ownerExists,
            StringComparison.Ordinal);
        Assert.Contains("@('owner:terminate', 'owner:release', 'storage:release')", ownerExists,
            StringComparison.Ordinal);
        Assert.Contains("if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -lt 0", ownerExists, StringComparison.Ordinal);
        Assert.Contains("if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -ge 0", ownerExists, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WatchdogIsolationNaturalSentinelExitIsClassifiedSeparately()
    {
        using var sentinel = StartHiddenSentinel();
        using var sibling = StartHiddenSentinel();
        try
        {
            var timeline = new List<string> { "focused natural sentinel exit" };

            AssertSentinelWasNotKilled(
                sentinel,
                "focused-natural-exit",
                "Live",
                timeline);

            await ForceNaturalSentinelExitAsync(sentinel);

            var naturalExit = Assert.Throws<Xunit.Sdk.FailException>(
                () => AssertSentinelWasNotKilled(
                    sentinel,
                    "focused-natural-exit",
                    "Natural",
                    timeline));
            Assert.Contains("NATURAL SENTINEL EXIT", naturalExit.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("watchdog killed", naturalExit.Message, StringComparison.Ordinal);

            sibling.Kill(entireProcessTree: false);
            await sibling.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            sibling.Refresh();

            var watchdogKill = Assert.Throws<Xunit.Sdk.FailException>(
                () => AssertSentinelWasNotKilled(
                    sibling,
                    "focused-natural-exit",
                    "ExactKill",
                    timeline));
            Assert.Contains(
                "watchdog killed the unrelated sentinel",
                watchdogKill.Message,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "NATURAL SENTINEL EXIT",
                watchdogKill.Message,
                StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                await StopExactProcessAsync(sentinel);
            }
            catch (TimeoutException)
            {
            }

            try
            {
                await StopExactProcessAsync(sibling);
            }
            catch (TimeoutException)
            {
            }
        }
    }

    [Fact]
    public void CloseWithDialogWatchdogArmingReportsPhaseMarkers()
    {
        var source = File.ReadAllText(HarnessSource.SourceEntry).ReplaceLineEndings("\n");
        var arming = FunctionBody(source, "function Start-CloseWithDialogWatchdog {");

        Assert.Contains("[Console]::Error.WriteLine", arming, StringComparison.Ordinal);
        Assert.DoesNotContain("Write-Host 'STEP watchdog-", arming, StringComparison.Ordinal);
        Assert.Contains("elapsed=$([int] $watchdogPhaseStarted.Elapsed.TotalMilliseconds)", arming, StringComparison.Ordinal);
        foreach (var phase in new[] { "addtype-begin", "addtype-end", "arm-begin", "arm-end" })
            Assert.Contains($"Write-WatchdogStep '{phase}'", arming, StringComparison.Ordinal);
        Assert.Contains("$script:lastCloseWithDialogStep = 'addtype'", arming, StringComparison.Ordinal);
        Assert.Contains("if (-not ('PodWinNativeSmoke.CloseWithDialogWatchdog' -as [type]))",
            arming, StringComparison.Ordinal);
    }

    [Fact]
    public void CloseWithDialogWatchdogTimeoutPhaseIsParsedBehaviorally()
    {
        var (beforeStart, beforeElapsed) = ParseWatchdogPhase("STEP before-start 12:00:00.000");
        Assert.Equal(("before-start", 0), (beforeStart, beforeElapsed));

        var (addType, addElapsed) =
            ParseWatchdogPhase("STEP watchdog-addtype-begin elapsed=42\nSTEP watchdog-addtype-end elapsed=88");
        Assert.Equal("addtype-end", addType);
        Assert.Equal(88, addElapsed);
    }

    [Fact]
    public async Task CloseWithDialogWatchdogBehaviorIsSafeOnPowerShellHosts()
    {
        var harnessPath = Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var workerPath = Path.Combine(
            AppContext.BaseDirectory, $"close-watchdog-worker-{Guid.NewGuid():N}.ps1");
        var worker = """
            param(
                [Parameter(Mandatory)] [string] $Harness,
                [Parameter(Mandatory)] [string] $ImplementationPath
            )

            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $Harness, [ref] $tokens, [ref] $errors)
            if ($errors.Count -ne 0) { throw ($errors | Out-String) }

            $definitions = @()
            foreach ($name in @('Start-CloseWithDialogWatchdog', 'Stop-CloseWithDialogWatchdog')) {
                $function = $ast.Find({
                    param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -eq $name
                }, $true)
                if (-not $function) { throw "Could not AST-extract $name." }
                $definitions += $function.Extent.Text
            }

            $parameters = @'
                param(
                    [Parameter(Mandatory)] [ValidateSet('Hang', 'Normal', 'NoFile')] [string] $Mode,
                    [Parameter(Mandatory)] [int] $TargetProcessId,
                    [int] $WatchdogTimeoutSeconds = 1
                )
            '@

            $body = @'
                $script:process = [Diagnostics.Process]::GetProcessById($TargetProcessId)
                $CloseDialog = 'SessionMenu'
                $UnknownArchitecture = $false
                $CloseDialogOwnedSession = $false
                $CloseDialogPath = 'WmClose'
                $CloseDialogRepeatCount = 1
                $TimeoutSeconds = $WatchdogTimeoutSeconds

                [Console]::Error.WriteLine("STEP before-start " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                Start-CloseWithDialogWatchdog
                [Console]::Error.WriteLine("STEP after-start " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                if ($Mode -eq 'NoFile') {
                    if ($script:closeWithDialogWatchdog) {
                        Stop-CloseWithDialogWatchdog
                        throw 'The non-File invocation armed the watchdog.'
                    }
                    [Console]::Out.WriteLine('WATCHDOG_NOT_ARMED')
                    [Console]::Error.WriteLine("STEP before-return-nofile " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                    [Console]::Error.Flush()
                    return
                }

                if (-not $script:closeWithDialogWatchdog) {
                    throw 'The File invocation did not arm the watchdog.'
                }
                [Console]::Out.WriteLine('WATCHDOG_ARMED')
                [Console]::Out.Flush()

                if ($Mode -eq 'Normal') {
                    $script:process.Kill()
                    $script:process.WaitForExit()
                    Stop-CloseWithDialogWatchdog
                    Start-Sleep -Seconds 4
                    [Console]::Out.WriteLine('NORMAL_CLOSE_WAITED')
                    [Console]::Error.WriteLine("STEP before-return-normal " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                    [Console]::Error.Flush()
                    return
                }

                [Console]::Error.WriteLine("STEP before-start-sleep-hang " + [DateTime]::UtcNow.ToString('HH:mm:ss.fff'))
                [Console]::Error.Flush()
                Start-Sleep -Seconds 12
                throw 'The armed watchdog did not expire.'
            '@
            [IO.File]::WriteAllText(
                $ImplementationPath,
                ((@($parameters) + $definitions + $body) -join [Environment]::NewLine),
                [Text.UTF8Encoding]::new($true))
            """;
        File.WriteAllText(workerPath, worker, new System.Text.UTF8Encoding(true));

        var hosts = new List<string>
        {
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")
        };
        var pwsh = FindExecutableOnPath("pwsh.exe");
        if (pwsh is not null)
        {
            hosts.Add(pwsh);
        }

        var implementationPaths = new List<string>();
        var timeline = new List<string>();
        var testStart = Stopwatch.StartNew();
        try
        {
            foreach (var host in hosts)
            {
                var hostFileName = Path.GetFileName(host);
                var implementationPath = Path.Combine(
                    AppContext.BaseDirectory,
                    $"close-watchdog-implementation-{Guid.NewGuid():N}.ps1");
                implementationPaths.Add(implementationPath);
                var extract = new System.Diagnostics.ProcessStartInfo(host)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                extract.ArgumentList.Add("-NoProfile");
                extract.ArgumentList.Add("-NonInteractive");
                extract.ArgumentList.Add("-ExecutionPolicy");
                extract.ArgumentList.Add("Bypass");
                extract.ArgumentList.Add("-File");
                extract.ArgumentList.Add(workerPath);
                extract.ArgumentList.Add("-Harness");
                extract.ArgumentList.Add(harnessPath);
                extract.ArgumentList.Add("-ImplementationPath");
                extract.ArgumentList.Add(implementationPath);
                using var extraction = System.Diagnostics.Process.Start(extract)!;
                var extractionOutput = extraction.StandardOutput.ReadToEndAsync();
                var extractionError = extraction.StandardError.ReadToEndAsync();
                var extractionStarted = testStart.ElapsedMilliseconds;
                try
                {
                    await extraction.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                }
                catch (TimeoutException)
                {
                    var elapsed = testStart.ElapsedMilliseconds - extractionStarted;
                    timeline.Add($"{hostFileName} extract start={extractionStarted} elapsed={elapsed}ms timeout");
                    var message = await BuildTimeoutMessageAsync(
                        hostFileName, "extract", elapsed, extraction, extractionOutput,
                        extractionError, timeline);
                    throw new TimeoutException(message);
                }
                timeline.Add($"{hostFileName} extract start={extractionStarted} elapsed={testStart.ElapsedMilliseconds - extractionStarted}ms exit={extraction.ExitCode}");
                var extractedText = (await extractionOutput) + (await extractionError);
                Assert.True(extraction.ExitCode == 0,
                    $"Host: {hostFileName}; mode: extract; timeline:\n{FormatTimeline(timeline)}\n{extractedText}");

                foreach (var mode in new[] { "Hang", "Normal", "NoFile" })
                {
                    using var child = StartHiddenSentinel();
                    using var sibling = StartHiddenSentinel();
                    try
                    {
                        var start = new System.Diagnostics.ProcessStartInfo(host)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        };
                        start.ArgumentList.Add("-NoProfile");
                        start.ArgumentList.Add("-NonInteractive");
                        start.ArgumentList.Add("-ExecutionPolicy");
                        start.ArgumentList.Add("Bypass");
                        if (mode == "NoFile")
                        {
                            start.ArgumentList.Add("-Command");
                            start.ArgumentList.Add(
                                $"& '{implementationPath.Replace("'", "''")}' -Mode {mode} " +
                                $"-TargetProcessId {child.Id} -WatchdogTimeoutSeconds 1");
                        }
                        else
                        {
                            start.ArgumentList.Add("-File");
                            start.ArgumentList.Add(implementationPath);
                            start.ArgumentList.Add("-Mode");
                            start.ArgumentList.Add(mode);
                            start.ArgumentList.Add("-TargetProcessId");
                            start.ArgumentList.Add(child.Id.ToString(
                                System.Globalization.CultureInfo.InvariantCulture));
                            start.ArgumentList.Add("-WatchdogTimeoutSeconds");
                            start.ArgumentList.Add("1");
                        }

                        using var process = System.Diagnostics.Process.Start(start)!;
                        var outputTask = process.StandardOutput.ReadToEndAsync();
                        var errorTask = process.StandardError.ReadToEndAsync();
                        var modeStarted = testStart.ElapsedMilliseconds;
                        try
                        {
                            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));
                        }
                        catch (TimeoutException)
                        {
                            var elapsed = testStart.ElapsedMilliseconds - modeStarted;
                            timeline.Add($"{hostFileName} {mode} start={modeStarted} elapsed={elapsed}ms timeout");
                            var message = await BuildTimeoutMessageAsync(
                                hostFileName, mode, elapsed, process, outputTask,
                                errorTask, timeline);
                            throw new TimeoutException(message);
                        }
                        timeline.Add($"{hostFileName} {mode} start={modeStarted} elapsed={testStart.ElapsedMilliseconds - modeStarted}ms exit={process.ExitCode}");

                        var combined = (await outputTask) + (await errorTask);
                        if (mode == "Hang")
                        {
                            Assert.True(process.ExitCode == 1,
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            Assert.True(
                                combined.Contains(
                                    "Native smoke failed: watchdog expired after 3 seconds.",
                                    StringComparison.Ordinal),
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            AssertWatchdogExpiredWithinBound(
                                hostFileName,
                                combined,
                                DateTime.UtcNow,
                                TimeSpan.FromSeconds(10));
                            try
                            {
                                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                            }
                            catch (TimeoutException)
                            {
                                throw new TimeoutException(
                                    $"Host: {hostFileName}; mode: {mode}; elapsed: 5000ms; target process remained alive.\n" +
                                    $"Timeline:\n{FormatTimeline(timeline)}");
                            }
                            Assert.True(child.HasExited,
                                $"{hostFileName} watchdog left its target alive.\nHost: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}");
                        }
                        else
                        {
                            Assert.True(process.ExitCode == 0,
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                            Assert.DoesNotContain("Native smoke failed: watchdog expired",
                                combined, StringComparison.Ordinal);
                            Assert.True(
                                combined.Contains(
                                    mode == "Normal" ? "NORMAL_CLOSE_WAITED" : "WATCHDOG_NOT_ARMED",
                                    StringComparison.Ordinal),
                                $"Host: {hostFileName}; mode: {mode}; timeline:\n{FormatTimeline(timeline)}\n{combined}");
                        }

                        AssertSentinelWasNotKilled(
                            sibling,
                            hostFileName,
                            mode,
                            timeline);
                        var simulationLogPrefix = Environment.GetEnvironmentVariable(
                            "PODWIN_WATCHDOG_SIMULATION_LOG_PREFIX");
                        if (!string.IsNullOrWhiteSpace(simulationLogPrefix))
                        {
                            var hostName = Path.GetFileName(host)
                                .Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase)
                                ? "ps7"
                                : "ps51";
                            File.WriteAllText(
                                $"{simulationLogPrefix}-{hostName}-{mode.ToLowerInvariant()}.log",
                                combined + Environment.NewLine +
                                $"SIMULATION PASS host={hostName} mode={mode} " +
                                $"targetExited={child.HasExited} siblingAlive={!sibling.HasExited}" +
                                Environment.NewLine);
                        }
                    }
                    finally
                    {
                        await StopExactProcessAsync(child);
                        await StopExactProcessAsync(sibling);
                    }
                }
            }
        }
        finally
        {
            File.Delete(workerPath);
            foreach (var path in implementationPaths)
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void CloseWithDialogHarnessPinsAllDialogsPathsAndRepeatCount()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "@('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog')",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "@('WmClose', 'AltF4', 'TitleBar')",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "'ConsentDialog'",
            source, StringComparison.Ordinal);
        Assert.Contains("[ValidateRange(1, 100)]", source, StringComparison.Ordinal);
        Assert.Contains("[int] $CloseDialogRepeatCount = 1", source, StringComparison.Ordinal);
        Assert.Contains("[switch] $CloseDialogOwnedSession", source, StringComparison.Ordinal);
        Assert.Contains("[switch] $CloseDialogFast", source, StringComparison.Ordinal);
        Assert.Contains(
            "for ($run = 1; $run -le $CloseDialogRepeatCount; $run++)",
            source, StringComparison.Ordinal);
        Assert.Contains("Assert-CloseWithDialogJourney\n        return", source,
            StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-CloseWithDialogJourney {");
        Assert.Contains(
            "if ($UnknownArchitecture -and $CloseDialog -ne 'All' -and $CloseDialog -in $connectDependentDialogs)",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "if ($CloseDialog -eq 'All' -and $UnknownArchitecture) {\n        @('UserGuideDialog', 'CommandPaletteDialog')",
            journey, StringComparison.Ordinal);
        Assert.Contains("Open-CloseWithDialog $dialogKind", journey, StringComparison.Ordinal);
        Assert.Contains("Prepare-CloseWithDialogOwnedSession", journey, StringComparison.Ordinal);
        Assert.Contains("Start-Sleep -Milliseconds 10", journey, StringComparison.Ordinal);
        Assert.Contains("Request-CloseWithDialog $closePath", journey, StringComparison.Ordinal);
        Assert.Contains("owned-session close-with-dialog after Cancel", journey, StringComparison.Ordinal);
        Assert.Contains("Invoke-NamedButton 'Release and close'", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-NativeSmokeExit", journey, StringComparison.Ordinal);

        var restart = FunctionBody(source, "function Restart-CloseWithDialogProcess {");
        Assert.Contains("$startInfo.Arguments = $script:closeWithDialogArguments", restart,
            StringComparison.Ordinal);

        var ownedSetup = FunctionBody(source, "function Prepare-CloseWithDialogOwnedSession {");
        Assert.Contains("Get-ResourceValue 'SessionLaunchCreateConnectTitle'", ownedSetup,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ObserveOwnedSessionButton", ownedSetup, StringComparison.Ordinal);
        Assert.True(
            ownedSetup.IndexOf("Invoke-Button 'DisconnectButton'", StringComparison.Ordinal) is var disconnect &&
            disconnect >= 0 &&
            disconnect < ownedSetup.IndexOf("Invoke-Button 'DiscoverButton'", StringComparison.Ordinal),
            "The owned fixture must detach the consolidated owned connection before Discover.");
        Assert.Contains("Connect to UI smoke?", ownedSetup, StringComparison.Ordinal);
        Assert.Contains("Connected · UI smoke", ownedSetup, StringComparison.Ordinal);

        var openDialog = FunctionBody(source, "function Open-CloseWithDialog");
        Assert.Contains("Get-SelectionItemFromAncestor $smokeImage 'The smoke image row'", openDialog,
            StringComparison.Ordinal);
        Assert.Contains("CommandPaletteSearch", openDialog, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyChecksTheNetworkReadConsentDialogInLightAndDarkBeforeEachDecision()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");

        const string lightCheck = "Assert-DialogGeometry 'Network read consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation')";
        const string darkCheck = "Assert-DialogGeometry 'Network read consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation')";
        Assert.Contains("Assert-ConsentLayout 'Network read consent' 'PodWin'", journey, StringComparison.Ordinal);
        Assert.Contains(lightCheck, journey, StringComparison.Ordinal);
        Assert.Contains(darkCheck, journey, StringComparison.Ordinal);

        var lightSwitch = journey.IndexOf("& $showNetworks 'Light'", StringComparison.Ordinal);
        var titleWait = journey.IndexOf("'network read consent title'", StringComparison.Ordinal);
        var lightCheckAt = journey.IndexOf(lightCheck, StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", titleWait, StringComparison.Ordinal);
        var darkSwitch = journey.IndexOf("& $showNetworks 'Dark'", decline, StringComparison.Ordinal);
        var confirmTitle = journey.IndexOf("'network read consent title (confirm)'", StringComparison.Ordinal);
        var darkCheckAt = journey.IndexOf(darkCheck, StringComparison.Ordinal);
        var confirm = journey.IndexOf("Invoke-Button 'PrimaryButton'", confirmTitle, StringComparison.Ordinal);

        Assert.True(lightSwitch >= 0 && lightSwitch < titleWait, "Light appearance must be set before the consent dialog opens");
        Assert.True(titleWait < lightCheckAt && lightCheckAt < decline,
            "Light dialog check must run after its title wait and before the decline");
        Assert.True(darkSwitch > decline && darkSwitch < confirmTitle,
            "Dark appearance must be set after the decline and before the confirm dialog opens");
        Assert.True(confirmTitle < darkCheckAt && darkCheckAt < confirm,
            "Dark dialog check must run after its title wait and before the confirm");
    }

    [Fact]
    public void ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels()
    {
        var scriptPath = RepoFile("tools", "Test-Startup.ps1");
        var bytes = File.ReadAllBytes(scriptPath);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "Test-Startup.ps1 must retain its UTF-8 BOM.");
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        var preview = FunctionBody(source, "function Assert-ConsentPreviewJourney {");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        var retained = FunctionBody(source, "function Assert-RetainedStorageJourney {");

        Assert.Contains(
            "Assert-ConsentFocusedId 'CloseButton' 'initial keyboard focus on the Create consent Close button'",
            owned, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Terminate consent' -Caution", owned,
            StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in @('Light', 'Dark'))", preview, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Download update' $theme $accentButtonFills[$theme]",
            preview, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentFocusedId 'CloseButton' \"$theme download consent initial focus on Close\"",
            preview, StringComparison.Ordinal);
        Assert.Contains("Send-Chord @() ([uint16] 0x0D)", preview, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Light' $lightAccentFill",
            pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Dark' $darkAccentFill",
            pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Image pull consent'", pull, StringComparison.Ordinal);
        Assert.Contains("Assert-ConsentTone 'Retained storage consent' -Caution", retained,
            StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedSessionJourneyNetworkResultsAreBoundedToTheResultsListBeforeShown()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.DoesNotContain("Wait-ForUi { By-Name 'podwin-smoke' }", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait-ForUi { By-Name 'bridge / local' }", journey, StringComparison.Ordinal);

        var loop = journey.IndexOf("foreach ($resultName in 'podwin-smoke', 'bridge / local') {", StringComparison.Ordinal);
        Assert.True(loop >= 0, "network results must be checked in one foreach over both result names");
        var lookup = journey.IndexOf("[System.Windows.Automation.TreeWalker]::ControlViewWalker", StringComparison.Ordinal);
        Assert.True(lookup >= 0 && lookup < loop, "the results List ancestor must be located before the loop");
        Assert.Contains("[System.Windows.Automation.ControlType]::List", journey, StringComparison.Ordinal);
        Assert.True(journey.IndexOf("$list = & $networkViewport $element", loop, StringComparison.Ordinal) > loop);

        var listWindow = journey.IndexOf("Test-VisibleBounds $list $window.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var elementWindow = journey.IndexOf("Test-VisibleBounds $element $window.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var elementList = journey.IndexOf("Test-VisibleBounds $element $list.Current.BoundingRectangle", loop, StringComparison.Ordinal);
        var assertWindow = journey.IndexOf("Assert-VisibleBounds $result $window.Current.BoundingRectangle \"network result '$text'\"", loop, StringComparison.Ordinal);
        var assertList = journey.IndexOf("Assert-VisibleBounds $result $list.Current.BoundingRectangle \"network result '$text' in results list\"", loop, StringComparison.Ordinal);
        var shown = journey.IndexOf(
            "Write-Host \"PASS: endpoint-bearing owned network read used the mutation inventory path and kept Delete disabled with zero mutations; $networkTrace\"",
            loop, StringComparison.Ordinal);
        var filter = journey.IndexOf(
            "Set-UiValue 'NetworksSearch' 'podwin-smoke' 'owned network search filter'",
            assertList, StringComparison.Ordinal);
        var filterTrace = journey.IndexOf("Assert-Calls 0 $detachedNetworkTrace", filter, StringComparison.Ordinal);
        var columns = journey.IndexOf("Assert-NetworkColumnAlignment $networkList", filterTrace, StringComparison.Ordinal);
        Assert.True(listWindow > loop && elementWindow > listWindow && elementList > elementWindow, "waits must bound results to the list and window");
        Assert.True(assertWindow > elementList && assertList > assertWindow, "asserts must bound results to the window and list");
        Assert.True(filter > assertList && filterTrace > filter && columns > filterTrace,
            "filtering must preserve the runtime trace before the pinned column geometry check");
        Assert.True(shown > assertList, "the shown PASS line must follow the bounds asserts");
        Assert.Contains("$alignmentTolerance = 2 * (Get-NativeScale).Rasterization",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($delta -gt $alignmentTolerance)",
            source, StringComparison.Ordinal);
        Assert.Contains("if ($header.Current.BoundingRectangle.Bottom -gt $NetworkList.Current.BoundingRectangle.Top + 2)",
            source, StringComparison.Ordinal);
    }
}
