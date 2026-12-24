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
    public void KeyboardInfoFlyoutsKeepFocusReachabilityAndDispatchContractsInTheHarness()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var helper = FunctionBody(source, "function Assert-InfoFlyoutKeyboard(");
        Assert.Contains("Current.IsKeyboardFocusable", helper, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", helper, StringComparison.Ordinal);
        Assert.Contains("Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout'", helper, StringComparison.Ordinal);
        Assert.Contains("(Test-ElementWithin $focused $presenter)", helper, StringComparison.Ordinal);
        Assert.Contains("foreach ($expectedText in $ExpectedTexts)", helper, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.ScrollPattern]::Pattern, [ref] $horizontalScroll",
            helper, StringComparison.Ordinal);
        Assert.Contains("$horizontalScroll.Current.HorizontallyScrollable", helper, StringComparison.Ordinal);
        Assert.Contains("$horizontalScroll.Current.HorizontalViewSize", helper, StringComparison.Ordinal);
        Assert.Contains("AutomationIdProperty, 'HorizontalScrollBar'", helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontallyScrollable=",
            helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontalScrollBar=True",
            helper, StringComparison.Ordinal);
        Assert.DoesNotContain("HorizontallyScrollable=True; HorizontalViewSize=0", helper, StringComparison.Ordinal);
        Assert.Contains("$flyoutTextElements = @($presenter.FindAll(", helper, StringComparison.Ordinal);
        Assert.Contains("(Test-RectInside $textBounds $flyoutBounds)", helper, StringComparison.Ordinal);
        Assert.Contains("if ([string]::IsNullOrWhiteSpace($textIdentity)) { $textIdentity = $textIndex.ToString() }",
            helper, StringComparison.Ordinal);
        Assert.Contains("InfoFlyoutTextClippedFailed; Flyout=$OpenerId; Text=$textIdentity; TextBounds=$textBounds; " +
            "FlyoutBounds=$flyoutBounds", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("$flyoutText.Current.Name", helper, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)", helper, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $OpenerId", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", helper, StringComparison.Ordinal);

        var network = FunctionBody(source, "function Assert-OwnedNetworkEndpoints(");
        Assert.Contains("$endpointId = 'NetworkEndpoints_0123456789ab'", network, StringComparison.Ordinal);
        Assert.Contains("$copyId = 'NetworkCopyId_0123456789ab'", network, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $endpoint $NetworkList.Current.BoundingRectangle", network,
            StringComparison.Ordinal);
        var rowFocus = network.IndexOf("$row.SetFocus()", StringComparison.Ordinal);
        var endpointTab = network.IndexOf("Assert-FocusedId $endpointId", rowFocus, StringComparison.Ordinal);
        var copyTab = network.IndexOf("Assert-FocusedId $copyId", endpointTab, StringComparison.Ordinal);
        var flyout = network.IndexOf("Assert-InfoFlyoutKeyboard $endpointId", copyTab, StringComparison.Ordinal);
        var trace = network.IndexOf("Assert-Calls 0 $Trace", flyout, StringComparison.Ordinal);
        Assert.True(rowFocus >= 0 && endpointTab > rowFocus && copyTab > endpointTab && flyout > copyTab && trace > flyout,
            "network endpoint keyboard order must be row, endpoints, Copy ID, flyout, unchanged trace");
        Assert.Contains("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowToEndpoints", network,
            StringComparison.Ordinal);
        Assert.Contains("NetworkEndpointsTabFailed; Theme=$Theme; Step=EndpointsToCopy", network,
            StringComparison.Ordinal);
        Assert.Contains("'2 endpoints on network podwin-smoke'", network, StringComparison.Ordinal);
        Assert.Contains(".Length -ne 12", network, StringComparison.Ordinal);
        Assert.Contains("Current.Name.Contains($resolvableId)", network, StringComparison.Ordinal);
        Assert.Contains("EndpointClipboard=(?<Id>[0-9a-f]{64})", network, StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $resolvableViewId", network, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)", network,
            StringComparison.Ordinal);
        Assert.Contains("Assert-FocusedId $resolvableCopyId \"$Theme endpoint Copy ID after Shift+Tab from View in Containers\"",
            network, StringComparison.Ordinal);
        Assert.Contains("Shift+Tab reverses from View in Containers to Copy ID", network,
            StringComparison.Ordinal);
        Assert.Contains("Tab from the last endpoint control left the endpoint repeater", network,
            StringComparison.Ordinal);
        Assert.Contains("$focused.Current.AutomationId -eq 'PodWinInfoFlyout'", network,
            StringComparison.Ordinal);
        Assert.Contains("$missingView.Current.IsEnabled", network, StringComparison.Ordinal);
        Assert.Contains("$missingView.SetFocus()", network, StringComparison.Ordinal);
        Assert.Contains("$missingInvoke.Invoke()", network, StringComparison.Ordinal);
        Assert.Contains("$filterValue -cne $resolvableId", network, StringComparison.Ordinal);
        Assert.Contains("-not $selection.Current.IsSelected", network, StringComparison.Ordinal);
        Assert.Contains("PASS: $Theme endpoint View in Containers filtered", network,
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $Trace", network, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", network, StringComparison.Ordinal);

        var ownedJourney = FunctionBody(source, "function Assert-OwnedSessionJourney {");
        Assert.Contains("$button.Current.Name -ceq 'Refresh networks of the PodWin session'",
            ownedJourney, StringComparison.Ordinal);
        Assert.Contains("^Snapshot · 2 of 2 networks · ", ownedJourney, StringComparison.Ordinal);
        Assert.Contains("^Snapshot · 0 of 2 networks · ", ownedJourney, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $detachedNetworkTrace", ownedJourney,
            StringComparison.Ordinal);
        var confirmedNetwork = ownedJourney.IndexOf("$networkList = & $networkViewport $networkResults[0]",
            StringComparison.Ordinal);
        var themeLoop = ownedJourney.IndexOf("foreach ($endpointTheme in 'Light', 'Dark')", confirmedNetwork,
            StringComparison.Ordinal);
        var containerInventoryBinding = ownedJourney.IndexOf("Containers navigation before $endpointTheme endpoint inventory binding",
            themeLoop, StringComparison.Ordinal);
        var endpointAssertion = ownedJourney.IndexOf("Assert-OwnedNetworkEndpoints $revisitedList $endpointTheme $networkTrace",
            containerInventoryBinding, StringComparison.Ordinal);
        var endpointGuard = ownedJourney.IndexOf("endpoint-bearing network delete disabled", endpointAssertion,
            StringComparison.Ordinal);
        var deleteDialog = ownedJourney.IndexOf("Visible-Name 'Delete network podwin-empty?'", endpointGuard,
            StringComparison.Ordinal);
        var cancel = ownedJourney.IndexOf("Invoke-Button 'CloseButton'", deleteDialog, StringComparison.Ordinal);
        var noMutation = ownedJourney.IndexOf("Assert-Calls 0 $networkTrace", cancel, StringComparison.Ordinal);
        var terminate = ownedJourney.IndexOf("Invoke-Button 'TerminateOwnedSessionButton'", noMutation,
            StringComparison.Ordinal);
        Assert.True(confirmedNetwork >= 0 && themeLoop > confirmedNetwork && containerInventoryBinding > themeLoop
            && endpointAssertion > containerInventoryBinding && endpointGuard > endpointAssertion
            && deleteDialog > endpointGuard && cancel > deleteDialog && noMutation > cancel && terminate > noMutation,
            "the connected inventory must bind before endpoint assertions and the Delete-confirmation proof");
        Assert.Contains("Save-DetailsScreenshot 'network-delete-confirm-dark'", ownedJourney,
            StringComparison.Ordinal);
        Assert.Contains("ConsentFieldValue1')) -cne 'cccccccccccc'", ownedJourney,
            StringComparison.Ordinal);

        var usage = FunctionBody(source, "function Assert-ImagesUsageInfo(");
        Assert.Contains("Assert-InfoFlyoutKeyboard 'ImagesUsageInfo' 'About image usage counts'", usage,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ImagesUsageNote'", usage, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls $Calls $Trace", usage, StringComparison.Ordinal);
        var usageCall = source.IndexOf("Assert-ImagesUsageInfo $hoverTheme 2 $connectedTrace", StringComparison.Ordinal);
        var hoverMove = source.IndexOf("Set-PointerPosition $centerX $centerY", usageCall, StringComparison.Ordinal);
        Assert.True(usageCall >= 0 && hoverMove > usageCall,
            "Images usage info must pass in each theme before the pointer tooltip check");
    }

    [Fact]
    public async Task EndpointActionOrderUsesPhysicalDirectionEdges()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-EndpointActionOrder"],
            """
            function Bounds($Left, $Right) {
                [pscustomobject]@{ Left = $Left; Right = $Right }
            }

            $ltrValid = Test-EndpointActionOrder (Bounds 100 150) (Bounds 200 250) (Bounds 300 350) $false
            $ltrInvalid = Test-EndpointActionOrder (Bounds 300 350) (Bounds 200 250) (Bounds 100 150) $false
            $rtlDescendingLeft = Test-EndpointActionOrder (Bounds 300 900) (Bounds 200 700) (Bounds 100 500) $true
            $rtlAscendingLeft = Test-EndpointActionOrder (Bounds 100 900) (Bounds 200 700) (Bounds 300 500) $true
            $rtlInvalid = Test-EndpointActionOrder (Bounds 100 500) (Bounds 200 700) (Bounds 300 900) $true
            [pscustomobject]@{
                LtrValid = $ltrValid
                LtrInvalid = $ltrInvalid
                RtlDescendingLeft = $rtlDescendingLeft
                RtlAscendingLeft = $rtlAscendingLeft
                RtlInvalid = $rtlInvalid
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Endpoint order probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(
            run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());
        var result = document.RootElement;
        Assert.True(result.GetProperty("LtrValid").GetBoolean());
        Assert.False(result.GetProperty("LtrInvalid").GetBoolean());
        Assert.True(result.GetProperty("RtlDescendingLeft").GetBoolean());
        Assert.True(result.GetProperty("RtlAscendingLeft").GetBoolean());
        Assert.False(result.GetProperty("RtlInvalid").GetBoolean());
    }

    [Fact]
    public async Task OwnedNetworkFixturePinsOneResolvableAndOneMissingEndpoint()
    {
        var fake = new NativeSmokeRuntime(ownedScenario: NativeSmokeOwnedScenario.Succeed);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        var flow = new SessionLaunchFlowViewModel(
            new OwnedSessionLaunchFlowActions(service, new SessionLaunchCoordinator(service)),
            LocalizationTests.English, PodWinChannelCapabilities.Direct);
        Assert.Equal(SessionLaunchFlowState.ReadyForObservation,
            await flow.CreateAsync(NativeSmokeRuntime.OwnedRequest,
                (_, _) => Task.FromResult(true), default));
        Assert.Equal(SessionLaunchFlowState.Running,
            await flow.ObserveAsync((_, _) => Task.FromResult(true), default));

        var containersResult = await fake.RunAsync(
            ["--session", "PodWin", "container", "list", "--all", "--no-trunc", "--format", "json"],
            default);
        var containers = WslcJson.ParseContainers(containersResult.StandardOutput);
        var networkResult = await fake.RunAsync(
            ["--session", "PodWin", "network", "inspect", "--format", "json",
                NativeSmokeRuntime.OwnedNetworkId], default);
        var network = WslcJson.ParseNetworkInspect(networkResult.StandardOutput);
        var deletableNetworkResult = await fake.RunAsync(
            ["--session", "PodWin", "network", "inspect", "--format", "json",
                NativeSmokeRuntime.OwnedDeletableNetworkId], default);
        var deletableNetwork = WslcJson.ParseNetworkInspect(deletableNetworkResult.StandardOutput);

        Assert.Contains(network.Containers,
            endpoint => endpoint.Key == NativeSmokeRuntime.OwnedNetworkEndpointContainerId &&
                        endpoint.Value.Name == "smoke-endpoint");
        Assert.Contains(network.Containers,
            endpoint => endpoint.Key == NativeSmokeRuntime.OwnedNetworkMissingContainerId &&
                        endpoint.Value.Name == "missing-endpoint");
        Assert.Equal(2, network.Containers.Count);
        Assert.Contains(containers,
            container => container.Id == NativeSmokeRuntime.OwnedNetworkEndpointContainerId);
        Assert.DoesNotContain(containers,
            container => container.Id == NativeSmokeRuntime.OwnedNetworkMissingContainerId);
        Assert.All(network.Containers.Keys, id => Assert.Equal(64, id.Length));
        Assert.Equal(NativeSmokeRuntime.OwnedDeletableNetworkId, deletableNetwork.Id);
        Assert.Equal("podwin-empty", deletableNetwork.Name);
        Assert.Empty(deletableNetwork.Containers);
    }

    [Fact]
    public void AgentSandboxesHarnessCoversKeyboardFocusAndTheLogsShortcut()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesPopulatedArgument}'";
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxesJourney", launch, StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the populated Agent Sandboxes fixture must be selected only after the compiled payload gate");

        var journey = FunctionBody(source, "function Assert-AgentSandboxesJourney {");
        Assert.Equal(3, Regex.Count(journey, @"MachineId = '"));
        Assert.Contains("MachineId = '9abcdef0000000000000000000000003'", journey, StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxCaptionDeadline'", journey, StringComparison.Ordinal);
        Assert.Contains("$captionFormat = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxCaptionDeadline')",
            journey, StringComparison.Ordinal);
        Assert.Contains("$captionFormat.IndexOf('{0}', [StringComparison]::Ordinal)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$_.Current.Name.StartsWith($captionPrefix, [StringComparison]::Ordinal)",
            journey, StringComparison.Ordinal);
        Assert.Contains("[string]::new([char] $sandbox.ContainerCharacter, 64)", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxCopyContainerIdName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$expectedName = $copyContainerNameFormat -f $containerId", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxContainerIdName'", journey,
            StringComparison.Ordinal);
        Assert.Contains("$containerIdTextName = $containerIdTextNameFormat -f $containerId",
            journey, StringComparison.Ordinal);
        Assert.Contains("Current.IsKeyboardFocusable", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxCopyAdjacencyFailed; Theme=$theme; Id=$($sandbox.MachineId)",
            journey, StringComparison.Ordinal);
        Assert.Contains("$containerIdTextPattern.DocumentRange.GetBoundingRectangles()", journey,
            StringComparison.Ordinal);
        Assert.Contains("$buttonGap -le $adjacencyLimit", journey, StringComparison.Ordinal);
        Assert.Contains("$adjacencyLimit = 14 * $rasterizationScale", journey, StringComparison.Ordinal);
        Assert.Contains("$centerTolerance = 4 * $rasterizationScale", journey, StringComparison.Ordinal);
        Assert.Contains("[Math]::Abs($buttonCenterY - $idCenterY) -le $centerTolerance", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxTtlMinutes'", journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxTtlHoursMinutes'", journey, StringComparison.Ordinal);
        Assert.Contains("if ($_.Current.IsOffscreen) { return $false }", journey, StringComparison.Ordinal);
        Assert.Contains("$name -match $pattern", journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillStoppingLabel.Text'", journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillLabel.Text'", journey, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport { By-Id $killId }", journey, StringComparison.Ordinal);
        Assert.Contains("did not expose its expected Kill Switch state label", journey,
            StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillEnabledFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AgentSandboxLogsShortcut", journey, StringComparison.Ordinal);
        Assert.Contains("$expectedContainerName = \"sandbox-$($Sandbox.ContainerCharacter)\"",
            source, StringComparison.Ordinal);
        Assert.Contains("PASS: $Theme Agent Sandboxes Logs shortcut opened", source, StringComparison.Ordinal);
        Assert.Contains("$touchesTtl = $buttonBounds.IntersectsWith($ttlBounds)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$touchesKill = $buttonBounds.IntersectsWith($killBounds)", journey,
            StringComparison.Ordinal);
        var sandboxFocus = journey.IndexOf("Assert-FocusedId $copySandboxId", StringComparison.Ordinal);
        var containerFocus = journey.IndexOf("Assert-FocusedId $copyContainerId", sandboxFocus, StringComparison.Ordinal);
        var killFocus = journey.IndexOf("Assert-FocusedId $killId", containerFocus, StringComparison.Ordinal);
        var stoppingBranch = journey.IndexOf("if ($sandbox.Stopping)", containerFocus, StringComparison.Ordinal);
        Assert.True(sandboxFocus >= 0 && containerFocus > sandboxFocus && killFocus > containerFocus,
            "Tab focus must move sandbox copy to container copy to Kill Switch");
        Assert.True(stoppingBranch > containerFocus,
            "the first Copy sandbox and Copy container Tab hops must cover the Stopping card");
        Assert.DoesNotContain("if (-not $sandbox.Stopping)", journey, StringComparison.Ordinal);
        Assert.Contains("if ($sandbox.Stopping)", journey, StringComparison.Ordinal);
        Assert.Contains("$focused.Current.AutomationId -ceq $killId", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", journey, StringComparison.Ordinal);
        Assert.DoesNotContain(".Invoke()", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxLogsNavigation", SourceTree.Read(
            @"src\PodWin.App\AgentSandboxesPage.xaml.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("0x0D", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("0x20", journey, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)\b0x0d\b", journey);
        Assert.DoesNotMatch(@"(?i)\b0x20\b", journey);
        Assert.Contains("Select-Object -First 3", journey, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultAgentSandboxesJourneyOpensTheBoundedMcpSetupGuideWithoutDispatch()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-AgentSandboxesSetupGuideJourney {");

        Assert.Contains("By-Id 'AgentSandboxesMcpSetupGuideLink'", journey, StringComparison.Ordinal);
        Assert.Contains("$link.Current.IsOffscreen", journey, StringComparison.Ordinal);
        Assert.Contains("$link.SetFocus()", journey, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", journey, StringComparison.Ordinal);
        Assert.Contains("$sectionName = 'Agent Sandboxes and opt-in MCP'", journey, StringComparison.Ordinal);
        Assert.Contains("$focused.Current.Name -ceq $sectionName", journey, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'Agent Sandboxes MCP setup guide' 'AgentSandboxesMcpSetupGuideLink'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $startupTrace", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AgentSandboxesSetupGuideJourney", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessKeyTipHarnessChecksWin32PopupBoundsAndRightToLeft()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");

        Assert.Contains("EnumWindowsProc", source, StringComparison.Ordinal);
        Assert.Contains("VisibleTopLevelWindows", source, StringComparison.Ordinal);
        Assert.Contains(
            "Toggle-AccessKeyTips",
            FunctionBody(source, "function Assert-AccessKeyTipBounds([string] $Label) {"),
            StringComparison.Ordinal);
        var bounds = FunctionBody(source, "function Assert-AccessKeyTipBounds([string] $Label) {");
        Assert.Contains("Test-RectInside $bounds $main", bounds, StringComparison.Ordinal);
        Assert.Equal(2, bounds.Split("Toggle-AccessKeyTips").Length - 1);
        Assert.Contains("Assert-Calls 0 $startupTrace", bounds, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-AccessKeyTipsJourney {");
        Assert.Contains("foreach ($layout in 'Default', 'Minimum', 'Maximized')", journey,
            StringComparison.Ordinal);
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-AccessKeyNavigation", journey, StringComparison.Ordinal);
        var titleBar = FunctionBody(source, "function Assert-TitleBarJourney {");
        Assert.Contains(
            "Assert-AccessKeyTipsOnEveryDestination 'RightToLeft'",
            titleBar,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AccessKeyTipHarnessMatchesShellAndSettingsAccessKeys()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var shell = XDocument.Load(RepoFile("src", "PodWin.App", "MainWindow.xaml"));
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NavigateContainers"] = "C",
            ["NavigateImages"] = "I",
            ["NavigateVolumes"] = "V",
            ["NavigateNetworks"] = "N",
            ["NavigateEnvironment"] = "E",
            ["NavigateAgentSandboxes"] = "A",
            ["NavigateHelp"] = "G",
        };
        foreach (var (automationId, key) in expected)
        {
            var item = Assert.Single(shell.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
            Assert.Equal(key, (string?)item.Attribute("AccessKey"));
        }

        var window = File.ReadAllText(RepoFile("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains("settingsItem.AccessKey = \"S\";", window, StringComparison.Ordinal);

        var resources = XDocument.Load(RepoFile(
            "src", "PodWin.App", "Strings", "en-US", "Resources.resw"));
        Assert.Equal("3", ResourceValue(resources, "SettingsAppearancePicker.AccessKey"));
        Assert.Equal("4", ResourceValue(resources, "SettingsOpenLogsFolder.AccessKey"));

        var declaration = Regex.Match(source, @"\$requiredKeys = @\((?<keys>[^)]*)\)");
        Assert.True(declaration.Success, "The access-key harness list is missing.");
        var harnessKeys = Regex.Matches(declaration.Groups["keys"].Value, @"'(?<key>[^']+)'")
            .Select(match => match.Groups["key"].Value)
            .ToArray();
        Assert.Equal(
            expected.Values.Append("S").Order(StringComparer.Ordinal),
            harnessKeys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AgentSandboxKillHarnessPinsItsArgumentCancelAndExactStopOnlyTrace()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesKillArgument}'";
        Assert.Contains("if ($AgentSandboxKill -and $Maximize)", source, StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxKillJourney", launch,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the Agent Sandbox Kill fixture must be selected after the compiled payload gate and launched alone");

        var journey = FunctionBody(source, "function Assert-AgentSandboxKillJourney {");
        var decline = journey.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x1B)",
            StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 0 $startupTrace", decline,
            StringComparison.Ordinal);
        var confirm = journey.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)",
            declineTrace, StringComparison.Ordinal);
        var successTrace = journey.IndexOf("Assert-Calls 0 $successTrace", confirm,
            StringComparison.Ordinal);
        var failureTrace = journey.IndexOf("Assert-Calls 0 $failureTrace", successTrace,
            StringComparison.Ordinal);
        Assert.True(
            decline >= 0 && declineTrace > decline && confirm > declineTrace &&
            successTrace > confirm && failureTrace > successTrace,
            "the journey must cancel, confirm one stop, then prove the exact failure trace");
        Assert.Contains("$phase = 'Agent Sandbox Kill Switch action journey'",
            source, StringComparison.Ordinal);
        Assert.DoesNotContain("$phase = 'Agent Sandbox Kill Switch consent journey'",
            source, StringComparison.Ordinal);
        Assert.Contains("& $selectPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $selectPage 'Dark'", journey, StringComparison.Ordinal);
        Assert.Contains("-not $failure.Current.IsEnabled -or -not $failure.Current.IsKeyboardFocusable",
            journey, StringComparison.Ordinal);
        Assert.Contains("'AgentSandboxKillStoppingLabel.Text'", source, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxesActionErrorDetail", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxesStopFailedDetail", journey, StringComparison.Ordinal);
        Assert.Contains("$detail.Current.Name", journey, StringComparison.Ordinal);
        Assert.Contains("$failedAction.Current.ItemStatus -cne 'Error'",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-ElementText $detail", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillStateFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxKillStatusFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("$stillPresent = Wait-ForUiOptional { By-Id $failureId } 5000",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("$stillPresent = By-Id $failureId", journey, StringComparison.Ordinal);
        Assert.Contains("$detailMatch = [bool]($detail -and $detail.Current.Name -ceq $expectedDetail)",
            journey, StringComparison.Ordinal);
        Assert.Contains("DetailMatch=$detailMatch;", journey, StringComparison.Ordinal);
        Assert.Contains("dispatched no Destroy", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("CopyId_Click", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Clipboard", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("DestroyAsync(", journey, StringComparison.Ordinal);

        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("public event EventHandler? Changed;", fixture, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"event EventHandler\?\s+Changed\s*\{\s*add\s*\{\s*\}\s*remove", fixture);
        Assert.Contains("public async Task KillAsync(Guid id, CancellationToken token)",
            fixture, StringComparison.Ordinal);
        Assert.Contains("await runtime.StopAgentSandboxAsync(id, token);",
            fixture, StringComparison.Ordinal);
        Assert.Contains("slot.Release(NativeSmokeSandboxSlotOwner.Human);",
            fixture, StringComparison.Ordinal);
        Assert.Contains("if (!runtime.IsAgentOperationConsent || id !=", fixture, StringComparison.Ordinal);
        Assert.Contains("operations.RunAsync(", fixture, StringComparison.Ordinal);
        Assert.Contains("SandboxOperation.Destroy", fixture, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentSandboxMcpEnableHarnessPinsConsentPerLaunchAndExactTrace()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.AgentSandboxesMcpEnableArgument}'";
        Assert.Contains("if ($AgentSandboxMcpEnable -and $Maximize)", source,
            StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection,
            StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-AgentSandboxMcpEnableJourney", launch,
            StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch,
            "the MCP listener fixture must be selected after the compiled payload gate and launched alone");

        var journey = FunctionBody(source, "function Assert-AgentSandboxMcpEnableJourney {");
        var declineOpen = journey.IndexOf("Agent MCP enable consent", StringComparison.Ordinal);
        var decline = journey.IndexOf("Invoke-Button 'CloseButton'", declineOpen,
            StringComparison.Ordinal);
        var declineTrace = journey.IndexOf("Assert-Calls 0 $startupTrace", decline,
            StringComparison.Ordinal);
        var confirm = journey.IndexOf("Invoke-Button 'PrimaryButton'", declineTrace,
            StringComparison.Ordinal);
        var enableTrace = journey.IndexOf("Assert-Calls 0 $enableTrace", confirm,
            StringComparison.Ordinal);
        var disable = journey.IndexOf("Invoke-Button 'AgentMcpDisable'", enableTrace,
            StringComparison.Ordinal);
        var disabledTrace = journey.IndexOf("Assert-Calls 0 $disabledTrace", disable,
            StringComparison.Ordinal);
        Assert.True(
            declineOpen >= 0 && decline > declineOpen && declineTrace > decline &&
            confirm > declineTrace && enableTrace > confirm && disable > enableTrace &&
            disabledTrace > disable,
            "the MCP journey must decline, confirm, prove enable, then disable in exact order");
        Assert.Contains("& $selectDisabledPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $selectDisabledPage 'Dark'", journey, StringComparison.Ordinal);
        Assert.Contains(
            "if ($currentTitle.Current.ItemStatus -notlike \"*;Theme=$Theme;*\")",
            journey, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'AgentSandboxesEnableDialogTitle'", journey,
            StringComparison.Ordinal);
        Assert.Contains(
            "'AgentSandboxesClientConfiguration.AutomationProperties.Name'",
            journey, StringComparison.Ordinal);
        Assert.Equal(
            "MCP endpoint",
            LocalizationTests.English.GetString(
                "AgentSandboxesClientConfiguration.AutomationProperties.Name"));
        Assert.Contains(
            "$endpoint = Wait-InViewport { By-Id 'AgentMcpEndpoint' }",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "\"command\": \"{COMMAND}\"",
            journey, StringComparison.Ordinal);
        Assert.Contains(".Replace('{COMMAND}', (Get-ExpectedAgentCommandJson))", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("PodWin.McpServer.exe", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingEnable.Current.IsEnabled", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingLabel.Current.Name", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingBadge.Current.Name -cne $expectedOff", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Read-ElementText $pendingEnable", journey, StringComparison.Ordinal);
        Assert.Contains("$pendingDisable -or", journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpoint.Current.Name -ceq $expectedEndpointName",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpointText -ceq $expectedEndpointText",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$endpointText = if ($endpoint) { ConvertTo-LfText (Read-ElementText $endpoint) } else { $null }",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle",
            journey, StringComparison.Ordinal);
        Assert.Contains("AgentSandboxMcpConsentFailed;", journey, StringComparison.Ordinal);
        Assert.Contains(
            "AgentSandboxMcpStateFailed; Step=Confirmed; EndpointPresent=",
            journey, StringComparison.Ordinal);
        Assert.Contains("EndpointInViewport=$endpointInViewport;",
            journey, StringComparison.Ordinal);
        Assert.Contains("NameShape=$nameShape; TextShape=$textShape;",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "IsOffscreen=$(if ($endpoint) { $endpoint.Current.IsOffscreen } else { $true })",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Name=$($endpoint.Current.Name", journey,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ActualName=$($endpoint.Current.Name", journey,
            StringComparison.Ordinal);
        Assert.Contains("no persisted live authority", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Clipboard", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy", journey, StringComparison.Ordinal);

        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("runtime.EnableAgentMcpAsync(token)", fixture,
            StringComparison.Ordinal);
        Assert.Contains("runtime.DisableAgentMcpAsync(token)", fixture,
            StringComparison.Ordinal);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Contains("new AgentSandboxes.WinUiSandboxConsent(", services, StringComparison.Ordinal);
        var mainWindow = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            ", AgentSandboxes.WinUiSandboxConsent sandboxDialogs",
            mainWindow, StringComparison.Ordinal);
        Assert.Contains(
            "sandboxDialogs.Attach(() => closing ? null : Root.XamlRoot);",
            mainWindow, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetainedSandboxStorageFixtureRunsAloneAndRecordsOnlyExactFakeMutations()
    {
        var scenario = NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.RetainedSandboxStorageArgument]);
        var result = await scenario.RunAsync(["info", "--format", "json"], default);
        Assert.Contains(@"""Name"":""9a2b3c4d111142228333944455556666""", result.StandardOutput,
            StringComparison.Ordinal);
        scenario.RecordRetainedSandboxMutation("acquire", NativeSmokeRuntime.RetainedSandboxStorageA);
        scenario.RecordRetainedSandboxMutation("delete", NativeSmokeRuntime.RetainedSandboxStorageA);
        Assert.Equal("info,retained:acquire:0f8fad5bd9cb469fa16570867728950e," +
            "retained:delete:0f8fad5bd9cb469fa16570867728950e", scenario.Trace);
        Assert.Throws<InvalidOperationException>(() =>
            scenario.RecordRetainedSandboxMutation("delete", Guid.NewGuid()));

        var plain = NativeSmokeRuntime.FromArguments(["PodWin.exe"]);
        var plainResult = await plain.RunAsync(["info", "--format", "json"], default);
        Assert.DoesNotContain("9a2b3c4d111142228333944455556666", plainResult.StandardOutput,
            StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.RetainedSandboxStorageArgument, "--native-smoke-pseudo-locale"]));
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            ["PodWin.exe", NativeSmokeRuntime.AgentSandboxesPopulatedArgument,
                NativeSmokeRuntime.RetainedSandboxStorageArgument]));
    }

    [Fact]
    public void RetainedSandboxStorageFixtureAndHarnessPinExactCardsConsentAndDispatch()
    {
        var fixture = SourceTree.Read(@"src\PodWin.App\NativeSmokeSandboxServices.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("IRetainedSandboxStore", fixture, StringComparison.Ordinal);
        Assert.Contains("9a2b3c4d-1111-4222-8333-944455556666", fixture, StringComparison.Ordinal);
        Assert.Contains("b3d4e5f6-2222-4333-9444-a55566667777", fixture, StringComparison.Ordinal);
        Assert.Contains("c4d5e6f7-3333-4444-a555-b66677778888", fixture, StringComparison.Ordinal);
        var runtime = SourceTree.Read(@"src\PodWin.App\NativeSmokeRuntime.cs");
        Assert.Contains("0f8fad5b-d9cb-469f-a165-70867728950e", runtime, StringComparison.Ordinal);
        Assert.Contains("7c9e6679-7425-40de-944b-e07fc1f90ae7", runtime, StringComparison.Ordinal);
        Assert.Contains("3221225472, 0, null", fixture, StringComparison.Ordinal);
        Assert.Contains("524288, 4096, unchecked((int)0x80070091)", fixture, StringComparison.Ordinal);
        Assert.Contains("runtime.RecordRetainedSandboxMutation(\"acquire\"", fixture, StringComparison.Ordinal);
        Assert.Contains("runtime.RecordRetainedSandboxMutation(\"delete\"", fixture, StringComparison.Ordinal);

        var source = HarnessSource.ReadOutput()
            .ReplaceLineEndings("\n");
        Assert.Contains("if ($RetainedStorage -and $Maximize)", source, StringComparison.Ordinal);
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.RetainedSandboxStorageArgument}'";
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", selection, StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-RetainedStorageJourney", launch, StringComparison.Ordinal);
        Assert.True(preflight >= 0 && selection > preflight && launch > selection && dispatch > launch);
        var journey = FunctionBody(source, "function Assert-RetainedStorageJourney {");
        Assert.Contains("& $verifyPage 'Light'", journey, StringComparison.Ordinal);
        Assert.Contains("& $verifyPage 'Dark'", journey, StringComparison.Ordinal);
        var listWait = journey.IndexOf(
            "$list = Wait-ForUi", StringComparison.Ordinal);
        var listScroll = journey.IndexOf(
            "Wait-InViewport {\n            By-Id 'AgentSandboxesRetainedRefresh'", listWait,
            StringComparison.Ordinal);
        Assert.True(listWait >= 0 && listScroll > listWait);
        Assert.DoesNotContain("-and -not $candidate.Current.IsOffscreen",
            journey[listWait..listScroll], StringComparison.Ordinal);
        Assert.Contains("RetainedStorageListWaitFailed; ListFound=$listFound;",
            journey, StringComparison.Ordinal);
        Assert.Contains("IsOffscreen=$listOffscreen; Bounds=$listBounds; ItemCount=$itemCount",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$status = Wait-InViewport { By-Id \"RetainedSandboxStatus_$machineId\" }",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "$statusElements = @($list.FindAll(",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "The retained ItemsControl uses a StackPanel, so all five cards stay realized",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain(".Current.BoundingRectangle.Top", journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageOrderFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("$Theme retained Tab stop $stop", journey, StringComparison.Ordinal);
        // After Refresh, Tab reaches Select all, then the check box, Remove and Copy path of each card that PodWin offers to
        // remove, and only the Copy path of the cards that it doesn't. Controls that are off are no stops.
        Assert.Contains(
            "$tabStops = @('AgentSandboxesRetainedSelectAll')\n" +
            "        foreach ($entry in @('C', 'A', 'B')) {\n" +
            "            $tabStops += \"RetainedSandboxSelect_$($ids[$entry])\", \"RetainedSandboxRemove_$($ids[$entry])\",\n" +
            "                \"RetainedSandboxCopyPath_$($ids[$entry])\"\n" +
            "        }\n" +
            "        foreach ($entry in @('D', 'E')) {\n" +
            "            $tabStops += \"RetainedSandboxCopyPath_$($ids[$entry])\"\n" +
            "        }\n",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "ObservedOrder=$observedOrder; CardCount=$observedCount",
            journey, StringComparison.Ordinal);
        Assert.Contains("retained-storage-consent-Light", journey, StringComparison.Ordinal);
        Assert.Contains("retained-storage-consent-Dark", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $cancelTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $removedTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $registeredTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $partialTrace", journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId 'AgentSandboxesRetainedRefresh' 'retained Refresh focus after successful A removal'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId \"RetainedSandboxRemove_$($ids.C)\" 'C Remove focus after registered refusal'",
            journey, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-FocusedId \"RetainedSandboxRemove_$($ids.B)\" 'B Remove focus after partial removal'",
            journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageConsentFieldFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("RetainedStorageRegisteredDialogFailed;", journey, StringComparison.Ordinal);
        Assert.Contains("no other runtime trace", journey, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", journey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessScrollsTheLastDefaultResultIntoViewAtTwoHundredPercentText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $script:visible = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30; IsEmpty = $false }
                    }
                }
            })
            $row = [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $true
                    BoundingRectangle = [pscustomobject]@{ IsEmpty = $true }
                }
            }
            $script:row = $row
            $script:scrolled = $false
            $script:postScrollReads = 0
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member ScriptMethod ScrollIntoView {
                $script:row.Current.IsOffscreen = $false
                $script:row.Current.BoundingRectangle =
                    [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                $script:visible = $true
                $script:scrolled = $true
            }
            $row | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Value)
                $Value.Value = $script:scroll
                $true
            }
            $rows += $row
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults {
                if ($script:scrolled) {
                    $script:postScrollReads++
                    if ($script:postScrollReads -eq 1) { return @() }
                }
                @($rows)
            }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                for ($attempt = 0; $attempt -lt 5; $attempt++) {
                    $result = & $Probe
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 1
                }
                throw "$Description did not become available."
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $script:visible }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 2.0; TextText = '2.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.True(run.ExitCode == 0, $"200% text fit/reachability failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            "became reachable by scrolling at text scale 2.00",
            run.Output,
            StringComparison.Ordinal);
    }

    // The notice of a mirrored palette at 200% text, as the hosted run of bbdd0076 measured it: the first line was 620 wide in
    // a text box of 614, because the blank after "WSLc" hangs outside. A word that hangs outside is still a failure.
    [Theory]
    [InlineData(614, true)]
    [InlineData(620, false)]
    public async Task CommandPaletteHarnessMeasuresALineWithoutTheBlankAtItsEnd(int widthWithoutBlank, bool fits)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LineRectanglesWithoutEndBlanks", "Assert-CommandPaletteTextFit"],
            $$"""
            Add-Type -AssemblyName WindowsBase, UIAutomationClient, UIAutomationTypes
            $script:first = 'Connect to a WSLc '
            $script:text = $script:first + 'session.'
            function New-Range([int] $From, [int] $To) {
                $range = [pscustomobject]@{ From = $From; To = $To }
                $range | Add-Member ScriptMethod Clone { New-Range $this.From $this.To }
                $range | Add-Member ScriptMethod GetText { param($Limit) $script:text.Substring($this.From, $this.To - $this.From) }
                $range | Add-Member ScriptMethod MoveEndpointByRange { param($Endpoint, $Other, $OtherEndpoint) $this.To = $Other.From }
                $range | Add-Member ScriptMethod MoveEndpointByUnit { param($Endpoint, $Unit, $Count) $this.To += $Count; $Count }
                $range | Add-Member ScriptMethod ExpandToEnclosingUnit {
                    param($Unit)
                    if ($this.From -lt $script:first.Length) { $this.From = 0; $this.To = $script:first.Length }
                    else { $this.From = $script:first.Length; $this.To = $script:text.Length }
                }
                $range | Add-Member ScriptMethod Move {
                    param($Unit, $Count)
                    if ($this.From -ge $script:first.Length) { return 0 }
                    $this.From = $script:first.Length; $this.To = $script:text.Length
                    1
                }
                $range | Add-Member ScriptMethod GetBoundingRectangles {
                    if ($this.From -lt $script:first.Length) {
                        $width = if ($this.To -ge $script:first.Length) { 620 } else { {{widthWithoutBlank}} }
                        [System.Windows.Rect]::new(653, 258, $width, 33)
                    }
                    if ($this.To -gt $script:first.Length) { [System.Windows.Rect]::new(900, 292, 367, 33) }
                }
                $range
            }
            $box = [System.Windows.Rect]::new(653, 258, 614, 67)
            $notice = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $box } }
            $notice | Add-Member ScriptMethod GetCurrentPattern {
                param($Pattern) [pscustomobject]@{ DocumentRange = New-Range 0 $script:text.Length }
            }
            function Assert-VisibleBounds {}
            function Assert-RectInside($Inner, $Outer, [double] $Tolerance, [string] $Label) {
                if ($Inner.Left -lt $Outer.Left - $Tolerance -or $Inner.Right -gt $Outer.Right + $Tolerance -or
                    $Inner.Top -lt $Outer.Top - $Tolerance -or $Inner.Bottom -gt $Outer.Bottom + $Tolerance) {
                    throw "$Label is outside."
                }
            }

            Assert-CommandPaletteTextFit $notice $box 'Notice' $script:text
            """);

        Assert.True((run.ExitCode == 0) == fits, $"{run.Output}\n{run.Error}");
        if (!fits)
            Assert.Contains("Notice rendered line is outside.", run.Output + run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsAClippedLastResultAtOneHundredPercentText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $script:visible = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30; IsEmpty = $false }
                    }
                }
            })
            $row = [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $true
                    BoundingRectangle = [pscustomobject]@{ IsEmpty = $true }
                }
            }
            $script:row = $row
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member ScriptMethod ScrollIntoView {
                $script:row.Current.IsOffscreen = $false
                $script:row.Current.BoundingRectangle =
                    [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                $script:visible = $true
            }
            $row | Add-Member ScriptMethod TryGetCurrentPattern {
                param($Pattern, [ref] $Value)
                $Value.Value = $script:scroll
                $true
            }
            $rows += $row
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { -not $Inner.IsEmpty }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "CommandPaletteResultClipped; Label=Default",
            run.Error,
            StringComparison.Ordinal);
        Assert.Contains(
            "is clipped by the results list viewport",
            run.Error,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "became reachable by scrolling",
            run.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsAnyDefaultRowCountOtherThanNine()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..6 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 9 default result rows; found 8",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessAcceptsTenConnectedRowsEndingWithRefreshInventory()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Refresh inventory'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 280; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default' -Connected
            """
        );

        Assert.Equal(0, run.ExitCode);
        Assert.Contains(
            "has all 10 default result rows fully inside the results list viewport; last='Refresh inventory'",
            run.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsNineRowsWhenConnected()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default' -Connected
            """
        );

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 10 default result rows; found 9",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteHarnessRejectsRefreshInventoryRowWhenDisconnected()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CommandPaletteDefaultResultsFit"],
            """
            $PseudoLocale = $false
            $list = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 300 }
                }
            }
            $rows = @(0..7 | ForEach-Object {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        Name = "Result $_"
                        IsOffscreen = $false
                        BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 0; Width = 600; Height = 30 }
                    }
                }
            })
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Open user guide'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 240; Width = 600; Height = 40 }
                }
            }
            $rows += [pscustomobject]@{
                Current = [pscustomobject]@{
                    Name = 'Refresh inventory'
                    IsOffscreen = $false
                    BoundingRectangle = [pscustomobject]@{ Left = 0; Top = 280; Width = 600; Height = 40 }
                }
            }
            function By-Id([string] $Id) { $list }
            function Get-PaletteResults { @($rows) }
            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $result = & $Probe
                if (-not $result) { throw "$Description did not become available." }
                $result
            }
            function Get-UiDiagnosticValue([scriptblock] $Probe) { & $Probe }
            function Test-RectInside($Inner, $Outer) { $true }
            function Get-NativeScale {
                [pscustomobject]@{ Text = 1.0; TextText = '1.00' }
            }

            Assert-CommandPaletteDefaultResultsFit 'Default'
            """
        );

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(
            "should contain 9 default result rows; found 10",
            run.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CommandPaletteHarnessExpectsRefreshInventoryOnlyOnConnectedFirstOpen()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var connectedFit = FunctionBody(source, "function Assert-CommandPaletteConnectedFirstOpenFit(");
        Assert.Contains(
            "Assert-CommandPaletteDefaultResultsFit \"$Theme connected 1200 x 800 first open\" -Connected",
            connectedFit, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(source, @"Assert-CommandPaletteDefaultResultsFit [^\n]*-Connected"));
    }

    [Fact]
    public void CommandPaletteHarnessRunsTheDefaultFixtureByKeyboardWithZeroDispatch()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.DoesNotMatch(@"if \(\$CommandPalette\) \{ \$startInfo\.Arguments", source);
        Assert.Contains("if ($CommandPalette) {\n        $phase = 'command palette keyboard journey'\n" +
            "        if ($PseudoLocale) {\n            Assert-CommandPalettePseudoLocale\n" +
            "            return\n        }\n        Assert-CommandPalette\n        return\n    }", source,
            StringComparison.Ordinal);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        var dispatch = source.IndexOf("Assert-CommandPalette\n        return", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < launch && launch < dispatch);

        var body = FunctionBody(source, "function Assert-CommandPalette {");
        var fit = FunctionBody(source, "function Assert-CommandPaletteDefaultResultsFit(");
        Assert.Contains("foreach ($row in $rows)", fit, StringComparison.Ordinal);
        Assert.Contains("$lastRow = $rows[-1]", fit, StringComparison.Ordinal);
        Assert.Contains(
            "$lastName = Get-UiDiagnosticValue { $lastRow.Current.Name }",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$expectedLastText = if ($Connected) { 'Refresh inventory' } else { 'Open user guide' }",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$expectedLastName = if ($PseudoLocale) { Get-PseudoText $expectedLastText } else { $expectedLastText }",
            fit, StringComparison.Ordinal);
        Assert.Contains("if ($lastName -cne $expectedLastName)", fit, StringComparison.Ordinal);
        Assert.Contains(
            "throw \"$Label command palette's last default result is '$lastName'; expected '$expectedLastName'.\"",
            fit, StringComparison.Ordinal);
        Assert.Contains("$candidate.Current.Name -ceq $expectedLastName", fit, StringComparison.Ordinal);
        Assert.Contains("if ($scale.Text -le 1.01)", fit,
            StringComparison.Ordinal);
        Assert.Contains(
            "[System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $scrollIntoView",
            fit, StringComparison.Ordinal);
        Assert.Contains("$scrollIntoView.ScrollIntoView()", fit, StringComparison.Ordinal);
        Assert.Contains(
            "last '$lastName' became reachable by scrolling at text scale $($scale.TextText).",
            fit, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $lastRow.Current.BoundingRectangle $list.Current.BoundingRectangle",
            fit, StringComparison.Ordinal);
        Assert.Contains(
            "$initiallyVisible = -not $lastRow.Current.IsOffscreen -and",
            fit, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $row.Current.BoundingRectangle $list.Current.BoundingRectangle",
            fit, StringComparison.Ordinal);
        Assert.Contains("$row.Current.IsOffscreen -or", fit, StringComparison.Ordinal);
        Assert.Contains("if (-not $initiallyVisible)", fit, StringComparison.Ordinal);
        var notice = FunctionBody(source, "function Assert-CommandPaletteInventoryNotice(");
        Assert.Contains("Get-ResourceValue 'CommandPaletteInventoryReady'", notice, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'CommandPaletteInventoryUnknown'", notice, StringComparison.Ordinal);
        Assert.Contains("Get-PseudoText $expected", notice, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteTextFit", notice, StringComparison.Ordinal);
        Assert.Contains("$expectedCount = if ($Connected) { 10 } else { 9 }", fit, StringComparison.Ordinal);
        Assert.Contains("-not ($rows.Count -eq $expectedCount)", fit, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice \"$theme disconnected first open\"",
            body, StringComparison.Ordinal);
        Assert.Contains("$openButton.Current.IsEnabled", body, StringComparison.Ordinal);
        Assert.Contains("no-such-command-palette-result", body, StringComparison.Ordinal);
        Assert.Contains("'0 results'", body, StringComparison.Ordinal);
        Assert.Contains(
            "throw 'Enter must keep the command palette open when there are zero results.'",
            body, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit 'Default'", body, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Count(body, @"Start-Sleep -Milliseconds 1500"));
        Assert.Equal(5, Regex.Count(body, @"Find-PodWinToolTip 'Ctrl\+1'"));
        Assert.Equal(5, Regex.Count(body, @"\$diagnosticPhase = \(\[string\] \$script:phase\) -replace '\[\\r\\n;\]', ' '"));
        Assert.Equal(5, Regex.Count(body, @"UnexpectedKeyboardAcceleratorTooltip; Phase=\$diagnosticPhase"));
        var zeroResults = body.IndexOf(
            "$null = Wait-ForUi {\n        try {\n            $rows = @(Get-PaletteResults)",
            StringComparison.Ordinal);
        var zeroOpenDisabled = body.IndexOf("if ($openButton.Current.IsEnabled)", zeroResults, StringComparison.Ordinal);
        var zeroEnter = body.IndexOf("Send-Chord @() $enter", zeroOpenDisabled, StringComparison.Ordinal);
        var zeroEnterWait = body.IndexOf(
            "if (-not (Wait-ForUiOptional { By-Id 'CommandPaletteSearch' } 3000))",
            zeroEnter,
            StringComparison.Ordinal);
        var zeroEnterThrow = body.IndexOf(
            "throw 'Enter must keep the command palette open when there are zero results.'",
            zeroEnterWait,
            StringComparison.Ordinal);
        var zeroCallsSettled = body.IndexOf("Assert-Calls 0 $startupTrace", zeroEnterThrow, StringComparison.Ordinal);
        Assert.True(zeroResults >= 0 &&
            zeroOpenDisabled > zeroResults &&
            zeroEnter > zeroOpenDisabled &&
            zeroEnterWait > zeroEnter &&
            zeroEnterThrow > zeroEnterWait &&
            zeroCallsSettled > zeroEnterThrow,
            "Assert-CommandPalette must pin zero-results -> open-disabled -> Enter -> still-open -> no runtime calls.");
        var programmaticFocusChecks = Regex.Matches(body, Regex.Escape("$anchor.SetFocus()"))
            .Cast<Match>()
            .ToArray();
        Assert.Equal(5, programmaticFocusChecks.Length);
        Assert.Contains(
            "$anchor.SetFocus()\n    Assert-FocusedId 'SessionStatusButton' " +
            "'focus on PodWin before checking the Ctrl+5 Environment shortcut'",
            body, StringComparison.Ordinal);
        foreach (var focus in programmaticFocusChecks.Skip(1))
        {
            var wait = body.IndexOf("Start-Sleep -Milliseconds 1500", focus.Index, StringComparison.Ordinal);
            var tooltip = body.IndexOf("Find-PodWinToolTip 'Ctrl+1'", wait, StringComparison.Ordinal);
            Assert.True(wait > focus.Index && tooltip > wait,
                "each programmatic focus must be followed by a 1.5-second stray-tooltip check");
        }
        var environmentShortcut = body.IndexOf(
            "Send-Chord @($control) ([uint16] 0x35)", StringComparison.Ordinal);
        var environmentTitle = body.IndexOf("'Environment after Ctrl+5'", StringComparison.Ordinal);
        var open = body.IndexOf("Send-Chord @($control) $keyK", StringComparison.Ordinal);
        var filter = body.IndexOf("Send-Text 'Volumes'", StringComparison.Ordinal);
        var enter = body.IndexOf("Send-Chord @() $enter", filter, StringComparison.Ordinal);
        var navigated = body.IndexOf("$title.Current.Name -eq 'Volumes'", StringComparison.Ordinal);
        var actionsHeader = body.IndexOf("Get-PaletteGroupHeader 'Actions'", StringComparison.Ordinal);
        var actionFilter = body.IndexOf("Send-Text 'user guide'", StringComparison.Ordinal);
        var guide = body.IndexOf("By-Id 'UserGuideText'", StringComparison.Ordinal);
        var guideClosed = body.IndexOf("-not (By-Id 'UserGuideText')", StringComparison.Ordinal);
        var titleBarButton = body.IndexOf("Assert-FocusedId 'CommandPaletteButton'", StringComparison.Ordinal);
        var space = body.IndexOf("Send-Chord @() $space", StringComparison.Ordinal);
        var escape = body.IndexOf("Send-Chord @() $escape", space, StringComparison.Ordinal);
        var restored = body.IndexOf(
            "Assert-FocusedId 'CommandPaletteButton' 'focus restored to the title-bar command palette button'",
            StringComparison.Ordinal);
        var restoredWait = body.IndexOf("Start-Sleep -Milliseconds 1500", restored, StringComparison.Ordinal);
        var restoredTooltip = body.IndexOf("Find-PodWinToolTip 'Ctrl+1'", restoredWait, StringComparison.Ordinal);
        Assert.True(environmentShortcut >= 0 && environmentTitle > environmentShortcut && open > environmentTitle &&
            actionsHeader > open && filter > actionsHeader && enter > filter &&
            navigated > enter && actionFilter > navigated && guide > actionFilter && guideClosed > guide &&
            titleBarButton > guideClosed && space > titleBarButton && escape > space &&
            restored > escape && restoredWait > restored && restoredTooltip > restoredWait);
        Assert.Contains("$rows.Count -eq 1", body, StringComparison.Ordinal);
        Assert.Contains("$rows.Count -eq 9", body, StringComparison.Ordinal);
        Assert.Contains("$pageRows.Count -ne 7", body, StringComparison.Ordinal);
        Assert.Contains("$actionRows.Count -ne 2", body, StringComparison.Ordinal);
        Assert.Contains("The command palette must not contain a Compose destination.", body, StringComparison.Ordinal);
        Assert.Equal(6, body.Split("Assert-Calls 0 $startupTrace").Length - 1);
        Assert.DoesNotContain("InvokePattern", body, StringComparison.Ordinal);

        var dialogGeometry = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        var darkConnectedFit = dialogGeometry.IndexOf(
            "Assert-CommandPaletteConnectedFirstOpenFit 'Dark'", StringComparison.Ordinal);
        var lightConnectedFit = dialogGeometry.IndexOf(
            "Assert-CommandPaletteConnectedFirstOpenFit 'Light'", StringComparison.Ordinal);
        var paletteGeometry = dialogGeometry.IndexOf(
            "Assert-DialogGeometry 'Command palette'", StringComparison.Ordinal);
        var smokeWebFilter = dialogGeometry.IndexOf("Send-Text 'smoke-web'", StringComparison.Ordinal);
        Assert.True(darkConnectedFit >= 0 && lightConnectedFit > darkConnectedFit &&
            paletteGeometry > darkConnectedFit && smokeWebFilter > paletteGeometry,
            "the connected command palette must prove the 1200 x 800 first-open fit in Dark and Light");
        var connectedFit = FunctionBody(source, "function Assert-CommandPaletteConnectedFirstOpenFit(");
        var proofSize = FunctionBody(source, "function Resize-CommandPaletteProofWindow(");
        Assert.Contains("[Math]::Ceiling(1200 * $scale)", proofSize, StringComparison.Ordinal);
        Assert.Contains("[Math]::Ceiling(800 * $scale)", proofSize, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit", connectedFit, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice \"$Theme connected", connectedFit,
            StringComparison.Ordinal);
        Assert.Contains("finally", connectedFit, StringComparison.Ordinal);
        var pseudoPalette = FunctionBody(source, "function Assert-CommandPalettePseudoLocale {");
        Assert.Contains("foreach ($theme in 'Light', 'Dark')", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteInventoryNotice", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("Assert-CommandPaletteDefaultResultsFit", pseudoPalette, StringComparison.Ordinal);
        Assert.Contains("command-palette-pseudo-", pseudoPalette, StringComparison.Ordinal);

        var missingGuide = FunctionBody(source, "function Assert-MissingGuideJourney {");
        Assert.Contains("$errorIcon = By-Id 'UserGuideErrorIcon'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("The user guide read-failure icon is not visible inside the dialog",
            missingGuide, StringComparison.Ordinal);
        Assert.Contains("By-Id 'UserGuideStatus'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("Get-PaletteGroupHeader 'Actions'", body, StringComparison.Ordinal);
        Assert.Contains("Send-Text 'user guide'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("'the missing user guide opened from the palette action'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("'SessionStatusButton' -Escape -GoneId 'UserGuideText'", missingGuide, StringComparison.Ordinal);
        Assert.Contains("Assert-UserGuideHighContrastForeground $errorIcon 'critical error icon'",
            missingGuide, StringComparison.Ordinal);
        Assert.Contains("'critical error icon' 0 1 'WindowText'", missingGuide,
            StringComparison.Ordinal);

        var foreground = FunctionBody(source, "function Assert-ForegroundWindow {");
        Assert.Contains("$process.MainWindowHandle", foreground, StringComparison.Ordinal);
        Assert.Contains("[PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)", foreground,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"ForegroundDeclined; Expected=$handle; Foreground=$foreground; $foregroundDiagnostics\"",
            foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundPid=", foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundProcess=", foreground, StringComparison.Ordinal);
        Assert.Contains("ForegroundClass=", foreground, StringComparison.Ordinal);
        Assert.Contains(
            "'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'",
            foreground, StringComparison.Ordinal);
        Assert.Contains("throw 'Windows declined the foreground request", foreground, StringComparison.Ordinal);
        var diagnostics = FunctionBody(source, "function Initialize-ForegroundDiagnostics {");
        Assert.Contains("if (handle == System.IntPtr.Zero)", diagnostics, StringComparison.Ordinal);
        Assert.Contains(
            "\"ForegroundPid=0; ForegroundProcess=<none>; ForegroundClass=<none>\"",
            diagnostics, StringComparison.Ordinal);
        Assert.Contains(
            "var processIdText = processId == 0\n        ? \"<unavailable>\"\n        : processId.ToString(",
            diagnostics, StringComparison.Ordinal);
        Assert.Equal(3, diagnostics.Split("Sanitize(", StringSplitOptions.None).Length - 1);
        Assert.Contains("processName = Sanitize(", diagnostics, StringComparison.Ordinal);
        Assert.Contains("className = Sanitize(buffer.ToString(), \"<unavailable>\")", diagnostics,
            StringComparison.Ordinal);
        var sendChord = FunctionBody(source, "function Send-Chord(");
        var sendText = FunctionBody(source, "function Send-Text(");
        Assert.Contains("Assert-ForegroundWindow", sendChord, StringComparison.Ordinal);
        Assert.Contains("Assert-ForegroundWindow", sendText, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowFallback", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PostChord", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PostText", source, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", sendChord, StringComparison.Ordinal);
        Assert.DoesNotContain("ValuePattern", sendText, StringComparison.Ordinal);
    }
}
