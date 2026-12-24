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
    public void OwnedSessionHarnessMatchesTheCreateOnlyRetainedStateContract()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        Assert.Equal(
            RetainedSessionProbeResult.None,
            fake.ProbeRetainedSession(NativeSmokeRuntime.OwnedRequest));

        var journey = FunctionBody(
            HarnessSource.ReadSource().ReplaceLineEndings("\n"),
            "function Assert-OwnedSessionJourney {");

        Assert.Contains(
            "Assert-SessionFlyoutActions -Present 'CreateOwnedSessionButton', 'DiscoverButton' " +
            "-Absent 'ReconnectOwnedSessionButton'",
            journey.ReplaceLineEndings(" ").Replace("` ", ""),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Invoke-Button 'ReconnectOwnedSessionButton'", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "owned session status before create consent", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-OwnedStatusText $status 'Waiting for your confirmation. Nothing has started.'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "SessionLaunchAwaitingConsent is covered by the flow's unit test",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$declined = Read-OwnedStatus $declinedMessage 'create declined status'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-StatusText $declined $viewport 'create declined status'",
            journey, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeSmokeHarnessPinsOwnedElementFallbackAndCapabilityBuildList()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var helper = FunctionBody(script, "function Test-PodWinOwnedElement(");
        var helperTail = helper.IndexOf("\n}\n", helper.IndexOf("return $false", StringComparison.Ordinal),
            StringComparison.Ordinal);
        var prefix = helperTail >= 0 ? helper[..helperTail] : helper;

        Assert.Contains("$processId -ne 0", helper, StringComparison.Ordinal);
        Assert.Contains("$processId -eq $process.Id", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiParentElement $ancestor", helper, StringComparison.Ordinal);
        Assert.Contains("$walk -lt 32", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiWindowProcessId $windowHandle", helper, StringComparison.Ordinal);
        Assert.Contains("Get-UiWindowProcessId $ancestorHandle", helper, StringComparison.Ordinal);
        Assert.Contains("Test-UiElementUnavailable $_.Exception", helper, StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)",
            FunctionBody(script, "function Get-UiParentElement("),
            StringComparison.Ordinal);

        var helperStart = script.IndexOf("function Test-PodWinOwnedElement(", StringComparison.Ordinal);
        var helperEnd = script.IndexOf("\nfunction Set-UiValue(", helperStart, StringComparison.Ordinal);
        Assert.True(helperStart >= 0 && helperEnd > helperStart);
        var outsideHelper = script[..helperStart] + script[helperEnd..];
        Assert.Empty(Regex.Matches(
            outsideHelper,
            @"\.Current\.ProcessId\s+-eq\s+\$process\.Id",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        Assert.Empty(Regex.Matches(
            outsideHelper,
            @"\.Current\.ProcessId\s+-ne\s+\$process\.Id",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        var listMatch = Regex.Match(
            script,
            @"\$wslc305OnlySdkHostBuilds\s+=\s+@\(([^)]*)\)",
            RegexOptions.CultureInvariant);
        Assert.True(listMatch.Success, "Harness SdkOwner build list was not found.");
        var harnessBuilds = listMatch.Groups[1].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToHashSet();
        Assert.Equal(new HashSet<int> { 26100, 26200 }, harnessBuilds);

        var actions = FunctionBody(script, "function Assert-EnvironmentActions {");
        var expectations = FunctionBody(script,
            "function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {");
        var actionsWithExpectations = actions + expectations;
        Assert.Contains("$hostBuild = [Environment]::OSVersion.Version.Build", actions,
            StringComparison.Ordinal);
        Assert.Contains("$hostArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture", actions,
            StringComparison.Ordinal);
        Assert.Contains("Get-EnvironmentCapabilityExpectations $hostBuild $hostArchitecture", actions,
            StringComparison.Ordinal);
        Assert.Contains("Image pull in the PodWin session. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Ordinary container actions. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Agent sandbox creation. Not qualified.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Needs a confirmed running owner.", actionsWithExpectations,
            StringComparison.Ordinal);
        Assert.Contains("Supported on this PC.", actionsWithExpectations,
            StringComparison.Ordinal);

        var operations = new[]
        {
            RuntimeOperation.PullImage,
            RuntimeOperation.ContainerCreateStartStopDelete,
            RuntimeOperation.CreateStartEnvironment
        };
        var expectedBuilds = harnessBuilds;
        var actualBuilds = new HashSet<int>();
        foreach (var build in new[] { 26100, 26200, 26300 })
        {
            var context = new RuntimeCapabilityContext(
                "3.0.4", "3.0.4", WslcSdk.PackageVersion, build,
                RuntimeArchitecture.X64, RuntimeChannel.Direct);
            if (operations.Any(operation => !RuntimeCapabilities.Evaluate(context, operation).IsAvailable))
                actualBuilds.Add(build);
        }
        Assert.Equal(expectedBuilds, actualBuilds);
    }

    [Fact]
    public async Task NativeSmokeOwnedElementHelperExecutesPidHandleAndAncestorCases()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $script:parentCalls = 0
            $script:windowCalls = 0
            $root = [pscustomobject]@{}
            $root | Add-Member -Force -MemberType ScriptMethod -Name Equals -Value {
                param($Other)
                [object]::ReferenceEquals($this, $Other)
            }
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) {
                $script:parentCalls++
                if ($Element.ThrowParent) { throw [System.InvalidOperationException]::new('parent failed') }
                $Element.Parent
            }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                $script:windowCalls++
                if ($WindowHandle -eq 300) { throw [System.ComponentModel.Win32Exception]::new('handle failed') }
                if ($WindowHandle -eq 100) { return 42 }
                if ($WindowHandle -eq 200) { return 7 }
                0
            }
            function New-FakeElement([int] $ProcessId, [long] $WindowHandle = 0, $Parent = $null) {
                $element = [pscustomobject]@{
                    Current = [pscustomobject]@{
                        ProcessId = $ProcessId
                        NativeWindowHandle = $WindowHandle
                    }
                    Parent = $Parent
                    ThrowParent = $false
                }
                $element | Add-Member -Force -MemberType ScriptMethod -Name Equals -Value {
                    param($Other)
                    [object]::ReferenceEquals($this, $Other)
                }
                $element
            }

            $ownPid = Test-PodWinOwnedElement (New-FakeElement 42)
            $ownPidWalks = $script:parentCalls
            $foreignPid = Test-PodWinOwnedElement (New-FakeElement 7)
            $foreignPidWalks = $script:parentCalls
            $ownHandle = Test-PodWinOwnedElement (New-FakeElement 0 100)
            $foreignHandle = Test-PodWinOwnedElement (New-FakeElement 0 200)
            $ownAncestorHandle = New-FakeElement 0 100
            $foreignAncestorHandle = New-FakeElement 0 200
            $ownAncestorWindow = Test-PodWinOwnedElement (New-FakeElement 0 0 $ownAncestorHandle)
            $foreignAncestorWindow = Test-PodWinOwnedElement (New-FakeElement 0 0 $foreignAncestorHandle)
            $ancestor = New-FakeElement 42
            $ownAncestor = Test-PodWinOwnedElement (New-FakeElement 0 0 $ancestor)
            $rootOnly = Test-PodWinOwnedElement (New-FakeElement 0 0 $root)
            $throwingHandle = Test-PodWinOwnedElement (New-FakeElement 0 300)
            $throwingChild = New-FakeElement 0 0
            $throwingChild.ThrowParent = $true
            $throwingAncestor = Test-PodWinOwnedElement $throwingChild
            $noCurrent = [pscustomobject]@{ Current = $null }
            [pscustomobject]@{
                OwnPid = $ownPid
                OwnPidWalks = $ownPidWalks
                ForeignPid = $foreignPid
                ForeignPidWalks = $foreignPidWalks
                OwnHandle = $ownHandle
                ForeignHandle = $foreignHandle
                OwnAncestorWindow = $ownAncestorWindow
                ForeignAncestorWindow = $foreignAncestorWindow
                OwnAncestor = $ownAncestor
                RootOnly = $rootOnly
                ThrowingHandle = $throwingHandle
                ThrowingAncestor = $throwingAncestor
                NullElement = Test-PodWinOwnedElement $null
                NullCurrent = Test-PodWinOwnedElement $noCurrent
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0,
            $"Owned-element behavior probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("OwnPid").GetBoolean());
        Assert.Equal(0, document.RootElement.GetProperty("OwnPidWalks").GetInt32());
        Assert.False(document.RootElement.GetProperty("ForeignPid").GetBoolean());
        Assert.Equal(0, document.RootElement.GetProperty("ForeignPidWalks").GetInt32());
        Assert.True(document.RootElement.GetProperty("OwnHandle").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ForeignHandle").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OwnAncestorWindow").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ForeignAncestorWindow").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OwnAncestor").GetBoolean());
        Assert.False(document.RootElement.GetProperty("RootOnly").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ThrowingHandle").GetBoolean());
        Assert.False(document.RootElement.GetProperty("ThrowingAncestor").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullElement").GetBoolean());
        Assert.False(document.RootElement.GetProperty("NullCurrent").GetBoolean());
    }

    [Fact]
    public async Task NativeSmokeOwnedElementHelperPropagatesPipelineStoppedAndReportsFailures()
    {
        var helper = FunctionBody(
            HarnessSource.ReadSource().ReplaceLineEndings("\n"),
            "function Test-PodWinOwnedElement(");
        Assert.Equal(2, Regex.Count(
            helper,
            @"catch \[System\.Management\.Automation\.PipelineStoppedException\] \{ throw \}",
            RegexOptions.CultureInvariant));

        var stopRun = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $root = [pscustomobject]@{}
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) { $null }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                throw [System.Management.Automation.PipelineStoppedException]::new()
            }
            $element = [pscustomobject]@{
                Current = [pscustomobject]@{ ProcessId = 0; NativeWindowHandle = 300 }
            }
            $propagated = $false
            try {
                $null = Test-PodWinOwnedElement $element
            }
            catch [System.Management.Automation.PipelineStoppedException] {
                $propagated = $true
            }
            @{ Propagated = $propagated } | ConvertTo-Json -Compress
            """);

        Assert.NotEqual(0, stopRun.ExitCode);
        Assert.Empty(stopRun.Output);

        var failureRun = await RunExtractedHarnessFunctionsAsync(
            ["Get-UiWindowProcessId", "Get-UiRootElement", "Get-UiParentElement",
                "Write-UiOwnershipLookupFailure",
                "Test-UiElementUnavailable", "Test-PodWinOwnedElement"],
            """
            $process = [pscustomobject]@{ Id = 42 }
            $root = [pscustomobject]@{}
            function Get-UiRootElement { $root }
            function Get-UiParentElement($Element) { $null }
            function Get-UiWindowProcessId([long] $WindowHandle) {
                throw [System.InvalidOperationException]::new(
                    'private lookup detail',
                    [System.ArgumentException]::new('inner private detail'))
            }
            $element = [pscustomobject]@{
                Current = [pscustomobject]@{ ProcessId = 0; NativeWindowHandle = 300 }
            }
            @{ Owned = Test-PodWinOwnedElement $element } | ConvertTo-Json -Compress
            """);

        Assert.True(failureRun.ExitCode == 0,
            $"Failure-reporting probe failed: {failureRun.Output}\n{failureRun.Error}");
        using var failureDocument = JsonDocument.Parse(failureRun.Output.Trim());
        Assert.False(failureDocument.RootElement.GetProperty("Owned").GetBoolean());
        var diagnostic = failureRun.Error.ReplaceLineEndings("\n").TrimEnd('\n');
        Assert.Equal(
            "OwnershipLookupFailed; Stage=ancestor; Type=System.InvalidOperationException; " +
            "InnerType=System.ArgumentException; HResult=0x80131509",
            diagnostic);
        Assert.DoesNotContain("private lookup detail", diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("inner private detail", diagnostic, StringComparison.Ordinal);
        Assert.Single(diagnostic.Split('\n'));
    }

    [Fact]
    public async Task NativeSmokeCapabilityRowsExecuteQualifiedSelectionByHostBuild()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var expectationFunction = FunctionBody(script,
            "function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {");
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable"],
            $$"""
            $wslc305OnlySdkHostBuilds = @(26100, 26200)
            {{expectationFunction}}
            $rowsByBuild = [ordered]@{}
            foreach ($Build in @(26100, 26200, 26300)) {
                foreach ($Architecture in @(
                    [System.Runtime.InteropServices.Architecture]::X64,
                    [System.Runtime.InteropServices.Architecture]::Arm64)) {
                    $capabilityExpectations = Get-EnvironmentCapabilityExpectations $Build $Architecture
                    $rowsByBuild["$Build/$Architecture"] = @($capabilityExpectations |
                        ForEach-Object { "$($_[0])=$($_[1])" })
                }
            }
            $rowsByBuild | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0,
            $"Capability-row behavior probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var notQualified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnvironmentCapability_OwnedImagePull"] = "Image pull in the PodWin session. Not qualified.",
            ["EnvironmentCapability_OrdinaryContainerActions"] = "Ordinary container actions. Not qualified.",
            ["EnvironmentCapability_AgentSandboxCreation"] = "Agent sandbox creation. Not qualified."
        };
        var qualified = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EnvironmentCapability_OwnedImagePull"] =
                "Image pull in the PodWin session. Needs a confirmed running owner.",
            ["EnvironmentCapability_OrdinaryContainerActions"] =
                "Ordinary container actions. Supported on this PC.",
            ["EnvironmentCapability_AgentSandboxCreation"] =
                "Agent sandbox creation. Supported on this PC."
        };
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26100/X64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26200/X64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26300/X64"), qualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26100/Arm64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26200/Arm64"), notQualified);
        AssertExpectedCapabilityRows(document.RootElement.GetProperty("26300/Arm64"), qualified);
        foreach (var key in new[] { "26100/Arm64", "26300/Arm64" })
            AssertExpectedCapabilityRows(document.RootElement.GetProperty(key), new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["EnvironmentCapability_DiscoveryInventory"] = "Discovery and inventory. Supported on this PC.",
                ["EnvironmentCapability_Logs"] = "Container logs. Supported on this PC."
            });
    }

    private static void AssertExpectedCapabilityRows(
        JsonElement rows, Dictionary<string, string> expected)
    {
        var actual = rows.EnumerateArray()
            .Select(row => row.GetString()!)
            .Select(row => row.Split('=', 2))
            .Where(parts => expected.ContainsKey(parts[0]))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
        Assert.Equal(expected.OrderBy(item => item.Key), actual.OrderBy(item => item.Key));
    }

    [Fact]
    public void NativeSmokeFailureDiagnosticPinsInnermostExceptionTypeWithoutMessage()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var innermostStart = script.IndexOf("$innermostException = $failure.Exception",
            StringComparison.Ordinal);
        Assert.True(innermostStart >= 0, "Innermost smoke exception traversal was not found.");
        var diagnosticEnd = script.IndexOf("    exit 1", innermostStart, StringComparison.Ordinal);
        Assert.True(diagnosticEnd > innermostStart);
        var smokeDiagnostic = script[innermostStart..diagnosticEnd];
        Assert.Contains("while ($innermostException.InnerException)", smokeDiagnostic,
            StringComparison.Ordinal);
        Assert.Contains("InnerType=$($innermostException.GetType().FullName)", smokeDiagnostic,
            StringComparison.Ordinal);
        Assert.DoesNotContain(".Message", smokeDiagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void SecondInstanceHarnessUsesTheFixedKeyOnlyAfterCompiledPreflight()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.SingleInstanceArgument}'";
        Assert.Contains("if ($SecondInstance) { " + argument + " }", source, StringComparison.Ordinal);
        Assert.Equal(1, source.Split(argument).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
        Assert.Contains("if ($SecondInstance) {\n        $phase = 'second launch redirection'\n" +
            "        Assert-SecondInstance\n        return\n    }", source, StringComparison.Ordinal);

        var functionStart = source.IndexOf("function Assert-SecondInstance {", StringComparison.Ordinal);
        Assert.True(functionStart >= 0);
        var functionEnd = source.IndexOf("\nfunction ", functionStart + 1, StringComparison.Ordinal);
        Assert.True(functionEnd > functionStart);
        var body = source[functionStart..functionEnd];

        // The secondary PID is polled for visible top-level windows until it exits cleanly.
        Assert.Contains("Initialize-WindowOwnershipProbe", body, StringComparison.Ordinal);
        var visibility = FunctionBody(source, "function Initialize-WindowOwnershipProbe {");
        Assert.Contains("EnumWindows", visibility, StringComparison.Ordinal);
        Assert.Contains("GetWindowThreadProcessId", visibility, StringComparison.Ordinal);
        Assert.Contains("IsWindowVisible", visibility, StringComparison.Ordinal);
        Assert.Contains("GetWindowRect", visibility, StringComparison.Ordinal);
        Assert.Contains("bounds.Right > bounds.Left && bounds.Bottom > bounds.Top", visibility,
            StringComparison.Ordinal);
        var firstVisibleCheck = body.IndexOf(
            "Assert-NoVisibleTopLevelWindow $secondPid", StringComparison.Ordinal);
        var waitForExit = body.IndexOf(
            "if ($script:secondProcess.WaitForExit(50)) {", StringComparison.Ordinal);
        var exitCodeGate = body.IndexOf(
            "if ($secondExitCode -ne 0) { throw 'The second PodWin launch did not exit with code zero.' }", StringComparison.Ordinal);
        var restored = body.IndexOf(
            "$null = Wait-ForUi { $pattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Minimized } " +
            "'the existing window restored by the second launch'", StringComparison.Ordinal);
        var readiness = body.IndexOf("$null = Wait-ForInitialShellReadiness", restored, StringComparison.Ordinal);
        var foreground = body.IndexOf(
            "if (-not $foregroundIsPrimary) {", readiness, StringComparison.Ordinal);
        var capture = body.IndexOf(
            "Save-DetailsScreenshot 'second-launch-exit'", foreground, StringComparison.Ordinal);
        Assert.True(firstVisibleCheck >= 0 && waitForExit > firstVisibleCheck &&
            exitCodeGate > waitForExit && restored > exitCodeGate && readiness > restored &&
            foreground > readiness && capture > foreground);
        Assert.Contains("throw 'The second PodWin launch did not exit with code zero.'\n    }", body, StringComparison.Ordinal);
        Assert.Contains("$pattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)", body,
            StringComparison.Ordinal);
        Assert.Contains("$instances.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundDeclinedSecondInstance;", body,
            StringComparison.Ordinal);
        Assert.Matches(
            @"\(\s*""ForegroundDeclinedSecondInstance;\s*Expected=\$\(\$process\.MainWindowHandle\);\s*" +
            @"Foreground=\$foreground;\s*""\s*\+\s*\r?\n\s*\$foregroundDiagnostics\)",
            body);
        Assert.Contains("DescribeForeground($foreground)", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundPid=", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundProcess=", body, StringComparison.Ordinal);
        Assert.Contains("ForegroundClass=", body, StringComparison.Ordinal);
        Assert.Contains(
            "'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'",
            body, StringComparison.Ordinal);
        Assert.Contains("throw 'The second launch did not make the existing PodWin window foreground.'", body,
            StringComparison.Ordinal);
        Assert.DoesNotContain("SecondInstanceForegroundUnavailable;", body, StringComparison.Ordinal);
        Assert.Contains("$script:secondProcess.Kill()", source, StringComparison.Ordinal);

        var initialReadiness = source.IndexOf("$phase = 'initial shell readiness'", StringComparison.Ordinal);
        var initialWait = source.IndexOf(
            "$null = Wait-ForInitialShellReadiness", initialReadiness, StringComparison.Ordinal);
        var initialCapture = source.IndexOf(
            "Save-DetailsScreenshot '001-environment'", initialWait, StringComparison.Ordinal);
        var environment = source.IndexOf("$phase = 'environment'", initialCapture, StringComparison.Ordinal);
        Assert.True(initialReadiness >= 0 && initialWait > initialReadiness &&
            initialCapture > initialWait && environment > initialCapture);
        var readinessBody = FunctionBody(source, "function Wait-ForInitialShellReadiness {");
        Assert.Contains("Get-InitialShellSnapshot", readinessBody, StringComparison.Ordinal);
        Assert.Contains("TotalMilliseconds -ge 500", readinessBody, StringComparison.Ordinal);
        Assert.Contains("PageTitle bounds, window bounds, and Frame status", readinessBody,
            StringComparison.Ordinal);
        Assert.Contains("Frame=$($ready.FrameWidth)x$($ready.FrameHeight)", readinessBody,
            StringComparison.Ordinal);
        var snapshot = FunctionBody(source, "function Get-InitialShellSnapshot {");
        Assert.Contains("By-Id 'PageTitle'", snapshot, StringComparison.Ordinal);
        Assert.Contains("$window.Current.BoundingRectangle", snapshot, StringComparison.Ordinal);
        Assert.Contains("Frame=(?<Width>", snapshot, StringComparison.Ordinal);
        Assert.Contains("$frameWidth -le 0 -or $frameHeight -le 0", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Id 'PageContent'", snapshot, StringComparison.Ordinal);

        var activation = SourceTree.Read(@"src\PodWin.App\WindowActivation.cs").ReplaceLineEndings("\n");
        var readyStart = activation.IndexOf("internal bool MarkReady()", StringComparison.Ordinal);
        var readyEnd = activation.IndexOf("internal void Close()", readyStart, StringComparison.Ordinal);
        Assert.True(readyStart >= 0 && readyEnd > readyStart, "WindowActivation.MarkReady() was not found.");
        var markReady = activation[readyStart..readyEnd];
        Assert.Contains("activate!();", markReady, StringComparison.Ordinal);
        Assert.DoesNotContain("Queue();", markReady, StringComparison.Ordinal);

        var app = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "StartupSources", "App.xaml.cs")).ReplaceLineEndings("\n");
        var restore = app.IndexOf("await primaryWindow.RestorePlacementAsync();", StringComparison.Ordinal);
        var ready = app.IndexOf("activation.MarkReady();", restore, StringComparison.Ordinal);
        Assert.True(restore >= 0 && ready > restore);
    }

    [Theory]
    [InlineData("OwnedSession")]
    [InlineData("SessionSwitch")]
    [InlineData("OwnedStartFailure")]
    [InlineData("LateTermination")]
    [InlineData("ConsentPreview")]
    [InlineData("UpdateRestart")]
    [InlineData("UpdateRestartFailure")]
    public void OwnedSessionHarnessUsesTheFixtureArgumentOnlyAfterCompiledPreflight(string switchName)
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var constant = switchName switch
        {
            "OwnedSession" => NativeSmokeRuntime.OwnedSessionArgument,
            "SessionSwitch" => NativeSmokeRuntime.SessionSwitchArgument,
            "OwnedStartFailure" => NativeSmokeRuntime.OwnedStartFailureArgument,
            "LateTermination" => NativeSmokeRuntime.LateTerminationArgument,
            "ConsentPreview" => NativeSmokeRuntime.ConsentPreviewArgument,
            "UpdateRestart" => NativeSmokeRuntime.UpdateRestartArgument,
            "UpdateRestartFailure" => NativeSmokeRuntime.UpdateRestartFailureArgument,
            _ => throw new ArgumentOutOfRangeException(nameof(switchName)),
        };
        var preservesEarlierArguments = switchName is
            "ConsentPreview" or "UpdateRestart" or "UpdateRestartFailure";
        var argument = preservesEarlierArguments
            ? $"$startInfo.Arguments = ($startInfo.Arguments + ' {constant}').Trim()"
            : $"$startInfo.Arguments = '{constant}'";
        Assert.Contains($"if (${switchName})", source, StringComparison.Ordinal);
        Assert.Contains(argument, source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);
    }

    [Fact]
    public void LateTerminationHarnessRequiresTheClosedWarningAndStoppedProjection()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-LateTermination {");
        var backgroundStart = body.IndexOf("$lateStopped = Wait-ForUi {", StringComparison.Ordinal);
        var explicitStart = body.IndexOf(
            "Open-SessionFlyout\n    Invoke-Button 'ObserveOwnedSessionButton'",
            StringComparison.Ordinal);
        Assert.True(backgroundStart >= 0 && explicitStart > backgroundStart);
        var backgroundPhase = body[backgroundStart..explicitStart];
        var explicitPhase = body[explicitStart..];

        Assert.Contains("$noticeClosed -and", backgroundPhase, StringComparison.Ordinal);
        Assert.Contains("-not (Test-ShellNotice $noticeTitle $unknownText)", backgroundPhase,
            StringComparison.Ordinal);
        Assert.Contains("-not (Test-ShellNotice $noticeTitle $stoppedText)", backgroundPhase,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$observedLateTerminationText", backgroundPhase,
            StringComparison.Ordinal);

        Assert.Contains("$runningText = Get-ResourceValue 'OwnedSessionStateRunning'",
            body, StringComparison.Ordinal);
        Assert.Contains("$stoppedText = Get-ResourceValue 'OwnedSessionStateStopped'",
            body, StringComparison.Ordinal);
        Assert.Contains("$observedLateTerminationText = $stoppedText",
            body, StringComparison.Ordinal);
        Assert.Contains("$noticeOpen -and", explicitPhase, StringComparison.Ordinal);
        Assert.Contains(
            "(Test-ShellNotice $noticeTitle $observedLateTerminationText)",
            explicitPhase, StringComparison.Ordinal);
        Assert.DoesNotContain("$noticeClosed -and", explicitPhase, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "-not (Test-ShellNotice $noticeTitle $stoppedText)",
            explicitPhase, StringComparison.Ordinal);
        Assert.DoesNotContain("'Running'", explicitPhase, StringComparison.Ordinal);
        Assert.DoesNotContain("'Stopped'", explicitPhase, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $terminateTrace", explicitPhase,
            StringComparison.Ordinal);
        Assert.Contains(
            "$unknownPhaseDeadline = [DateTime]::UtcNow.AddSeconds(20)",
            body, StringComparison.Ordinal);
        Assert.Equal(7,
            body.Split("Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline").Length - 1);
        Assert.Contains(
            "$status -and $status.Current.Name -ceq $stoppedGuidance -and",
            body, StringComparison.Ordinal);
        Assert.Contains("-not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-SessionStatusName $stoppedStatus", body, StringComparison.Ordinal);
        Assert.Contains(
            "$unknownStatus = (Get-ResourceValue 'SessionStatusConnectedUnknown') -f 'PodWin session'",
            body, StringComparison.Ordinal);
        Assert.Contains("$stoppedBadge = Get-ResourceValue 'SessionStatusStoppedStale'",
            body, StringComparison.Ordinal);
        Assert.Contains("$stoppedBadgeName = (Get-ResourceValue 'SessionCapabilityBadgeName') -f $stoppedBadge, (Get-ResourceValue 'SessionCapabilityOwned')",
            body, StringComparison.Ordinal);
        Assert.Contains("$element -and $element.Current.Name -ceq $stoppedBadgeName", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "LateTerminationStoppedFailed; NoticeOpen=$noticeOpen; NoticeSeverity=$noticeSeverity; " +
            "Status=$statusStopped; TerminateVisible=$terminateVisible; Recovery=$recoveryPresent",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $terminateTrace", body, StringComparison.Ordinal);
        Assert.Contains("Close-SessionFlyout", body, StringComparison.Ordinal);
        Assert.Contains("Find-RowByText $staleList $longStaleName", body, StringComparison.Ordinal);
        Assert.Equal(2, body.Split("*last-known snapshot; stale*").Length - 1);
        Assert.Contains("$inspectorName.Current.Name -cne $longStaleName", body, StringComparison.Ordinal);
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' 'Containers after late owned-session termination'",
            body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ContainersStaleSnapshotWarning'", body, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'containers-stale-banner'", body,
            StringComparison.Ordinal);
        Assert.Contains("SetScrollPercent", body, StringComparison.Ordinal);
        Assert.Contains(
            "Select-Navigation 'NavigateContainers' \"stale Containers in $theme\"",
            body, StringComparison.Ordinal);
        Assert.Contains("containers-stale-selected-$($theme.ToLowerInvariant())", body,
            StringComparison.Ordinal);
        Assert.Contains("containers-stale-recycled-$($theme.ToLowerInvariant())", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "'Container states may no longer be active.'",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultHarnessPinsTheOnPageRefreshFailureInfoBarName()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var failedRefresh = source.IndexOf(
            "$phase = 'failed refresh retains stale inventory'", StringComparison.Ordinal);
        var retainedRows = source.IndexOf(
            "Write-Host 'PASS: failed refresh is visible, retains stale rows, and disables logs.'",
            failedRefresh, StringComparison.Ordinal);

        Assert.True(failedRefresh >= 0);
        Assert.True(retainedRows > failedRefresh);
        var body = source[failedRefresh..retainedRows];
        Assert.Contains(
            "$title -and $title.Current.Name -eq 'Containers'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "-not [string]::IsNullOrWhiteSpace($warning.Current.Name)",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "$warning.Current.Name.StartsWith(\n                'Last refresh failed'",
            body, StringComparison.Ordinal);
    }

    [Fact]
    public void StoppedConnectedOwnerMarksTheContainerSnapshotStaleWithoutReading()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var method = Regex.Match(source,
            @"(?ms)^    private void ReportSessionFlow\(SessionLaunchFlowState state\).*?^    \}");

        Assert.True(method.Success);
        Assert.Contains("state == SessionLaunchFlowState.Stopped", method.Value,
            StringComparison.Ordinal);
        Assert.Contains("connectedSession is { } session", method.Value,
            StringComparison.Ordinal);
        Assert.Contains("session == sessionFlow.Target", method.Value,
            StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.Containers.MarkSessionStopped(DateTimeOffset.Now);",
            method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Read", method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Refresh", method.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearConnection", method.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void LateTerminationFixturePinsPopulatedScrollableStaleRows()
    {
        var source = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            """ownedScenarioMode == NativeSmokeOwnedScenario.LateTermination""",
            source, StringComparison.Ordinal);
        Assert.Contains(
            """-with-a-deliberately-long-name-for-stale-inspector-wrapping""",
            source, StringComparison.Ordinal);
        Assert.Contains("? lateTerminationContainers", source, StringComparison.Ordinal);
    }

    [Fact]
    public void LargeInventoryHarnessPinsReachableMultiSelection()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var body = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains(".AddToSelection()", body, StringComparison.Ordinal);
        Assert.Contains(
            "if ($selectionCount.Current.Name -cne '2 selected') {",
            body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'ContainerSelectionCount'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedCheckStateConsentWaitsWithoutTheSessionFlyout()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        Assert.Equal(2, source.Split(
            "Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'",
            StringSplitOptions.None).Length - 1);
        Assert.Contains("Invoke-Button 'ObserveOwnedSessionButton'", source,
            StringComparison.Ordinal);
    }
}
