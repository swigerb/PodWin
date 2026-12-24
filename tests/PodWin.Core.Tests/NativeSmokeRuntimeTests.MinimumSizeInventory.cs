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

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task ScaleAwareEnvironmentPageSentinelScrollStaysStable(double textScale)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-ScaleAwarePageSentinel"],
            $$"""
            $TimeoutSeconds = 1
            $script:scrollCalls = 0
            $script:stableCalls = 0
            $script:sleepMilliseconds = 0
            function Start-Sleep([int] $Milliseconds) {
                $script:sleepMilliseconds += $Milliseconds
                [System.Threading.Thread]::Sleep(1)
            }
            $timer = [System.Diagnostics.Stopwatch]::StartNew()
            function Assert-Running { }
            function Scroll-ElementIntoView($Element, [string] $Description) {
                $script:scrollCalls++
                $Element.Current.IsOffscreen = $false
                $Element.Current.BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                -not $Inner.IsEmpty -and -not $Outer.IsEmpty -and
                    $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            Add-Type -AssemblyName WindowsBase
            $element = [pscustomobject]@{
                Current = [pscustomobject]@{
                    AutomationId = 'EnvironmentPageReady'
                    IsOffscreen = $true
                    BoundingRectangle = [System.Windows.Rect]::Empty
                }
            }
            $result = Wait-ScaleAwarePageSentinel $element 'Environment sentinel' {{textScale.ToString(System.Globalization.CultureInfo.InvariantCulture)}}
            [pscustomobject]@{
                AutomationId = $result.Current.AutomationId
                ScrollCalls = $script:scrollCalls
                Visible = (-not $result.Current.IsOffscreen)
                StableCount = $script:scaleAwareSentinelStableCount
                ElapsedMilliseconds = $timer.ElapsedMilliseconds
                SleepMilliseconds = $script:sleepMilliseconds
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Scale {textScale}: {run.Error}");
        var json = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Last(line => line.StartsWith('{', StringComparison.Ordinal));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("EnvironmentPageReady", document.RootElement.GetProperty("AutomationId").GetString());
        Assert.True(document.RootElement.GetProperty("Visible").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ScrollCalls").GetInt32() >= 1);
        Assert.True(document.RootElement.GetProperty("StableCount").GetInt32() >= 2);
        Assert.True(document.RootElement.GetProperty("SleepMilliseconds").GetInt64() >=
            (long)(100 * textScale));
    }

    [Theory]
    [InlineData(1.0, false)]
    [InlineData(1.5, false)]
    [InlineData(2.0, true)]
    [InlineData(2.0, false)]
    [InlineData(1.0, true)]
    public async Task Hct200MinimumSizeImagesCheckIsScaleAware(double textScale, bool highContrast)
    {
        var scaleText = textScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MinimumSizeImagesScaleAware"],
            $$"""
            $TimeoutSeconds = 1
            Add-Type -AssemblyName WindowsBase
            $script:allPreservedFocus = $true
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                if (-not $PreserveFocus) { $script:allPreservedFocus = $false }
                $result = & $Find
                if ($result) { return $result }
                throw "missing $Description"
            }
            function Assert-VisibleBounds($Element, $Viewport, [string] $Description) {
                if ($null -eq $Element) { throw "missing $Description" }
            }
            $window = [pscustomobject]@{ Current = [pscustomobject]@{
                BoundingRectangle = [System.Windows.Rect]::new(0, 0, 900, 640)
            } }
            $script:elements = @{
                ImageInventory = [pscustomobject]@{}
                ImagesPullOpenButton = [pscustomobject]@{}
                ImagesRefreshButton = [pscustomobject]@{}
                ImagesSort = [pscustomobject]@{}
            }
            function By-Id([string] $Id) { $script:elements[$Id] }
            $script:result = Assert-MinimumSizeImagesScaleAware {{scaleText}} ${{highContrast.ToString().ToLowerInvariant()}}
            [pscustomobject]@{
                Applied = ($script:result.Applied)
                TextScale = {{scaleText}}
                AllPreservedFocus = $script:allPreservedFocus
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Scale {textScale}/HC {highContrast}: {run.Error}");
        var json = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Last(line => line.StartsWith('{', StringComparison.Ordinal));
        using var document = JsonDocument.Parse(json);
        Assert.Equal(highContrast && textScale >= 2.0,
            document.RootElement.GetProperty("Applied").GetBoolean());
        Assert.True(document.RootElement.GetProperty("AllPreservedFocus").GetBoolean());
    }

    [Fact]
    public void Hct200MinimumSizeImagesCheckIsWiredToNativeScale()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var connected = source.IndexOf("\n        Assert-MinimumSizeContainerToolbar\n", StringComparison.Ordinal);
        var images = source.IndexOf("Select-Navigation 'NavigateImages' 'minimum-size connected Images toolbar'", StringComparison.Ordinal);
        var check = source.IndexOf("$null = Assert-MinimumSizeImagesScaleAware $scale.Text $scale.HighContrast", StringComparison.Ordinal);
        Assert.True(connected >= 0 && images > connected && check > images,
            "The Images toolbar is hidden until the minimum-size fixture connects.");
        Assert.Contains("Wait-InViewport { By-Id 'ImagesLoadOpenButton' }", source[images..check], StringComparison.Ordinal);
        Assert.DoesNotContain("$script:hct200Images", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeFirstRunCardPinsPostResizeAndKeyboardReachabilityEvidence()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var lines = script.Split('\n');
        var screenshot = Array.FindIndex(lines,
            line => line.Trim() == "Save-DetailsScreenshot 'containers-first-run-minimum-size'");
        Assert.True(screenshot >= 0, "Missing minimum-size first-run screenshot.");
        var gate = Array.FindIndex(lines, screenshot + 1,
            line => line.Trim() == "if ($MinimumSize) {");
        Assert.True(gate > screenshot,
            "The minimum-size gate must follow the first-run screenshot.");

        var firstFocusable = Array.FindIndex(lines, gate + 1,
            line => line.Trim() == "$firstFocusable = $null");
        Assert.True(firstFocusable == gate + 1,
            "The minimum-size gate must immediately precede $firstFocusable = $null.");

        var pass = Array.FindIndex(lines, firstFocusable + 1,
            line => line.Trim() ==
                "Write-Host \"PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640.\"");
        Assert.True(pass >= 0, "Missing minimum-size Tab PASS line.");

        var tabSlice = string.Join("\n",
            lines.Skip(gate).Take(pass - gate + 1).Select(line => line.Trim()));
        var postPassStart = pass;
        var finalSetFocus = Array.FindIndex(lines, pass + 1,
            line => line.Trim() == "$firstFocusable.SetFocus()");
        Assert.True(finalSetFocus > pass,
            "Missing final $firstFocusable.SetFocus() anchor after the minimum-size Tab PASS line.");
        var postPassSlice = string.Join("\n",
            lines.Skip(postPassStart).Take(finalSetFocus - postPassStart + 1).Select(line => line.Trim()));

        var automationId = tabSlice.IndexOf(
            "$focusedAutomationId -eq 'FirstRunSessionAction' -and",
            StringComparison.Ordinal);
        var createName = tabSlice.IndexOf(
            "$focusedName -eq 'Create session'",
            StringComparison.Ordinal);
        Assert.True(automationId >= 0 && createName > automationId,
            "The Create session AutomationId and Name checks must both exist in order.");

        var loopHeader = "for ($tabIndex = 1; $tabIndex -le 8; $tabIndex++) {";
        var loopHeaderIndex = tabSlice.IndexOf(loopHeader, StringComparison.Ordinal);
        Assert.True(loopHeaderIndex >= 0, "Missing minimum-size Tab loop header.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == loopHeader));

        var startingCompare = "[System.Windows.Automation.Automation]::Compare($focused, $firstFocusable)";
        var startingCompareIndex = tabSlice.IndexOf(startingCompare, StringComparison.Ordinal);
        Assert.True(startingCompareIndex >= 0 && startingCompareIndex < loopHeaderIndex,
            "The starting-focus proof must exist before the Tab loop.");

        var focusedDetails = "$focusedDetails = Format-FocusedElementFailureDetails $focused";
        var tabPathAdd = "$tabPath.Add(\"Tab${tabIndex}:$focusedDetails\")";
        var loopDetailsIndex = tabSlice.IndexOf(focusedDetails, StringComparison.Ordinal);
        var loopPathIndex = tabSlice.IndexOf(tabPathAdd, StringComparison.Ordinal);
        Assert.True(loopDetailsIndex > loopHeaderIndex &&
            loopPathIndex > loopDetailsIndex,
            "The Tab loop must record focused-element details and append the Tab path in order.");

        var createViewport = "$createSessionViewport = Get-ViewportChain $createSession";
        Assert.Contains(createViewport, tabSlice, StringComparison.Ordinal);

        var reachedFalse = "$createSessionReached = $false";
        var reachedTrue = "$createSessionReached = $true";
        var reachedFalseIndex = tabSlice.IndexOf(reachedFalse, StringComparison.Ordinal);
        var reachedTrueIndex = tabSlice.IndexOf(reachedTrue, StringComparison.Ordinal);
        Assert.True(reachedFalseIndex >= 0 && reachedFalseIndex < loopHeaderIndex,
            "The $createSessionReached initializer must exist before the Tab loop.");
        Assert.True(reachedTrueIndex > createName &&
            reachedTrueIndex > automationId,
            "The $createSessionReached success assignment must follow the Create session identity checks.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == reachedFalse));
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == reachedTrue));

        var visibleFalse = "$createSessionVisible = $false";
        var visibleTrue = "$createSessionVisible = $true";
        var visibilityWhile = "while ([DateTime]::UtcNow -lt $visibilityDeadline) {";
        var visibleFalseIndex = tabSlice.IndexOf(visibleFalse, StringComparison.Ordinal);
        var visibleTrueIndex = tabSlice.IndexOf(visibleTrue, StringComparison.Ordinal);
        var visibilityWhileIndex = tabSlice.IndexOf(visibilityWhile, StringComparison.Ordinal);
        Assert.True(visibleFalseIndex >= 0 && visibleFalseIndex < visibilityWhileIndex,
            "The $createSessionVisible initializer must exist before the visibility loop.");
        Assert.True(visibleTrueIndex >= 0 &&
            tabSlice.IndexOf("Test-RectInside $createSessionBounds $createSessionViewportRect",
                StringComparison.Ordinal) < visibleTrueIndex,
            "The $createSessionVisible success assignment must follow the viewport rect check.");
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == visibleFalse));
        Assert.Equal(1, tabSlice.Split('\n').Count(line => line == visibleTrue));

        Assert.Contains("-not $createSessionState.IsOffscreen -and", tabSlice,
            StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $createSessionBounds $createSessionViewportRect",
            tabSlice, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert-VisibleBounds $createSession $window.Current.BoundingRectangle",
            tabSlice, StringComparison.Ordinal);
        Assert.Contains("$createSessionViewportRect = $createSessionViewport.Rect",
            tabSlice, StringComparison.Ordinal);

        var reachedThrow = tabSlice.IndexOf(
            "throw \"Tab reachability failed: FirstRunSessionAction",
            StringComparison.Ordinal);
        var reachedGate = tabSlice.IndexOf(
            "if (-not $createSessionReached) {",
            StringComparison.Ordinal);
        Assert.True(reachedGate >= 0 && reachedThrow > reachedGate,
            "Missing Create session reachability gate.");
        Assert.True(
            tabSlice.Substring(reachedGate).StartsWith(
                "if (-not $createSessionReached) {\nthrow \"Tab reachability failed: FirstRunSessionAction",
                StringComparison.Ordinal),
            "The reachability throw must immediately follow the reachability gate.");

        var visibleThrow = tabSlice.IndexOf(
            "throw \"Create session after Tab reachability must have positive, on-screen bounds",
            StringComparison.Ordinal);
        var visibleGate = tabSlice.IndexOf(
            "if (-not $createSessionVisible) {",
            StringComparison.Ordinal);
        Assert.True(visibleGate >= 0 && visibleThrow > visibleGate,
            "Missing Create session visibility gate.");
        Assert.True(
            tabSlice.Substring(visibleGate).StartsWith(
                "if (-not $createSessionVisible) {\nthrow \"Create session after Tab reachability must have positive, on-screen bounds",
                StringComparison.Ordinal),
            "The visibility throw must immediately follow the visibility gate.");
        Assert.True(reachedThrow < visibleGate && visibleThrow < tabSlice.Length &&
            tabSlice.LastIndexOf(
                "Write-Host \"PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640.\"",
                StringComparison.Ordinal) > visibleThrow,
            "The PASS line must follow both Tab reachability throws.");

        Assert.Contains(
            "Write-Host \"MEASURED: first-run Tab path=",
            postPassSlice,
            StringComparison.Ordinal);
        Assert.Contains(
            "MEASURED: first-run card VerticallyScrollable=",
            postPassSlice,
            StringComparison.Ordinal);
        Assert.Contains(
            "Save-DetailsScreenshot 'containers-first-run-create-session-focused'",
            postPassSlice,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MinimumSizeAgentSandboxesKeepsTheStrictFoldCheckAtNormalTextAndScrollsToTheTitleAtLargerText()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var screenshot = script.IndexOf(
            "Save-DetailsScreenshot \"agentsandboxes-mcp-unavailable-$mcpTheme\"",
            StringComparison.Ordinal);
        Assert.True(screenshot >= 0, "Missing minimum-size Agent Sandboxes screenshot.");
        var call = script.IndexOf("Assert-AgentSandboxesEmptyStateTitleReachable $mcpTheme\n",
            screenshot, StringComparison.Ordinal);
        Assert.True(call > screenshot, "Missing Agent Sandboxes title check after the screenshot.");
        Assert.DoesNotContain("$emptyTitle", script[screenshot..call], StringComparison.Ordinal);

        var check = FunctionBody(script, "function Assert-AgentSandboxesEmptyStateTitleReachable(");
        var larger = check.IndexOf("if ((Get-NativeScale).Text -gt 1) {", StringComparison.Ordinal);
        var scroll = check.IndexOf("Wait-InViewport", StringComparison.Ordinal);
        var strict = check.IndexOf("elseif (-not $emptyTitle -or $emptyTitle.Current.IsOffscreen) {", StringComparison.Ordinal);
        var bounds = check.IndexOf(
            "Assert-VisibleBounds $emptyTitle $window.Current.BoundingRectangle", StringComparison.Ordinal);
        Assert.True(0 <= larger && larger < scroll && scroll < strict && strict < bounds,
            "The title is scrolled to only at larger text, the strict gate stays for normal text, and the title must be whole in the window after both.");
        Assert.Equal(check.LastIndexOf("Wait-InViewport", StringComparison.Ordinal), scroll);

        // At normal text the gate is as it was: the title is on the first screen, or the check fails.
        var lines = check.Split('\n').Select(line => line.Trim()).ToArray();
        var strictGate = Array.FindIndex(lines,
            line => line == "elseif (-not $emptyTitle -or $emptyTitle.Current.IsOffscreen) {");
        var foldThrow = Array.FindIndex(lines,
            line => line == "throw \"The $Theme Agent Sandboxes empty-state title is below the fold at 900x640.\"");
        Assert.True(strictGate >= 0 && foldThrow == strictGate + 1,
            "The strict empty-title offscreen gate must immediately precede the fold throw.");
    }

    [Theory]
    [InlineData("ContainersClearFilters", "ContainerFilter", "no-container-matches-this")]
    [InlineData("ImagesClearFilters", "ImagesSearch", "no-image-matches-this")]
    [InlineData("VolumesClearFilters", "VolumesSearch", "no-volume-matches-this")]
    [InlineData("NetworksClearFilters", "NetworksSearch", "no-network-matches-this")]
    public void NativeSmokeExercisesClearFiltersAndRestoresFilterFocus(
        string actionId, string filterId, string query)
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");

        Assert.Contains($"Invoke-Button '{actionId}'", script, StringComparison.Ordinal);
        Assert.Contains($"Assert-FocusWithin '{filterId}'", script, StringComparison.Ordinal);
        Assert.Contains(query, script, StringComparison.Ordinal);
        if (actionId == "NetworksClearFilters")
        {
            var clearFilters = script.IndexOf("Invoke-Button 'NetworksClearFilters'",
                StringComparison.Ordinal);
            var focus = script.IndexOf(
                "Assert-FocusWithin 'NetworksSearch' 'focus returned to the Networks filter after Clear filters'",
                clearFilters, StringComparison.Ordinal);
            var detachedTrace = script.IndexOf(
                "Assert-Calls 0 $detachedNetworkTrace", focus, StringComparison.Ordinal);
            Assert.True(focus > clearFilters && detachedTrace > focus,
                "the detached Networks clear-filters check must restore focus before using the detached trace");
        }
    }

    [Fact]
    public void NativeSmokeFilterLookupsResolveLocalizedAccessibleNames()
    {
        var script = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        var hardCodedNames = Regex.Matches(
                script,
                @"Get-FilterEdit\s+'[^'\r\n]+'\s+(['""])(?<Name>[^\r\n]+?)\1",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .ToArray();

        Assert.True(hardCodedNames.Length == 0,
            $"Get-FilterEdit calls must resolve product UI names: " +
            string.Join(", ", hardCodedNames.Select(match => match.Groups["Name"].Value)));
    }

    [Fact]
    public async Task ContainerRowFitCallerUsesUniqueLogicalViewportEvidence()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ContainerInventoryScrollEvidence", "Test-ContainerRowFitDecision"],
            """
            $one = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0|ContainersPageViewport:Viewport=790x374,Extent=790x374,Offset=0x0,Scrollable=0x0'
            $duplicate = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0|ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x0'
            $malformed = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=oops,Offset=0x0,Scrollable=0x0'
            $nan = 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790xNaN,Extent=790x92,Offset=0x0,Scrollable=0x0'
            $missing = 'NativeSmoke;Scrolls=ContainersPageViewport:Viewport=790x374,Extent=790x374,Offset=0x0,Scrollable=0x0'
            $e915 = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x91.5,Extent=790x91.5,Offset=0x0,Scrollable=0x0'
            $e92 = Get-ContainerInventoryScrollEvidence $one
            $eExtent = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x93,Offset=0x0,Scrollable=0x0'
            $eScrollable = Get-ContainerInventoryScrollEvidence 'NativeSmoke;Scrolls=ContainerInventory/ScrollViewer:Viewport=790x92,Extent=790x92,Offset=0x0,Scrollable=0x1'
            [pscustomobject]@{
                Logical915Fail = Test-ContainerRowFitDecision 184 183 $e915.ViewportHeight $e915.ExtentHeight $e915.ScrollableHeight $true $false 92
                Logical92Pass = Test-ContainerRowFitDecision 184 183 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
                Combined182Fail = Test-ContainerRowFitDecision 184 182 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
                MissingEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $missing)
                DuplicateEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $duplicate)
                MalformedEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $malformed)
                NaNEntryFail = $null -eq (Get-ContainerInventoryScrollEvidence $nan)
                MissingScrollEvidenceFail = Test-ContainerRowFitDecision 184 183 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $false $false 92
                ExtentGreaterThanViewportFail = Test-ContainerRowFitDecision 184 183 $eExtent.ViewportHeight $eExtent.ExtentHeight $eExtent.ScrollableHeight $true $false 92
                ScrollableGreaterThanZeroFail = Test-ContainerRowFitDecision 184 183 $eScrollable.ViewportHeight $eScrollable.ExtentHeight $eScrollable.ScrollableHeight $true $false 92
                PassingControl = Test-ContainerRowFitDecision 184 184 $e92.ViewportHeight $e92.ExtentHeight $e92.ScrollableHeight $true $false 92
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row caller probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var root = document.RootElement;
        Assert.False(root.GetProperty("Logical915Fail").GetBoolean());
        Assert.True(root.GetProperty("Logical92Pass").GetBoolean());
        Assert.False(root.GetProperty("Combined182Fail").GetBoolean());
        Assert.True(root.GetProperty("MissingEntryFail").GetBoolean());
        Assert.True(root.GetProperty("DuplicateEntryFail").GetBoolean());
        Assert.True(root.GetProperty("MalformedEntryFail").GetBoolean());
        Assert.True(root.GetProperty("NaNEntryFail").GetBoolean());
        Assert.False(root.GetProperty("MissingScrollEvidenceFail").GetBoolean());
        Assert.False(root.GetProperty("ExtentGreaterThanViewportFail").GetBoolean());
        Assert.False(root.GetProperty("ScrollableGreaterThanZeroFail").GetBoolean());
        Assert.True(root.GetProperty("PassingControl").GetBoolean());
    }

    [Fact]
    public void MinimumDisplayPreflightCoversOnlyTheDocumentedLargeJourneys()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var preflight = FunctionBody(source, "function Assert-MinimumDisplay(");
        Assert.Contains("$monitor = Get-WindowMonitorRectangle $WindowHandle", preflight,
            StringComparison.Ordinal);
        Assert.Contains("[Math]::Floor($physicalWidth / $RasterizationScale)", preflight,
            StringComparison.Ordinal);
        Assert.Contains("[Math]::Floor($physicalHeight / $RasterizationScale)", preflight,
            StringComparison.Ordinal);
        Assert.Contains(
            "DisplayTooSmall; Scenario=$diagnosticScenario; Required=1920x1080; Found=${effectiveWidth}x${effectiveHeight}",
            preflight, StringComparison.Ordinal);
        Assert.Contains("$diagnosticScenario = ([string] $Scenario) -replace '[\\r\\n;]', ' '",
            preflight, StringComparison.Ordinal);

        var crashReturn = source.IndexOf(
            "$phase = 'crash preview'\n        Assert-CrashPreview\n        return",
            StringComparison.Ordinal);
        var scenario = source.IndexOf(
            "$displayScenario = if ($LargeInventory)", StringComparison.Ordinal);
        var details = source.IndexOf(
            "elseif ($ContainerDetails)", scenario, StringComparison.Ordinal);
        var startup = source.IndexOf(
            "elseif ($resolvedScenario -eq 'Startup')", details, StringComparison.Ordinal);
        var maximize = source.IndexOf(
            "if ($Maximize) { 'Maximize' } else { 'Default' }", startup, StringComparison.Ordinal);
        var call = source.IndexOf(
            "Assert-MinimumDisplay $displayScenario $scale.Rasterization $process.MainWindowHandle",
            maximize, StringComparison.Ordinal);
        var gated = source.IndexOf(
            "$phase = 'gated startup discovery'", call, StringComparison.Ordinal);
        Assert.True(crashReturn >= 0 && scenario > crashReturn && details > scenario &&
            startup > details && maximize > startup && call > maximize && gated > call,
            "display preflight must cover Default, Maximize, LargeInventory, and ContainerDetails before scenario checks");

        var docs = File.ReadAllText(RepoFile("docs", "development.rst"));
        Assert.Contains(
            "Default, ``-Maximize``, ``-LargeInventory``, and ``-ContainerDetails``",
            docs, StringComparison.Ordinal);
        Assert.Contains(
            "effective display work area of at least 1920 x 1080", docs,
            StringComparison.Ordinal);
        Assert.Contains("clean 1920 x 1080 display at 100%", docs, StringComparison.Ordinal);
        Assert.Contains("2560 x 1440 effective-pixel runner", docs, StringComparison.Ordinal);
    }

    [Fact]
    public void LargeInventoryUsesStrictChecksOnlyForFullyVisibleRealizedRows()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var journey = FunctionBody(source, "function Assert-LargeInventory {");

        Assert.Contains("$realizedRows = Wait-ForUi {", journey, StringComparison.Ordinal);
        Assert.Contains("$rows = @(Get-RealizedListItems $list)", journey,
            StringComparison.Ordinal);
        Assert.Contains("if ($unexpected) { return }", journey, StringComparison.Ordinal);
        Assert.Contains("$itemId = [string]$row.Current.AutomationId", journey,
            StringComparison.Ordinal);
        var fullyVisibleChecks = Regex.Matches(journey,
            @"\$rowFullyVisible = Test-VisibleBounds \$row \$list\.Current\.BoundingRectangle",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, fullyVisibleChecks.Count);
        Assert.DoesNotContain("$rowFullyVisible = -not $row.Current.IsOffscreen", journey,
            StringComparison.Ordinal);
        Assert.Contains("$itemId.StartsWith('ContainerRow_', [System.StringComparison]::Ordinal)", journey,
            StringComparison.Ordinal);
        Assert.Contains("$rowDetailIds = @($realizedRows | ForEach-Object", journey,
            StringComparison.Ordinal);
        Assert.Contains("if ($distinctRowIds -ne $rowDetailIds.Count)", journey,
            StringComparison.Ordinal);
        Assert.Contains("Get-RealizedListItems", source, StringComparison.Ordinal);

        var visibleLookups = Regex.Matches(journey,
            @"if \(\$rowFullyVisible\) \{\s*Find-DescendantByIdPrefix \$row 'ContainerDetails_'\s*\}",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, visibleLookups.Count);
        var offscreenLookups = Regex.Matches(journey,
            @"else \{\s*Find-DescendantByIdPrefix \$row 'ContainerDetails_' -IncludeOffscreen\s*\}",
            RegexOptions.CultureInvariant);
        Assert.Equal(2, offscreenLookups.Count);

        var failure = FunctionBody(source, "function Write-RowAuditFailure(");
        Assert.Contains(
            "Find-DescendantByIdPrefix $Row 'ContainerDetails_' -IncludeOffscreen",
            failure, StringComparison.Ordinal);
        Assert.Contains(
            "[Console]::Error.WriteLine(",
            failure, StringComparison.Ordinal);
        Assert.Contains(
            "RowAuditFailed; Row=$rowSafe; Visible=$visibleSafe; RowBounds=$rowBoundsSafe; " +
            "DetailsBounds=$detailsBoundsSafe; DetailsOffscreen=$detailsOffscreenSafe; " +
            "ListViewport=$viewportSafe; Reason=$reasonSafe",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($Row) { $Row.Current.BoundingRectangle } }",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($details) { [bool]$details.Current.IsOffscreen } }",
            failure, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue { if ($List) { $List.Current.BoundingRectangle } }",
            failure, StringComparison.Ordinal);
    }

    [Fact]
    public void FooterSnapshotHarnessPinsNativeSmokeCountsSeparatorsAndSanitizedFailure()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var assertion = FunctionBody(source, "function Assert-FooterSnapshotText(");

        Assert.Contains("By-Id 'SnapshotText'", assertion, StringComparison.Ordinal);
        Assert.Contains("^1,000 containers · 1,000 images · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("^1 container · 1 image · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("^8 containers · 0 images · Read (?<Time>.+)$", assertion,
            StringComparison.Ordinal);
        Assert.Contains("[System.DateTimeOffset]::TryParse", assertion, StringComparison.Ordinal);
        Assert.Contains("Get-UiDiagnosticValue", assertion, StringComparison.Ordinal);
        Assert.Contains(
            "[Console]::Error.WriteLine(\"FooterSnapshotFailed; Scenario=$scenarioSafe; Expected=$expectedSafe; Actual=$actualSafe\")",
            assertion, StringComparison.Ordinal);
        Assert.Contains("throw \"FooterSnapshotFailed; Scenario=$scenarioSafe\"", assertion,
            StringComparison.Ordinal);

        var large = FunctionBody(source, "function Assert-LargeInventory {");
        var largeCount = large.IndexOf("1,000 of 1,000 containers", StringComparison.Ordinal);
        var largeFooter = large.IndexOf("Assert-FooterSnapshotText 'LargeInventory'", StringComparison.Ordinal);
        Assert.True(largeCount >= 0 && largeFooter > largeCount,
            "the LargeInventory run must assert the 1,000-count footer after its inventory is ready");

        var defaultCount = source.IndexOf("successful one-container count", StringComparison.Ordinal);
        var defaultFooter = defaultCount >= 0
            ? source.IndexOf("Assert-FooterSnapshotText 'Default'", defaultCount, StringComparison.Ordinal)
            : -1;
        Assert.True(defaultCount >= 0 && defaultFooter > defaultCount,
            "the Default run must assert the 1-container footer after its inventory is ready");

        var mainWindow = File.ReadAllText(
            RepoFile("src", "PodWin.App", "MainWindow.xaml")).ReplaceLineEndings("\n");
        Assert.Contains("<TextBlock x:Name=\"SnapshotText\"", mainWindow, StringComparison.Ordinal);

        var resources = XDocument.Load(
            RepoFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string)element.Element("value")!);
        Assert.Equal("1 container", resources["ShellSnapshotContainersOne"]);
        Assert.Equal("{0:N0} containers", resources["ShellSnapshotContainersMany"]);
        Assert.Equal("1 image", resources["ShellSnapshotImagesOne"]);
        Assert.Equal("{0:N0} images", resources["ShellSnapshotImagesMany"]);
        Assert.Equal("Read {0:g}", resources["ShellSnapshotRead"]);
        Assert.Equal(" · ", resources["ShellStatusSeparator"]);
    }

    [Fact]
    public async Task RowIdSearchCanInspectOffscreenVirtualizedChildrenWhenRequested()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Find-DescendantByIdPrefix"],
            """
            class FakeAutomationRoot {
                [object[]] $Elements
                FakeAutomationRoot([object[]] $elements) { $this.Elements = $elements }
                [object[]] FindAll([object] $scope, [object] $condition) { return $this.Elements }
            }
            $action = [pscustomobject]@{
                Current = [pscustomobject]@{
                    AutomationId = 'ContainerDetails_abc123'
                    IsOffscreen = $true
                }
            }
            $root = [FakeAutomationRoot]::new([object[]]@($action))
            $visible = Find-DescendantByIdPrefix $root 'ContainerDetails_'
            $structural = Find-DescendantByIdPrefix $root 'ContainerDetails_' -IncludeOffscreen
            [pscustomobject]@{
                VisibleFound = [bool] $visible
                OffscreenFound = [bool] $structural
                Id = $structural.Current.AutomationId
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Offscreen row probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.False(document.RootElement.GetProperty("VisibleFound").GetBoolean());
        Assert.True(document.RootElement.GetProperty("OffscreenFound").GetBoolean());
        Assert.Equal("ContainerDetails_abc123", document.RootElement.GetProperty("Id").GetString());
    }

    [Fact]
    public void LargeInventoryHarnessSelectsTheFixtureOnlyAfterCompiledPreflightAndChecksRefreshRetention()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var argument = $"$startInfo.Arguments = '{NativeSmokeRuntime.LargeInventoryArgument}'";
        Assert.Contains("if ($LargeInventory) { " + argument + " }", source, StringComparison.Ordinal);
        Assert.Equal(1, source.Split(argument).Length - 1);
        var preflight = source.IndexOf("'Test-UiSmokePayload.ps1')", StringComparison.Ordinal);
        var selection = source.IndexOf(argument, StringComparison.Ordinal);
        var launch = source.IndexOf("$process = Invoke-StartupProcess $startInfo", StringComparison.Ordinal);
        Assert.True(preflight >= 0 && preflight < selection && selection < launch);

        var functionStart = source.IndexOf("function Assert-RefreshRetention(", StringComparison.Ordinal);
        Assert.True(functionStart >= 0);
        var functionEnd = source.IndexOf("\nfunction ", functionStart + 1, StringComparison.Ordinal);
        Assert.True(functionEnd > functionStart);
        var body = source[functionStart..functionEnd];
        Assert.Contains("$actual = Wait-ForStableOffset $ListId", body, StringComparison.Ordinal);
        Assert.Contains("$rowAutomationId = [string]$row.Current.AutomationId", body, StringComparison.Ordinal);
        Assert.Contains("$clippedRefreshAnchor = $MinimumSize -and $ListId -eq 'ContainerInventory'",
            body, StringComparison.Ordinal);
        Assert.Contains("Set-RefreshAnchorClippedAtBottom $ListId $rowAutomationId $rowText 0.50",
            body, StringComparison.Ordinal);
        Assert.Contains("$rowHeightDip = $state.Extent / 1000", source, StringComparison.Ordinal);
        Assert.Contains("-not $clippedRefreshAnchor", body, StringComparison.Ordinal);
        Assert.Contains("[switch] $FocusRefreshButton", body, StringComparison.Ordinal);
        Assert.Contains("if ($FocusRefreshButton)", body, StringComparison.Ordinal);
        Assert.Contains("$refresh.SetFocus()", body, StringComparison.Ordinal);
        Assert.Contains("$retainedRow = if ($currentList -and $rowAutomationId) { By-Id $rowAutomationId }",
            body, StringComparison.Ordinal);
        Assert.Contains("if (-not $retainedRow) { return }", body, StringComparison.Ordinal);
        Assert.Contains("$focusOk = Test-FocusOnRow $rowText", body, StringComparison.Ordinal);
        Assert.Contains("$selected = $retainedState.Selected", body, StringComparison.Ordinal);
        Assert.Contains("$null = Wait-ForUi { By-Id $SelectionAutomationId }",
            body, StringComparison.Ordinal);
        Assert.Contains("ContainerSelectionCount must stay absent for a single selection",
            body, StringComparison.Ordinal);
        Assert.Contains("$sameOffset = $null -ne $offsetDelta -and $offsetDelta -le 1.0",
            body, StringComparison.Ordinal);
        Assert.Contains("if ((-not $sameOffset -and -not $anchorHeld) -or -not $focusOk -or -not $selected -or -not $selectionVisible) {",
            body, StringComparison.Ordinal);

        var journey = FunctionBody(source, "function Assert-LargeInventory {");
        Assert.Contains("Assert-PinnedInventory 'Containers' 'ContainerInventoryHeader' 'ContainerInventory'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'",
            journey, StringComparison.Ordinal);
        Assert.Contains("Assert-CompactUnknownImageUsage", journey, StringComparison.Ordinal);
        Assert.Contains(
            "'ContainerInspectorName' '1,000 of 1,000 containers'",
            journey, StringComparison.Ordinal);
        Assert.DoesNotContain("'1 selected'", journey, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MinimumSizeToolbarDeflatesTheComboBoxAutomationInset()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerToolbarAlignment"],
            """
            class D4FakeElement {
                [object] $Current

                D4FakeElement([object] $Current) {
                    $this.Current = $Current
                }
            }

            function New-D4Rect([double] $Left, [double] $Top, [double] $Right, [double] $Bottom) {
                [pscustomobject]@{
                    Left = $Left
                    Top = $Top
                    Right = $Right
                    Bottom = $Bottom
                    Height = $Bottom - $Top
                }
            }

            function Reset-D4Elements([double] $VisibleSortRight) {
                $rect = {
                    param($Left, $Top, $Right, $Bottom)
                    [D4FakeElement]::new([pscustomobject]@{
                        BoundingRectangle = New-D4Rect $Left $Top $Right $Bottom
                    })
                }
                $script:window = & $rect 0 0 1920 640
                $script:elements = @{
                    ContainerFilter = & $rect 441 279 1050 311
                    ContainerOnlyRunning = & $rect 441 319 561 351
                    ContainerSort = & $rect 1058 315 ($VisibleSortRight + 4) 355
                    RefreshButton = & $rect 1146 279 1216 311
                    ContainersPageViewport = & $rect 0 0 1920 640
                    ContainerReadResourceUsage = & $rect 0 0 400 32
                }
            }

            function By-Id([string] $Id) {
                $script:elements[$Id]
            }

            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                & $Probe
            }

            function Get-NativeScale {
                [pscustomobject]@{ Rasterization = 1.0 }
            }

            function Assert-VisibleBounds(
                [object] $Element,
                [object] $Bounds,
                [string] $Description,
                [switch] $UseRoundingTolerance) {}

            function Save-DetailsScreenshot([string] $Name) {}

            Reset-D4Elements 1216
            $insetOnly = Assert-ContainerToolbarAlignment 'Light'
            if ($insetOnly.Failed -or
                [Math]::Abs($insetOnly.RightDeltaDip) -gt 0.001 -or
                [Math]::Abs($insetOnly.HeightDeltaDip) -gt 0.001) {
                throw "D4 inset-only rectangle failed: $($insetOnly | ConvertTo-Json -Compress)"
            }

            Reset-D4Elements 1220
            $realOverhang = Assert-ContainerToolbarAlignment 'Light'
            if (-not $realOverhang.Failed -or
                [Math]::Abs($realOverhang.RightDeltaDip - 4) -gt 0.001) {
                throw "A true 4 DIP visible overhang was not rejected: $($realOverhang | ConvertTo-Json -Compress)"
            }
            """);

        Assert.True(
            run.ExitCode == 0,
            $"D4 toolbar inset behavior failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public async Task MinimumSizeToolbarEvidenceIsCapturedBeforeAlignmentThrows()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerToolbarAlignment", "Assert-MinimumSizeContainerToolbar"],
            """
            class MinimumSizeFakePattern {
                [void] Expand() {}
                [void] Select() {}
            }

            class MinimumSizeFakeElement {
                [object] $Current
                [MinimumSizeFakePattern] $Pattern

                MinimumSizeFakeElement([object] $Current, [MinimumSizeFakePattern] $Pattern) {
                    $this.Current = $Current
                    $this.Pattern = $Pattern
                }

                [MinimumSizeFakePattern] GetCurrentPattern([object] $Ignored) {
                    return $this.Pattern
                }
            }

            function New-MinimumSizeRect([double] $Left, [double] $Top,
                [double] $Right, [double] $Bottom) {
                [pscustomobject]@{
                    Left = $Left
                    Top = $Top
                    Right = $Right
                    Bottom = $Bottom
                    Height = $Bottom - $Top
                }
            }

            function Reset-MinimumSizeTrace(
                [switch] $ThrowOnDarkCapture,
                [switch] $ThrowOnDarkContainment) {
                $script:trace = [System.Collections.Generic.List[string]]::new()
                $script:throwOnDarkCapture = $ThrowOnDarkCapture.IsPresent
                $script:throwOnDarkContainment = $ThrowOnDarkContainment.IsPresent
                $script:startupTrace = @()
                $script:connectedTrace = @(1, 2)
                $script:window = [MinimumSizeFakeElement]::new(
                    [pscustomobject]@{
                        IsEnabled = $true
                        BoundingRectangle = New-MinimumSizeRect 0 0 400 300
                    },
                    [MinimumSizeFakePattern]::new())
                $filter = New-MinimumSizeRect 0 0 100 20
                $running = New-MinimumSizeRect 3 10 103 30
                $sort = New-MinimumSizeRect 0 0 100 30
                $refresh = New-MinimumSizeRect 2 0 98 24
                $viewport = New-MinimumSizeRect 0 0 400 300
                $element = {
                    param($Rect)
                    [MinimumSizeFakeElement]::new(
                        [pscustomobject]@{
                            IsEnabled = $true
                            BoundingRectangle = $Rect
                        },
                        [MinimumSizeFakePattern]::new())
                }
                $script:elements = @{
                    SessionPicker = & $element $viewport
                    ContainerFilter = & $element $filter
                    ContainerOnlyRunning = & $element $running
                    ContainerSort = & $element $sort
                    RefreshButton = & $element $refresh
                    ContainersPageViewport = & $element $viewport
                    ContainerReadResourceUsage = & $element $viewport
                }
                $script:session = & $element $viewport
                $script:consent = & $element $viewport
            }

            function By-Id([string] $Id) {
                $script:elements[$Id]
            }

            function By-Name([string] $Name) {
                $script:session
            }

            function Visible-Name([string] $Name) {
                $script:consent
            }

            function Wait-ForUi([scriptblock] $Probe, [string] $Description) {
                $value = & $Probe
                if (-not $value) {
                    throw "Recorder did not produce a value for $Description."
                }
                if ($Description -in @(
                        'Dark connected Containers refresh',
                        'Light connected Containers refresh')) {
                    $script:trace.Add("wait:$Description")
                }
                $value
            }

            function Select-Navigation([string] $Id, [string] $Description) {
                if ($Description -ne 'minimum-size Containers navigation') {
                    $script:trace.Add("navigate:$Id`:$Description")
                }
            }

            function Set-DialogAppearance([string] $Appearance) {
                $script:trace.Add("set:$Appearance")
            }

            function Open-SessionFlyout {}
            function Invoke-Button([string] $Id) {}
            function Assert-Calls([int] $Expected, [object] $Calls) {}

            function Get-NativeScale {
                [pscustomobject]@{ Rasterization = 1.0 }
            }

            function Assert-VisibleBounds(
                [object] $Element,
                [object] $Bounds,
                [string] $Description,
                [switch] $UseRoundingTolerance) {
                if ($script:throwOnDarkContainment -and $Description.StartsWith('Dark ')) {
                    throw 'Dark containment failed.'
                }
            }

            function Save-DetailsScreenshot([string] $Name) {
                $script:trace.Add("capture:$Name")
                if ($script:throwOnDarkCapture -and $Name.EndsWith('-dark')) {
                    throw 'Dark capture failed.'
                }
            }

            function Assert-H2cSelectedContainerHeaderAlignment([string] $Scenario) {
                $script:trace.Add("h2c:$Scenario")
            }

            function Invoke-MinimumSizeToolbarScenario(
                [switch] $ThrowOnDarkCapture,
                [switch] $ThrowOnDarkContainment) {
                Reset-MinimumSizeTrace -ThrowOnDarkCapture:$ThrowOnDarkCapture `
                    -ThrowOnDarkContainment:$ThrowOnDarkContainment
                $caught = $null
                try {
                    Assert-MinimumSizeContainerToolbar
                }
                catch {
                    $caught = $_.Exception.Message
                }
                [pscustomobject]@{
                    Error = $caught
                    Trace = @($script:trace)
                }
            }

            $normal = Invoke-MinimumSizeToolbarScenario
            $expected = @(
                'capture:containers-toolbar-minimum-light',
                'set:Dark',
                'navigate:NavigateContainers:Dark Containers',
                'wait:Dark connected Containers refresh',
                'capture:containers-toolbar-minimum-dark',
                'set:Light',
                'navigate:NavigateContainers:Light Containers',
                'wait:Light connected Containers refresh')
            if (($normal.Trace -join '|') -ne ($expected -join '|')) {
                $detail = $normal | ConvertTo-Json -Compress -Depth 5
                throw "Unexpected normal trace: $detail"
            }
            foreach ($token in @(
                    'The narrow Containers toolbar failed:',
                    'Light right=2 DIP left=3 DIP height=2 DIP',
                    'Dark right=2 DIP left=3 DIP height=2 DIP')) {
                if (-not $normal.Error.Contains($token)) {
                    throw "Combined throw did not contain '$token': $($normal.Error)"
                }
            }

            $captureFailure = Invoke-MinimumSizeToolbarScenario -ThrowOnDarkCapture
            if ($captureFailure.Error -ne 'Dark capture failed.') {
                throw "Unexpected Dark capture error: $($captureFailure.Error)"
            }
            $restoreTrace = @(
                'capture:containers-toolbar-minimum-dark',
                'set:Light',
                'navigate:NavigateContainers:Light Containers',
                'wait:Light connected Containers refresh')
            $captureRestore = ($captureFailure.Trace | Select-Object -Last 4) -join '|'
            if ($captureRestore -ne ($restoreTrace -join '|')) {
                throw "Light was not restored in finally: $($captureFailure.Trace -join ' -> ')"
            }

            $containmentFailure = Invoke-MinimumSizeToolbarScenario -ThrowOnDarkContainment
            if ($containmentFailure.Error -ne 'Dark containment failed.') {
                throw "Unexpected containment error: $($containmentFailure.Error)"
            }
            if ($containmentFailure.Trace -notcontains 'capture:containers-toolbar-minimum-dark') {
                throw "Dark evidence was not captured before containment failed."
            }
            $containmentRestore = ($containmentFailure.Trace | Select-Object -Last 3) -join '|'
            $expectedContainmentRestore = ($restoreTrace | Select-Object -Skip 1) -join '|'
            if ($containmentRestore -ne $expectedContainmentRestore) {
                throw "Containment failure did not restore Light: $($containmentFailure.Trace -join ' -> ')"
            }
            """);

        Assert.True(run.ExitCode == 0,
            $"Minimum-size toolbar behavior failed: {run.Output}\n{run.Error}");
    }

    [Fact]
    public void MinimumSizeHarnessProvesEveryConnectedToolbarControlFitsItsViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var alignment = FunctionBody(source, "function Assert-ContainerToolbarAlignment([string] $Theme) {");
        Assert.Contains("$viewport = Wait-ForUi { By-Id 'ContainersPageViewport' }",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Id 'ContainersControlsViewport'",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain("By-Id 'ContainerToolbar'", alignment, StringComparison.Ordinal);
        Assert.Contains("$resourceUsage = Wait-ForUi { By-Id 'ContainerReadResourceUsage' }",
            alignment, StringComparison.Ordinal);
        Assert.Contains("@{ Id = 'ContainerReadResourceUsage'; Element = $resourceUsage }",
            alignment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $control.Element $viewport.Current.BoundingRectangle",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "\"$Theme $($control.Id) inside the Containers page viewport\" -UseRoundingTolerance",
            alignment, StringComparison.Ordinal);
        Assert.Contains("Assert-VisibleBounds $control.Element $window.Current.BoundingRectangle",
            alignment, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"$Theme $($control.Id) inside the minimum-size window\" -UseRoundingTolerance",
            alignment, StringComparison.Ordinal);
        Assert.Contains(
            "$runningRect.Top -lt $filterRect.Bottom - $tolerance",
            alignment, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-LargeInventory {");
        var minimumBlock = journey.IndexOf("if ($MinimumSize) {", StringComparison.Ordinal);
        var navigation = journey.IndexOf(
            "Select-Navigation 'NavigateContainers' 'Containers navigation after toolbar alignment'",
            minimumBlock, StringComparison.Ordinal);
        var pageReady = journey.IndexOf(
            "$title.Current.ItemStatus.Contains(';Theme=Light;')",
            navigation, StringComparison.Ordinal);
        var reacquire = journey.IndexOf(
            "$list = Assert-InventoryViewport 'ContainerInventory'", minimumBlock,
            StringComparison.Ordinal);
        var filterPhase = journey.IndexOf(
            "$script:phase = 'large inventory filter timing'", minimumBlock,
            StringComparison.Ordinal);
        Assert.True(
            minimumBlock >= 0 && navigation > minimumBlock && pageReady > navigation &&
            reacquire > pageReady && filterPhase > reacquire,
            "The final Containers navigation must wait for the Light page and then re-acquire inventory before filtering.");
        var page = XDocument.Load(RepoFile("src", "PodWin.App", "ContainersPage.xaml"));
        var controlsViewport = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
            "ContainersControlsViewport");
        Assert.Contains(controlsViewport.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
            "ContainerReadResourceUsage");
        var minimum = FunctionBody(source, "function Assert-MinimumSizeContainerToolbar {");
        Assert.Contains("Assert-Calls 2 $connectedTrace", minimum, StringComparison.Ordinal);
        Assert.Contains("Assert-ContainerToolbarAlignment 'Light'", minimum, StringComparison.Ordinal);
        Assert.Contains("Assert-MinimumSizeContainerToolbar", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PrerequisiteRetryRevealsChecklistAndCheckAgainBeforeItsVisibilityCheck()
    {
        var script = HarnessSource.ReadOutput();
        var body = script[script.IndexOf("function Assert-PrerequisiteRetry {", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("\n}", StringComparison.Ordinal)];
        Assert.DoesNotContain("(By-Name 'Choose an existing session')", body, StringComparison.Ordinal);
        Assert.Contains("$badge.Current.Name -eq 'Disconnected'", body, StringComparison.Ordinal);
        Assert.Contains("$picker.Current.Name -eq 'Existing WSLc session'", body, StringComparison.Ordinal);
        Assert.Contains("$discover.Current.Name -eq 'Retry discovery'", body, StringComparison.Ordinal);
        Assert.Contains("PrerequisiteReadyFailed;", body, StringComparison.Ordinal);
        Assert.Contains("$badge.Current.Name -eq 'WSLc unavailable'", body, StringComparison.Ordinal);
        Assert.Contains("$button.Current.Name -eq 'Retry discovery'", body, StringComparison.Ordinal);
        Assert.Contains("Assert-ButtonAbsentOrDisabled 'CreateOwnedSessionButton'", body, StringComparison.Ordinal);
        Assert.Contains("Assert-ButtonAbsentOrDisabled 'ReconnectOwnedSessionButton'", body, StringComparison.Ordinal);
        Assert.Contains("By-Id 'PrerequisiteCheckAgain'", body, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport", body, StringComparison.Ordinal);
        Assert.Contains(
            "Assert-ButtonAbsentOrDisabled 'FirstRunCheckAgain'",
            body, StringComparison.Ordinal);
        Assert.Contains(
            "'PrerequisiteCheckAgain', 'FirstRunCheckAgain'",
            body, StringComparison.Ordinal);
        Assert.Contains("$accentRetryActions.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains(
            "PrerequisiteRetry exposed $($accentRetryActions.Count) Check again accent actions; expected exactly one.",
            body, StringComparison.Ordinal);
        Assert.Contains("if (By-Id 'ContainersEmptyStateTitle')", body,
            StringComparison.Ordinal);
        Assert.Contains(
            "throw 'The prerequisite panel left the redundant Containers blocked empty-state block visible.'",
            body, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-VisibleBounds $checkAgain $window.Current.BoundingRectangle", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button 'PrerequisiteCheckAgain'", body, StringComparison.Ordinal);
        var focus = body.IndexOf("$keyboardTarget.SetFocus()", StringComparison.Ordinal);
        var focused = body.IndexOf("HasKeyboardFocus", StringComparison.Ordinal);
        var press = body.IndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x20)", StringComparison.Ordinal);
        Assert.True(focus >= 0 && focus < focused && focused < press);
        Assert.DoesNotContain("Invoke-Button 'DiscoverButton'", body.Split("$recoveredTrace = ")[0].Split("$blockedTrace = ")[1], StringComparison.Ordinal);
        var recovered = body[body.IndexOf("$recoveredTrace = ", StringComparison.Ordinal)..];
        Assert.Contains("$button.Current.Name -eq 'Retry discovery'", recovered, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OwnerStorageAndUpdaterCannotTouchTheHost()
    {
        var fake = new NativeSmokeRuntime();
        Assert.Throws<NotSupportedException>(() => fake.CreateNew(new("test", 1, 1024)));
        Assert.Throws<NotSupportedException>(() => fake.OpenExisting(new("test", 1, 1024)));
        Assert.Throws<NotSupportedException>(() => fake.Create(new("test", 1, 1024), "unused"));
        Assert.False(fake.IsInstalled);
        await Assert.ThrowsAsync<NotSupportedException>(() => fake.CheckAsync(CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => fake.DownloadAsync(new Progress<int>(), CancellationToken.None));
        Assert.Throws<NotSupportedException>(fake.VerifyBeforeRestart);
        Assert.Throws<NotSupportedException>(fake.ApplyOnExit);
    }

    [Fact]
    public async Task ConsentPreviewFakesUpdateFeedAndDownloadButNeverApplies()
    {
        var fake = NativeSmokeRuntime.FromArguments(new[] { NativeSmokeRuntime.ConsentPreviewArgument });
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        var updates = fake.Trace.Split(',').Where(entry => entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, updates.Length);
        Assert.Equal("update:check", updates[0]);
        Assert.Equal("update:download", updates[1]);
        Assert.Equal("update:verify", updates[2]);
        Assert.Throws<NotSupportedException>(fake.ApplyOnExit);
    }

    [Fact]
    public async Task UpdateRestartFakesUpdateFlowAndRecordsApplyExactlyOnce()
    {
        var diagnostic = new List<string>();
        var fake = NativeSmokeRuntime.FromArguments(["--native-smoke-update-restart"], diagnostic.Add);

        Assert.True(fake.ConsentPreview);
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        fake.ApplyOnExit();

        var updates = fake.Trace.Split(',').Where(entry =>
            entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["update:check", "update:download", "update:verify", "update:apply"], updates);
        Assert.Equal([NativeSmokeRuntime.UpdateApplyMarker], diagnostic);
    }

    [Fact]
    public async Task UpdateRestartFailureFakesUpdateFlowAndRefusesApplyExactlyOnce()
    {
        var diagnostic = new List<string>();
        var fake = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.UpdateRestartFailureArgument], diagnostic.Add);

        Assert.True(fake.ConsentPreview);
        Assert.True(fake.IsInstalled);
        Assert.Equal("1.2.3", await fake.CheckAsync(CancellationToken.None));
        await fake.DownloadAsync(new Progress<int>(), CancellationToken.None);
        fake.VerifyBeforeRestart();
        Assert.Throws<IOException>(fake.ApplyOnExit);

        var updates = fake.Trace.Split(',').Where(entry =>
            entry.StartsWith("update:", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["update:check", "update:download", "update:verify", "update:apply-refused"], updates);
        Assert.Equal([NativeSmokeRuntime.UpdateApplyRefusedMarker], diagnostic);
        Assert.DoesNotContain(NativeSmokeRuntime.UpdateApplyMarker, diagnostic);
    }

    [Fact]
    public void ConsentPreviewStartupReportsDisabledAndCannotWrite()
    {
        var startup = new NativeSmokeStartup(true);
        Assert.Equal("\"C:\\Example\\PodWin.exe\"", startup.GetCommand());
        Assert.Null(startup.ReadCommand());
        Assert.Throws<NotSupportedException>(() => startup.WriteCommand("\"C:\\Example\\PodWin.exe\""));
        Assert.Throws<NotSupportedException>(startup.DeleteCommand);
        Assert.Throws<NotSupportedException>(() => startup.ReadState());
        Assert.Throws<NotSupportedException>(() => new NativeSmokeStartup(false).ReadCommand());
    }

    [Fact]
    public void ConsentPreviewHarnessConfirmsOnlyTheDownload()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        var body = FunctionBody(source, "function Assert-ConsentPreviewJourney {");
        Assert.Equal(1, body.Split("Invoke-Button 'PrimaryButton'").Length - 1);
        var confirm = body.IndexOf("Invoke-Button 'PrimaryButton'", StringComparison.Ordinal);
        var download = body.LastIndexOf("Invoke-Button 'DownloadUpdate'", confirm, StringComparison.Ordinal);
        var apply = body.IndexOf("Invoke-Button 'ApplyUpdate'", StringComparison.Ordinal);
        Assert.True(download >= 0 && download < confirm && confirm < apply);
        Assert.Contains("Close-Dialog 'Restart and apply update' 'ApplyUpdate'", body, StringComparison.Ordinal);
        Assert.Contains("Close-Dialog 'Start at sign-in Direct' 'DirectStartupToggle'", body, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateRestartHarnessConfirmsRestartAndProvesTheCleanFakeApplyExit()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains("if ($UpdateRestart -and $Maximize)", source, StringComparison.Ordinal);
        Assert.Contains(
            "$startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart').Trim()",
            source, StringComparison.Ordinal);

        var body = FunctionBody(source, "function Assert-UpdateRestartJourney {");
        var check = body.IndexOf("Invoke-Button 'CheckUpdates'", StringComparison.Ordinal);
        var download = body.IndexOf("Invoke-Button 'DownloadUpdate'", StringComparison.Ordinal);
        var firstConfirm = body.IndexOf("Invoke-Button 'PrimaryButton'", download, StringComparison.Ordinal);
        var restart = body.IndexOf("Invoke-Button 'ApplyUpdate'", firstConfirm, StringComparison.Ordinal);
        var secondConfirm = body.IndexOf("Invoke-Button 'PrimaryButton'", restart, StringComparison.Ordinal);
        Assert.True(check >= 0 && download > check && firstConfirm > download &&
            restart > firstConfirm && secondConfirm > restart);
        Assert.Equal(2, body.Split("Invoke-Button 'PrimaryButton'").Length - 1);
        Assert.Equal(1, body.Split("Invoke-Button 'ApplyUpdate'").Length - 1);
        Assert.Contains("$process.WaitForExit($TimeoutSeconds * 1000)", body, StringComparison.Ordinal);
        Assert.Contains("Assert-NativeSmokeExit", body, StringComparison.Ordinal);
        Assert.Contains("-HasExited $process.HasExited -ExitCode $process.ExitCode", body,
            StringComparison.Ordinal);
        Assert.Contains("-RemainingWindows $remainingWindows", body, StringComparison.Ordinal);
        Assert.Contains("$_.Current.ClassName -eq '#32770'", body, StringComparison.Ordinal);
        Assert.Contains("$crashDialogs.Count -ne 0", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyMarker}'", body, StringComparison.Ordinal);
        Assert.Contains("$applyMarkers.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("PASS: accepted Restart and apply requested fake apply-on-exit exactly once with zero real Velopack or network activity.", body,
            StringComparison.Ordinal);
        Assert.Contains("PASS: accepted Restart and apply exited with code 0, no crash dialog, and no remaining top-level windows.", body,
            StringComparison.Ordinal);
        Assert.Contains("UpdateRestartFailed;", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseMainWindow()", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Send-Chord", body, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateRestartFailureHarnessProvesDarkDialogAndRefusedApplyExit()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        Assert.Contains("if ($UpdateRestartFailure -and $Maximize)", source, StringComparison.Ordinal);
        Assert.Contains(
            "$startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart-failure').Trim()",
            source, StringComparison.Ordinal);

        var body = FunctionBody(source, "function Assert-UpdateRestartFailureJourney {");
        Assert.Contains("Set-DialogAppearance 'Dark'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedTitle'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedMessage'", body, StringComparison.Ordinal);
        Assert.Contains("Get-ResourceValue 'ShellUpdateRestartFailedClose'", body, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'CloseButton'", body, StringComparison.Ordinal);
        Assert.Contains("if ($process.HasExited)", body, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'update-restart-failed-dark'", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert-Calls 0 $refusedTrace", body, StringComparison.Ordinal);
        Assert.Contains("$refusalMarkers.Count -ne 1", body, StringComparison.Ordinal);
        Assert.Contains("$applyMarkers.Count -ne 0", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyRefusedMarker}'", body, StringComparison.Ordinal);
        Assert.Contains($"'{NativeSmokeRuntime.UpdateApplyMarker}'", body, StringComparison.Ordinal);
        Assert.Contains("UpdateRestartFailureFailed;", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AStackedRowIsDrawnClosedAgainBeforeTheScreenshotOfIt()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var row = FunctionBody(source, "function Assert-StackedRow(");

        // The row reports closed before it is laid out and drawn closed, and the screenshot showed it open.
        int Step(string needle, int from)
        {
            var index = row.IndexOf(needle, from, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Assert-StackedRow must still contain, in order: {needle}");
            return index;
        }
        var measured = Step("$null = Wait-ForStableHeight $rowHeight \"$HeaderId stacked row closed\"", 0);
        var opened = Step("Set-StackedRowExpanded $Row $map.More $true $HeaderId", measured);
        var closed = Step("Close-StackedRow $Row $map.More $labels $HeaderId", opened);
        var settled = Step("Wait-ForStableHeight $rowHeight \"$HeaderId stacked row to hold still after it closed\"", closed);
        var passed = Step("Write-Host \"PASS: $HeaderId rows are stacked", settled);
        Assert.True(passed > settled);
        // UI Automation reports only the visible part of an element, so no height of a row that was scrolled is compared.
        Assert.DoesNotContain("collapsedHeight", row, StringComparison.Ordinal);
        Assert.DoesNotContain("[Math]::Abs($height", row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStackedRowIsClosedWithItsOwnButtonOnceThatButtonIsBackInViewAndIsDrawnClosedWhenItsLabelsAreGone()
    {
        // A row that is open can be taller than its list, and the last field that was scrolled to leaves its button for the
        // other fields out of view. That button is also left out of the finder unless it is asked for off-screen.
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Close-StackedRow", "Test-UiElementUnavailable"],
            """
            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:polls = 0
            $script:vanishOnce = $true
            $TimeoutSeconds = 5
            # A row that is there: UI Automation answers a request for its properties.
            $row = [pscustomobject]@{}
            $row | Add-Member -MemberType ScriptMethod -Name GetCurrentPropertyValue -Value { param($Property) 'row' }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 10; $attempt++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
                $script:log.Add("finder:$Prefix offscreen=$([bool] $IncludeOffscreen)")
                'more'
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $found = & $Find
                $script:log.Add("in-view:$found focus-kept=$([bool] $PreserveFocus)")
                $found
            }
            function Set-StackedRowExpanded($Row, [string] $MorePrefix, [bool] $Expanded, [string] $Label) {
                $script:log.Add("expanded=$Expanded")
            }
            function Find-DescendantByExactName($Root, [string] $Name) {
                $script:polls++
                # The first look finds the labels still there, the second one finds the row gone for a moment, and the
                # fourth one finds them gone.
                if ($script:polls -eq 2 -and $script:vanishOnce) {
                    $script:vanishOnce = $false
                    throw [System.Windows.Automation.ElementNotAvailableException]::new()
                }
                if ($script:polls -le 3) { "label:$Name" }
            }
            Close-StackedRow $row 'VolumesRowMore_' @('Driver', 'Scope') 'Volumes'
            Write-Output ($script:log -join '|')
            Write-Output "polls=$($script:polls)"
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        var lines = run.Output.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        // The button is found off-screen too, scrolled back into view with focus left alone, and only then is the row closed.
        Assert.Equal(
            "finder:VolumesRowMore_ offscreen=True|in-view:more focus-kept=True|expanded=False", lines[0]);
        // The labels were still there for three looks, a look at a vanished row didn't end the wait, and it ended when they were gone.
        Assert.Equal("polls=6", lines[1]);
    }

    [Fact]
    public async Task TheSmallestWindowCheckRunsInAWindowThatIsAlreadySmallAndLeavesEveryWindowAsItFoundIt()
    {
        // Set-MinimumWindow waits for the window to get smaller. In a scenario that starts at 900 x 640 nothing does, so a
        // check that called it timed out there. A maximized window is not resized at all.
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OperationOutcomeAtMinimumSize", "Set-MinimumWindow"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:state = @{ Bounds = $null; Shrinks = $true }
            $script:outcomeFails = $false
            $Maximize = $false
            $TimeoutSeconds = 5
            function Write-Host {
                param([Parameter(ValueFromRemainingArguments)] $Text)
                $line = $Text -join ' '
                if ($line.StartsWith('SKIP:')) { $script:log.Add("host:$line") }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 10; $attempt++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Assert-TitleBarCaptionAlignment([string] $Description) { }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:log.Add('in-view:' + $script:state.Bounds.Width)
            }
            $script:mode = 'Whole'
            $script:buttonsFail = $false
            function Get-OutcomeFramingNow($Framing) { if ($Framing) { $script:mode } else { 'Legacy' } }
            function Assert-OperationOutcome([string] $Id, [string] $Severity, [string] $Title, [string] $Message, [string] $Label, [switch] $OffersRefresh, $Framing = $null) {
                $script:log.Add("outcome:$($script:state.Bounds.Width)x$($script:state.Bounds.Height):$Label$(if ($Framing) { ':framed' })")
                if ($script:outcomeFails) { throw 'The result is cut off.' }
            }
            function Assert-OutcomeButtonsReachable($Framing, [string] $Label) {
                $script:log.Add("buttons:$Label")
                if ($script:buttonsFail) { throw 'The button is out of reach.' }
            }
            $transform = [pscustomobject]@{ Current = [pscustomobject]@{ CanResize = $true } }
            $transform | Add-Member ScriptMethod Resize {
                param($Width, $Height)
                $script:log.Add("resize:$Width x $Height")
                if ($script:state.Shrinks) {
                    $script:state.Bounds = [System.Windows.Rect]::new(0, 0, [Math]::Max($Width, 900), [Math]::Max($Height, 640))
                }
            }
            $window = [pscustomobject]@{}
            $window | Add-Member ScriptProperty Current { [pscustomobject]@{ BoundingRectangle = $script:state.Bounds } }
            $window | Add-Member ScriptMethod GetCurrentPattern { param($Pattern) $transform }
            $window | Add-Member ScriptMethod FindAll { param($Scope, $Condition) @() }

            function Try-Check([double] $Width, [double] $Height, [switch] $Maximized, [switch] $OutcomeFails, [switch] $CannotShrink,
                [string] $Mode = '', [switch] $ButtonsFail) {
                $script:log.Clear()
                $script:state.Bounds = [System.Windows.Rect]::new(0, 0, $Width, $Height)
                $script:state.Shrinks = -not $CannotShrink
                $script:outcomeFails = $OutcomeFails.IsPresent
                $script:buttonsFail = $ButtonsFail.IsPresent
                $script:Maximize = $Maximized.IsPresent
                $failure = ''
                try {
                    if ($Mode) {
                        $script:mode = $Mode
                        Assert-OperationOutcomeAtMinimumSize 'ImagesOutcome' 'Warning' 'T' 'M' 'pull' ([pscustomobject]@{ ButtonIds = @('ImagesPullOpenButton') })
                    }
                    else { Assert-OperationOutcomeAtMinimumSize 'VolumesOutcome' 'Warning' 'T' 'M' 'volume Delete' }
                }
                catch { $failure = $_.Exception.Message }
                [pscustomobject]@{
                    Error = $failure
                    Log = @($script:log)
                    Final = "$($script:state.Bounds.Width)x$($script:state.Bounds.Height)"
                }
            }
            [pscustomobject]@{
                Large = Try-Check 1280 800
                AlreadySmallest = Try-Check 900 640
                Maximized = Try-Check 1920 1080 -Maximized
                OutcomeFails = Try-Check 1280 800 -OutcomeFails
                CannotShrink = Try-Check 1280 800 -CannotShrink
                Whole = Try-Check 1280 800 -Mode 'Whole'
                First = Try-Check 1280 800 -Mode 'First'
                FirstAlreadySmallest = Try-Check 900 640 -Mode 'First'
                ButtonsOutOfReach = Try-Check 1280 800 -Mode 'Whole' -ButtonsFail
            } | ConvertTo-Json -Depth 5 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Smallest window check run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(entry => entry.GetString()!).ToArray();
        string Error(string name) => result.GetProperty(name).GetProperty("Error").GetString()!;
        string Final(string name) => result.GetProperty(name).GetProperty("Final").GetString()!;

        Assert.Equal(["resize:1 x 1", "in-view:900", "outcome:900x640:volume Delete at 900 x 640", "resize:1280 x 800"], Log("Large"));
        Assert.Equal("", Error("Large"));
        Assert.Equal("1280x800", Final("Large"));

        Assert.Equal("", Error("AlreadySmallest"));
        Assert.Equal(["resize:1 x 1", "in-view:900", "outcome:900x640:volume Delete at 900 x 640", "resize:900 x 640"], Log("AlreadySmallest"));
        Assert.Equal("900x640", Final("AlreadySmallest"));

        Assert.Equal("", Error("Maximized"));
        Assert.Equal(["host:SKIP: the volume Delete result is not checked at 900 x 640, because the window is maximized."], Log("Maximized"));
        Assert.Equal("1920x1080", Final("Maximized"));

        Assert.Equal("The result is cut off.", Error("OutcomeFails"));
        Assert.Equal("resize:1280 x 800", Log("OutcomeFails")[^1]);
        Assert.Equal("1280x800", Final("OutcomeFails"));

        Assert.Contains("needs a 900 x 640 window", Error("CannotShrink"), StringComparison.Ordinal);
        Assert.DoesNotContain(Log("CannotShrink"), entry => entry.StartsWith("outcome:", StringComparison.Ordinal));
        Assert.Equal("1280x800", Final("CannotShrink"));

        // With a framing the result is checked in the mode that the smallest window asks for (the rule is on
        // ImagesVerticalBudget): the whole result is scrolled into view as a person does after the window shrank, and the
        // buttons that made it have to be reachable. A result that the page can't show whole is read from the top, so
        // nothing is scrolled to. The window comes back in every case.
        Assert.Equal("", Error("Whole"));
        Assert.Equal(
            ["resize:1 x 1", "in-view:900", "outcome:900x640:pull at 900 x 640:framed", "buttons:pull at 900 x 640", "resize:1280 x 800"],
            Log("Whole"));
        Assert.Equal(
            ["resize:1 x 1", "outcome:900x640:pull at 900 x 640:framed", "buttons:pull at 900 x 640", "resize:1280 x 800"],
            Log("First"));
        Assert.Equal(
            ["resize:1 x 1", "outcome:900x640:pull at 900 x 640:framed", "buttons:pull at 900 x 640", "resize:900 x 640"],
            Log("FirstAlreadySmallest"));
        Assert.Equal("The button is out of reach.", Error("ButtonsOutOfReach"));
        Assert.Equal("resize:1280 x 800", Log("ButtonsOutOfReach")[^1]);
        Assert.Equal("1280x800", Final("ButtonsOutOfReach"));
    }
}
