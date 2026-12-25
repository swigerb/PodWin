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
    [InlineData(1920, 1080, 1.0)]
    [InlineData(3840, 2160, 2.0)]
    [InlineData(2560, 1440, 1.0)]
    public async Task MinimumDisplayPreflightAcceptsTheRequiredEffectiveArea(
        int width, int height, double scale)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MinimumDisplay"],
            $$"""
            function Get-WindowMonitorRectangle($WindowHandle) {
                [pscustomobject]@{ Left = 0; Top = 0; Right = {{width}}; Bottom = {{height}} }
            }
            Assert-MinimumDisplay 'Default' {{scale.ToString(
                System.Globalization.CultureInfo.InvariantCulture)}} ([IntPtr]1)
            """);

        Assert.True(run.ExitCode == 0, $"Display preflight failed: {run.Output}\n{run.Error}");
        Assert.Contains(
            $"PASS: Default display preflight found {width / scale:F0}x{height / scale:F0} effective pixels",
            run.Output,
            StringComparison.Ordinal);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task MinimumDisplayPreflightFailsClearlyBelowTheEffectiveArea()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MinimumDisplay"],
            """
            function Get-WindowMonitorRectangle($WindowHandle) {
                [pscustomobject]@{ Left = 0; Top = 0; Right = 2399; Bottom = 1350 }
            }
            $failed = $false
            try {
                Assert-MinimumDisplay 'LargeInventory' 1.25 ([IntPtr]1)
            }
            catch {
                $failed = $true
            }
            [pscustomobject]@{ Failed = $failed } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Display failure probe failed: {run.Output}\n{run.Error}");
        Assert.Contains("DisplayTooSmall; Scenario=LargeInventory; Required=1920x1080; Found=1919x1080",
            run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("PASS: LargeInventory display preflight", run.Output, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("Failed").GetBoolean());
    }

    [Fact]
    public void ScaleAwarePageAndDialogScrollContractsUseViewportWaits()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");

        var waitVisible = FunctionBody(source, "function Wait-VisiblePageContent(");
        Assert.Contains("Scroll-ElementIntoView", waitVisible, StringComparison.Ordinal);
        Assert.Contains("Get-ViewportChain", waitVisible, StringComparison.Ordinal);
        Assert.Contains("$discoveryDeadline = $now.AddSeconds($TimeoutSeconds)",
            waitVisible, StringComparison.Ordinal);
        Assert.Contains("$sentinelDeadline = $discoveryDeadline", waitVisible, StringComparison.Ordinal);
        Assert.Contains("$cardDeadline = $discoveryDeadline", waitVisible, StringComparison.Ordinal);
        Assert.Contains("[DateTime]::UtcNow -lt $cardDeadline", waitVisible, StringComparison.Ordinal);
        Assert.Contains("if ($Destination -eq 'Containers' -or ($shellCardIds -and (By-Id 'RuntimeUnavailableActions')))",
            waitVisible, StringComparison.Ordinal);
        Assert.Contains("did not become stable and visible after scale-aware scroll", waitVisible,
            StringComparison.Ordinal);
        Assert.Contains("{ By-Id $Sentinel }", waitVisible, StringComparison.Ordinal);
        Assert.DoesNotContain("[Math]::Min($TimeoutSeconds", waitVisible, StringComparison.Ordinal);
        Assert.DoesNotContain("$window.Current.BoundingRectangle\n        if (Test-VisibleBounds", waitVisible,
            StringComparison.Ordinal);

        Assert.Contains("$stripKey = Get-UserGuideStripDirection $guideSections",
            source, StringComparison.Ordinal);
        Assert.Contains("Send-Chord ([uint16[]] @()) $stripKey",
            source, StringComparison.Ordinal);
        Assert.DoesNotContain("Step=Down", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Down did not select the Getting started", source, StringComparison.Ordinal);

        var environmentTab = source.IndexOf(
            "if ($listId -eq 'ImageDetailsEnvironmentList')", StringComparison.Ordinal);
        var environmentTabEnd = source.IndexOf("} elseif ($listId -eq 'ImageDetailsLayerList')",
            environmentTab, StringComparison.Ordinal);
        Assert.True(environmentTab >= 0 && environmentTabEnd > environmentTab);
        var imageEnvironment = source[environmentTab..environmentTabEnd];
        Assert.Contains("Wait-ImageDetailsEnvironmentValue", imageEnvironment, StringComparison.Ordinal);
        Assert.Contains("$stableCount -ge 2", source, StringComparison.Ordinal);

        var missingLayout = FunctionBody(source, "function Measure-PageLayout(");
        Assert.Contains("LayoutControlsMissing", missingLayout, StringComparison.Ordinal);
        Assert.Contains("Missing=$($missingLayoutIds -join ',')", missingLayout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PageReadinessRuntimeUsesScrollFallbackAndFullDiscoveryTimeout()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Wait-VisiblePageContent",
                "Wait-ScaleAwarePageSentinel",
                "Measure-PageLayout",
                "Test-RectInside",
                "Assert-VisibleBounds",
                "Test-VisibleBounds"
            ],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            $realWaitVisiblePageContent = ${function:Wait-VisiblePageContent}
            function Wait-VisiblePageContent([string] $Destination, [string] $Sentinel, [string] $Description) {
                & $realWaitVisiblePageContent $Destination $Sentinel $Description -Clock { $script:now }
            }
            $script:phase = 'runtime page readiness'
            function Assert-Running { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                return $Inner.IsEmpty -eq $false -and $Outer.IsEmpty -eq $false -and
                    $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while ([DateTime]::UtcNow -lt $deadline) {
                    $result = & $Condition
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 10
                }
                throw "Timed out: $Description"
            }
            function Scroll-ElementIntoView($Element, [string] $Description) {
                $script:scrollCalls++
                if ($Element.Current.AutomationId -in 'ContainersPageReady', 'ImagesPageReady') {
                    return
                }
                $Element.Current.IsOffscreen = $false
                $Element.Current.BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Close-SessionFlyout { $script:closed = $true }
            function Open-SessionFlyout { $script:opened = $true }
            function Wait-ForStableHeight([scriptblock] $Frame, [string] $Description) {
                return 80
            }
            function Assert-VisibleBounds($Element, [System.Windows.Rect] $Viewport,
                [string] $Description) {
                if ($null -eq $Element -or $Element.Current.IsOffscreen) {
                    throw "$Description failed synthetic visible-bounds assertion."
                }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                while ([DateTime]::UtcNow -lt $deadline) {
                    $result = & $Condition
                    if ($result) { return $result }
                    Start-Sleep -Milliseconds 10
                }
                throw "Timed out: $Description"
            }
            function Assert-ControlReachability([string] $Destination, [string] $State) { }
            function Assert-SessionFlyoutFit([string] $Description) { }
            function Assert-PageDescriptionFit([string] $Destination, [switch] $Pseudo) { }
            function Find-VisibleSessionFlyoutElement([string] $Id) {
                Element 'SessionFlyout' $true 10 10 80 80
            }
            $window = [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $script:elements = @{}
            $script:scrollCalls = 0
            # A page that was just resized can leave the tree for a moment: the status row is missing in that many looks.
            $script:looksWithoutStatusRow = 0
            function By-Id([string] $Id) {
                if ($Id -eq 'SnapshotText' -and $script:looksWithoutStatusRow -gt 0) {
                    $script:looksWithoutStatusRow--
                    return $null
                }
                if ($script:elements.ContainsKey($Id)) { return $script:elements[$Id] }
                $null
            }
            function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
                for ($look = 0; $look -lt 4; $look++) {
                    $found = & $Condition
                    if ($found) { return $found }
                }
            }
            function Element([string] $Id, [bool] $Visible, [double] $Left, [double] $Top,
                [double] $Width, [double] $Height) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        AutomationId = $Id
                        IsOffscreen = (-not $Visible)
                        BoundingRectangle = [System.Windows.Rect]::new($Left, $Top, $Width, $Height)
                    }
                }
            }
            $script:elements['EnvironmentPageReady'] =
                Element 'EnvironmentPageReady' $false 110 10 80 20
            $script:elements['SnapshotText'] =
                Element 'SnapshotText' $true 10 80 80 10
            $script:elements['PageDescription'] =
                Element 'PageDescription' $true 0 0 100 10
            $script:elements['SessionStatusButton'] =
                Element 'SessionStatusButton' $true 10 90 80 10
            $script:elements['ShellActionNotices'] = $null
            $script:looksWithoutStatusRow = 4
            $layoutFailure = try { $null = Measure-PageLayout 'Environment' 'EnvironmentPageReady'; '' } catch { "$_" }
            $script:looksWithoutStatusRow = 2
            $null = Measure-PageLayout 'Environment' 'EnvironmentPageReady'

            $script:elements.Remove('EnvironmentPageReady')
            $script:elements['SnapshotText'] =
                Element 'SnapshotText' $true 10 80 80 10
            $script:elements['PageDescription'] =
                Element 'PageDescription' $true 0 0 100 10
            $script:elements['SessionStatusButton'] =
                Element 'SessionStatusButton' $true 10 90 80 10
            $script:elements['FirstRunSetupCard'] =
                Element 'FirstRunSetupCard' $true 10 20 80 20
            $script:elements['ContainersPageReady'] =
                Element 'ContainersPageReady' $false 110 10 80 20
            $script:scrollCalls = 0
            $cardStart = $script:now
            $cardResult = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers card runtime probe'
            $cardElapsedMilliseconds = [int64] ($script:now - $cardStart).TotalMilliseconds

            $script:elements['ContainersConnectSession'] =
                Element 'ContainersConnectSession' $true 10 20 80 20
            $connectRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers connect guard probe'
            }
            catch {
                $connectRejected = $true
            }

            $script:elements.Remove('ContainersConnectSession')
            $script:elements['ContainerFilter'] =
                Element 'ContainerFilter' $true 10 20 80 20
            $toolbarRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Containers' 'ContainersPageReady' 'Containers toolbar guard probe'
            }
            catch {
                $toolbarRejected = $true
            }

            $script:elements.Remove('ContainerFilter')
            $script:elements.Remove('FirstRunSetupCard')

            # On a PC that can't run containers the page is blank and the support card is its content.
            $script:elements['ImagesPageReady'] =
                Element 'ImagesPageReady' $false 0 0 0 0
            $blankRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Images' 'ImagesPageReady' 'blank Images probe'
            }
            catch {
                $blankRejected = $true
            }
            $script:elements['RuntimeUnavailableActions'] =
                Element 'RuntimeUnavailableActions' $true 10 20 80 20
            $supportCard = Wait-VisiblePageContent 'Images' 'ImagesPageReady' 'Images support card probe'
            $script:elements.Remove('RuntimeUnavailableActions')

            $sentinelRejected = $false
            try {
                $null = Wait-VisiblePageContent 'Environment' 'SentinelNeverVisible' 'Sentinel timeout probe'
            }
            catch {
                $sentinelRejected = $true
            }

            [pscustomobject]@{
                CardSource = $cardResult.Current.AutomationId
                CardScrollCalls = $script:scrollCalls
                CardElapsedMilliseconds = $cardElapsedMilliseconds
                ConnectRejected = $connectRejected
                ToolbarRejected = $toolbarRejected
                BlankRejected = $blankRejected
                SupportCardSource = $supportCard.Current.AutomationId
                SentinelRejected = $sentinelRejected
                LayoutFailure = $layoutFailure
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Page readiness runtime probe failed: {run.Output}\n{run.Error}");
        Assert.Contains("MEASURED:", run.Output, StringComparison.Ordinal);
        var jsonLine = run.Output.ReplaceLineEndings("\n").Split(
            '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        using var document = JsonDocument.Parse(jsonLine);
        Assert.Equal("FirstRunSetupCard", document.RootElement.GetProperty("CardSource").GetString());
        Assert.True(document.RootElement.GetProperty("CardScrollCalls").GetInt32() > 0);
        Assert.True(document.RootElement.GetProperty("CardElapsedMilliseconds").GetInt64() < 750);
        Assert.True(document.RootElement.GetProperty("ConnectRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("ToolbarRejected").GetBoolean());
        Assert.True(document.RootElement.GetProperty("BlankRejected").GetBoolean());
        Assert.Equal("RuntimeUnavailableActions", document.RootElement.GetProperty("SupportCardSource").GetString());
        Assert.True(document.RootElement.GetProperty("SentinelRejected").GetBoolean());
        Assert.Contains("VisiblePageContentFailed", run.Error, StringComparison.Ordinal);
        // A status row that comes back within the wait passes. One that stays away fails with its name.
        Assert.Equal("Environment layout controls are missing: SnapshotText.",
            document.RootElement.GetProperty("LayoutFailure").GetString());
    }

    [Fact]
    public async Task PageReadinessCarriesSentinelStabilityAcrossSlowRunnerAttempts()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1.5
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            $script:viewportReads = 0
            $script:sleepMilliseconds = [System.Collections.Generic.List[int]]::new()
            function Assert-Running { }
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0 } }
            function By-Id([string] $Id) {
                if ($Id -eq 'ContainersPageReady') {
                    [pscustomobject]@{
                        Current = [pscustomobject]@{
                            AutomationId = $Id
                            IsOffscreen = $false
                            BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                        }
                    }
                }
            }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                $script:viewportReads++
                $script:now = $script:now.AddMilliseconds(200)
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            function Start-Sleep([int] $Milliseconds) {
                $script:sleepMilliseconds.Add($Milliseconds)
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            $result = Wait-VisiblePageContent `
                'Containers' 'ContainersPageReady' 'slow runner sentinel' `
                -Clock { $script:now }
            [pscustomobject]@{
                AutomationId = $result.Current.AutomationId
                StableCount = $script:scaleAwareSentinelStableCount
                ViewportReads = $script:viewportReads
                SleepMilliseconds = @($script:sleepMilliseconds)
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Slow-runner page readiness failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim().Split('\n').Last());
        Assert.Equal("ContainersPageReady",
            document.RootElement.GetProperty("AutomationId").GetString());
        Assert.True(document.RootElement.GetProperty("StableCount").GetInt32() >= 2);
        Assert.True(document.RootElement.GetProperty("ViewportReads").GetInt32() >= 2);
        Assert.Contains(
            document.RootElement.GetProperty("SleepMilliseconds").EnumerateArray()
                .Select(value => value.GetInt32()),
            sleep => sleep >= 200);
    }

    [Fact]
    public async Task PageReadinessResetsStabilityWhenOuterSentinelDisappears()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            $script:t0 = $script:now
            $script:viewportReads = 0
            $script:absentSeen = $false
            $TimeoutSeconds = 3
            function Ms { ($script:now - $script:t0).TotalMilliseconds }
            function Assert-Running { }
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0 } }
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function New-Sentinel([string] $Id) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id
                    IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                } }
            }
            function By-Id([string] $Id) {
                if ($Id -ne 'ContainersPageReady') { return $null }
                $ms = Ms
                if ($ms -ge 450 -and $ms -lt 750) {
                    $script:absentSeen = $true
                    return $null
                }
                New-Sentinel $Id
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                $script:viewportReads++
                $script:now = $script:now.AddMilliseconds(200)
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $null = Wait-VisiblePageContent `
                'Containers' 'ContainersPageReady' 'outer disappearance probe' `
                -Clock { $script:now }
            [pscustomobject]@{
                Reads = $script:viewportReads
                AbsentSeen = $script:absentSeen
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, run.Output + run.Error);
        using var document = JsonDocument.Parse(run.Output.Trim().Split('\n').Last());
        Assert.True(document.RootElement.GetProperty("AbsentSeen").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Reads").GetInt32() >= 3,
            "accepted a sample pair that straddled a sentinel disappearance: " + run.Output);
    }

    [Fact]
    public async Task PageReadinessAlternatingSentinelBoundsNeverStabilize()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1.5
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            $script:viewportReads = 0
            function Assert-Running { }
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0 } }
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function By-Id([string] $Id) {
                if ($Id -ne 'ContainersPageReady') { return $null }
                $top = if ($script:viewportReads % 2 -eq 0) { 10 } else { 12 }
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id
                    IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(10, $top, 80, 20)
                } }
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                $script:viewportReads++
                $script:now = $script:now.AddMilliseconds(200)
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $null = Wait-VisiblePageContent `
                'Containers' 'ContainersPageReady' 'alternating bounds probe' `
                -Clock { $script:now }
            'UNEXPECTED-STABLE'
            """);

        Assert.NotEqual(0, run.ExitCode);
        Assert.DoesNotContain("UNEXPECTED-STABLE", run.Output, StringComparison.Ordinal);
        Assert.Contains("VisiblePageContentFailed", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PageReadinessResetsStabilityWhenReacquireDisappears()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 3
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            $script:t0 = $script:now
            $script:viewportReads = 0
            function Ms { ($script:now - $script:t0).TotalMilliseconds }
            function Assert-Running { }
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function By-Id([string] $Id) {
                if ($Id -ne 'SettingsPageReady') { return $null }
                $ms = Ms
                if ($ms -ge 300 -and $ms -lt 500) { return $null }
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id
                    IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                } }
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                $script:viewportReads++
                $script:now = $script:now.AddMilliseconds(200)
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $null = Wait-VisiblePageContent `
                'Settings' 'SettingsPageReady' 'reacquire disappearance probe' `
                -Clock { $script:now }
            [pscustomobject]@{ Reads = $script:viewportReads } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, run.Output + run.Error);
        using var document = JsonDocument.Parse(run.Output.Trim().Split('\n').Last());
        Assert.Equal(3, document.RootElement.GetProperty("Reads").GetInt32());
    }

    [Fact]
    public async Task PageReadinessResetsStabilityWhenReacquiredSentinelIsOffscreen()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 3
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            $script:t0 = $script:now
            $script:viewportReads = 0
            function Ms { ($script:now - $script:t0).TotalMilliseconds }
            function Assert-Running { }
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0 } }
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function By-Id([string] $Id) {
                if ($Id -ne 'SettingsPageReady') { return $null }
                $ms = Ms
                $offscreen = ($ms -ge 300 -and $ms -lt 500)
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id
                    IsOffscreen = $offscreen
                    BoundingRectangle = [System.Windows.Rect]::new(10, 10, 80, 20)
                } }
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                $script:viewportReads++
                $script:now = $script:now.AddMilliseconds(200)
                [pscustomobject]@{
                    Element = $Element
                    Rect = [System.Windows.Rect]::new(0, 0, 100, 100)
                }
            }
            $null = Wait-VisiblePageContent `
                'Settings' 'SettingsPageReady' 'offscreen reacquire probe' `
                -Clock { $script:now }
            [pscustomobject]@{ Reads = $script:viewportReads } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, run.Output + run.Error);
        using var document = JsonDocument.Parse(run.Output.Trim().Split('\n').Last());
        Assert.Equal(4, document.RootElement.GetProperty("Reads").GetInt32());
    }

    [Fact]
    public async Task PageReadinessReacquiresSentinelByIdInsteadOfUsingStaleElement()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent", "Wait-ScaleAwarePageSentinel", "Test-RectInside"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1
            $script:now = [DateTime]::Parse('2026-01-01T00:00:00Z').ToUniversalTime()
            function Start-Sleep([int] $Milliseconds) {
                $script:now = $script:now.AddMilliseconds($Milliseconds)
            }
            function Assert-Running { }
            function Scroll-ElementIntoView($Element, [string] $Description) { }
            function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
                $Inner.Left -ge $Outer.Left -and $Inner.Right -le $Outer.Right -and
                    $Inner.Top -ge $Outer.Top -and $Inner.Bottom -le $Outer.Bottom
            }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::new(0, 0, 100, 100) }
            }
            function Element([string] $Id, [bool] $Visible) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = $Id
                    IsOffscreen = (-not $Visible)
                    BoundingRectangle = if ($Visible) {
                        [System.Windows.Rect]::new(10, 10, 80, 20)
                    } else { [System.Windows.Rect]::new(110, 10, 80, 20) }
                } }
            }
            $stale = Element 'EnvironmentPageReady' $false
            $fresh = Element 'EnvironmentPageReady' $true
            $script:sentinelReads = 0
            function By-Id([string] $Id) {
                if ($Id -ne 'EnvironmentPageReady') { return $null }
                $script:sentinelReads++
                if ($script:sentinelReads -eq 1) { $stale } else { $fresh }
            }
            $result = Wait-VisiblePageContent 'Environment' 'EnvironmentPageReady' 'reacquire probe' `
                -Clock { $script:now }
            [pscustomobject]@{ SameAsFresh = [object]::ReferenceEquals($result, $fresh) } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Reacquire probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim().Split('\n').Last());
        Assert.True(document.RootElement.GetProperty("SameAsFresh").GetBoolean());
    }

    [Fact]
    public async Task PageReadinessDoesNotSwallowSentinelProcessExit()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-VisiblePageContent"],
            """
            $TimeoutSeconds = 0.2
            function Assert-Running { }
            function By-Id([string] $Id) {
                if ($Id -eq 'EnvironmentPageReady') { [pscustomobject]@{} }
            }
            function Wait-ScaleAwarePageSentinel {
                throw 'PodWin exited while waiting for the Environment sentinel.'
            }
            $caught = $null
            try { $null = Wait-VisiblePageContent 'Environment' 'EnvironmentPageReady' 'crash probe' }
            catch { $caught = $_.Exception.Message }
            [pscustomobject]@{ Message = $caught } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Crash probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Contains("PodWin exited", document.RootElement.GetProperty("Message").GetString());
    }

    [Fact]
    public async Task FocusBorderSyntheticPixelsAreScaleAwareAndMutationSensitive()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.Contains(
            "int ring = (int)System.Math.Ceiling((2.0 + 2.0) * rasterizationScale) + 1;",
            source,
            StringComparison.Ordinal);
        var environmentXaml = File.ReadAllText(RepoFile("src", "PodWin.App", "EnvironmentPage.xaml"));
        Assert.Contains("FocusVisualMargin=\"2\"", environmentXaml, StringComparison.Ordinal);
        Assert.Contains("FocusVisualPrimaryThickness=\"2\"", environmentXaml, StringComparison.Ordinal);
        Assert.Contains("FocusVisualSecondaryThickness=\"1\"", environmentXaml, StringComparison.Ordinal);

        var run = await RunExtractedHarnessFunctionsAsync(
            ["Initialize-DialogCapture"],
            """
            Initialize-DialogCapture
            $results = @{}
            foreach ($scale in @(1.5, 2.0)) {
                $baseline = [System.Drawing.Bitmap]::new(300, 80)
                $missing = [System.Drawing.Bitmap]::new(300, 80)
                $interiorBaseline = [System.Drawing.Bitmap]::new(300, 80)
                $interiorAfter = [System.Drawing.Bitmap]::new(300, 80)
                $g1 = [System.Drawing.Graphics]::FromImage($baseline)
                $g2 = [System.Drawing.Graphics]::FromImage($missing)
                $g3 = [System.Drawing.Graphics]::FromImage($interiorBaseline)
                $g4 = [System.Drawing.Graphics]::FromImage($interiorAfter)
                $g1.Clear([System.Drawing.Color]::White)
                $g2.Clear([System.Drawing.Color]::White)
                $g3.Clear([System.Drawing.Color]::White)
                $g4.Clear([System.Drawing.Color]::White)
                $g1.Dispose(); $g2.Dispose(); $g3.Dispose(); $g4.Dispose()
                $missingChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $baseline, $missing, 10, 10, 290, 70, $scale)
                $g4 = [System.Drawing.Graphics]::FromImage($interiorAfter)
                $g4.FillRectangle([System.Drawing.Brushes]::Red, 140, 35, 3, 3)
                $g4.Dispose()
                $interiorChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $interiorBaseline, $interiorAfter, 10, 10, 290, 70, $scale)

                $focused = [System.Drawing.Bitmap]::new(300, 80)
                $gf = [System.Drawing.Graphics]::FromImage($focused)
                $gf.Clear([System.Drawing.Color]::White)
                $inset = [int][Math]::Ceiling(2.0 * $scale)
                $thickness = [int][Math]::Ceiling(2.0 * $scale)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 10 + $inset, 280 - (2 * $inset), $thickness)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 70 - $inset - $thickness, 280 - (2 * $inset), $thickness)
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 10 + $inset, 10 + $inset, $thickness, 60 - (2 * $inset))
                $gf.FillRectangle([System.Drawing.Brushes]::Red, 290 - $inset - $thickness, 10 + $inset, $thickness, 60 - (2 * $inset))
                $gf.Dispose()
                $relevantChanged = [PodWinSmoke.Capture]::CompareBorderPixelDifference(
                    $baseline, $focused, 10, 10, 290, 70, $scale)

                $oldFixedRing = [int]4
                $oldChanged = 0
                for ($y = 10; $y -lt 70; $y++) {
                    for ($x = 10; $x -lt 290; $x++) {
                        $border = $y - 10 -lt $oldFixedRing -or 70 - $y -le $oldFixedRing -or $x - 10 -lt $oldFixedRing -or 290 - $x -le $oldFixedRing
                        if ($border -and $baseline.GetPixel($x, $y).ToArgb() -ne $focused.GetPixel($x, $y).ToArgb()) { $oldChanged++ }
                    }
                }
                $results["$scale"] = [pscustomobject]@{
                    MissingFocus = $missingChanged
                    InteriorOnly = $interiorChanged
                    RelevantBorder = $relevantChanged
                    OldFixedRingChanged = $oldChanged
                    OldFixedRingSize = $oldFixedRing
                }
                $baseline.Dispose()
                $missing.Dispose()
                $interiorBaseline.Dispose()
                $interiorAfter.Dispose()
                $focused.Dispose()
            }
            $results | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Focus border synthetic probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        foreach (var scale in new[] { "1.5", "2" })
        {
            Assert.True(document.RootElement.TryGetProperty(scale, out var result),
                $"Missing synthetic result for scale {scale}");
            Assert.True(result.GetProperty("RelevantBorder").GetInt32() > 0);
            Assert.Equal(0, result.GetProperty("MissingFocus").GetInt32());
            Assert.Equal(0, result.GetProperty("InteriorOnly").GetInt32());
            Assert.True(result.GetProperty("RelevantBorder").GetInt32() >= 20,
                $"Scale {scale} should detect at least 20 changed focus-ring pixels.");
            Assert.Equal(4, result.GetProperty("OldFixedRingSize").GetInt32());
            if (scale == "2")
            {
                Assert.NotEqual(
                    result.GetProperty("OldFixedRingSize").GetInt32(),
                    (int)Math.Ceiling((2.0 + 2.0) * 2.0) + 1);
                Assert.True(result.GetProperty("OldFixedRingChanged").GetInt32() < 20,
                    "The old fixed 4-pixel ring must miss the scale-2 actual focus stroke.");
            }
        }
        Assert.Equal("", run.Error);
    }

    [Fact]
    public async Task EnvironmentContentWaitsInsideThePageScrollViewport()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-EnvironmentContent"],
        """
        $script:seen = [System.Collections.Generic.List[string]]::new()
        function By-Name([string] $Name) { $Name }
        function Wait-InViewport([scriptblock] $Find, [string] $Description) {
            $script:seen.Add((& $Find))
        }
        function Wait-ForUi { throw 'Environment content must use Wait-InViewport.' }

        Assert-EnvironmentContent
        $script:seen.ToArray() | ConvertTo-Json -Compress
        """);

        Assert.True(run.ExitCode == 0, $"Environment viewport probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
        [
            "Inventory connection",
            "External WSLc sessions",
            "Session manager version",
            "WSL version",
            "Not reported",
            "WSLc version",
            "3.0.4"
        ],
        document.RootElement.EnumerateArray().Select(element => element.GetString()));
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void EnvironmentHarnessCoversDiscoverAndPerSessionConsentCancellation()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var actions = FunctionBody(source, "function Assert-EnvironmentActions {");

        Assert.Contains("EnvironmentCapability_DiscoveryInventory", actions);
        Assert.Contains("Send-Chord ([uint16[]] @()) ([uint16] 0x09)", actions);
        Assert.Contains("BorderPixelDifference", actions);
        Assert.Contains("30 Tab press", actions);
        Assert.Contains("visible focus border", actions);
        Assert.Contains("By-Id 'EnvironmentDiscoverButton'", actions);
        Assert.Contains("By-Id 'EnvironmentSessionConnect_69'", actions);
        Assert.Contains("Visible-Name 'Connect to UI smoke?'", actions);
        Assert.Contains("Assert-Calls 0 $startupTrace", actions);
        Assert.Contains("Invoke-Button 'CloseButton'", actions);
        Assert.Contains(
            "if (-not (Visible-Name 'Connect to UI smoke?') -and -not (By-Id 'CloseButton')) { $true }",
            actions);
        Assert.Contains(
            "if ($destination -eq 'Environment' -and -not $MinimumSize) {\n                Assert-EnvironmentActions\n            }",
            source);
    }

    [Fact]
    public void OwnedSessionHarnessPinsConnectedEnvironmentDiscoveryState()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath())).ReplaceLineEndings("\n");
        var owned = FunctionBody(source, "function Assert-OwnedSessionJourney {");

        Assert.Contains("$connectedDiscover.Current.Name -cne 'Retry discovery'", owned);
        Assert.Contains("$connectedDiscover.Current.IsEnabled", owned);
        Assert.Contains("$connectedDiscover.Current.HelpText", owned);
        Assert.Contains("Find-PodWinToolTip 'Disconnect before re-running discovery'", owned);
        Assert.Contains("$disconnectedDiscover.Current.IsEnabled", owned);
        Assert.Contains("$connectedDiscoverBounds.X - $disconnectedDiscoverBounds.X", owned);
        Assert.Contains("Assert-Calls 0 $ownedConnectTrace", owned);
    }

    [Fact]
    public void ContainerCountWaitsOutsideTheBoundedControlsViewport()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()));
        Assert.Contains(
            "Wait-ContainerCaption '1 of 1 container' 'successful one-container count'",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "Wait-ContainerCaption '1 of 1 container' 'stale retained count' -LastKnown",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-InViewport { Wait-ContainerCaption",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Wait-ForUi { Visible-Name '1 of 1 container' }",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolbarHeaderBandGuardScalesTextWithoutAllowingThe100PercentRegression()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
        ["Assert-ToolbarControlHeight"],
        """
        function Element([double] $Height) {
            [pscustomobject]@{
                Current = [pscustomobject]@{
                    BoundingRectangle = [pscustomobject]@{ Height = $Height }
                }
            }
        }

        $text200Height = Assert-ToolbarControlHeight 'ContainerSort' (Element 80) 1 2
        $headerReturned = $false
        $failure = ''
        try {
            Assert-ToolbarControlHeight 'ContainerSort' (Element 49) 1 1 | Out-Null
        }
        catch {
            $headerReturned = $true
            $failure = $_.Exception.Message
        }
        [pscustomobject]@{
            Text200Height = $text200Height
            HeaderReturned = $headerReturned
            Failure = $failure
        } | ConvertTo-Json -Compress
        """);

        Assert.True(run.ExitCode == 0, $"Toolbar height guard probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(80, document.RootElement.GetProperty("Text200Height").GetDouble());
        Assert.True(document.RootElement.GetProperty("HeaderReturned").GetBoolean());
        Assert.Contains(
        "the header band must not return (limit 48)",
        document.RootElement.GetProperty("Failure").GetString(),
        StringComparison.Ordinal);
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void DefaultToolbarKeepsTheSingleRowGateAt100PercentOnly()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");
        Assert.Contains("$toolbarScale.Text -le 1 -and $toolbarSpread -gt 4", source,
            StringComparison.Ordinal);
        Assert.Contains(
            "$expectedSelectionArrangement = if ($toolbarScale.Text -le 1) { 'Wide' } else { $null }\n" +
            "    $null = & $assertSelectionBesideList $expectedSelectionArrangement",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("$assertSelectionBesideList $null", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerSelectionSmokeUsesInspectorMarkersInsteadOfSingleSelectionCount()
    {
        var source = File.ReadAllText(Path.Combine(
            HarnessSource.ExpandedOutputPath()))
            .ReplaceLineEndings("\n");

        Assert.DoesNotContain("'1 selected'", source, StringComparison.Ordinal);
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        Assert.Contains("Assert-ContainerListAfterSelectionClears ", journey, StringComparison.Ordinal);
        var afterClear = FunctionBody(source, "function Assert-ContainerListAfterSelectionClears(");
        Assert.Contains("(By-Id 'ContainerInspectorName') -and", afterClear,
            StringComparison.Ordinal);
        Assert.Contains("-not (By-Id 'ContainerInspectorName')", journey,
            StringComparison.Ordinal);
        var selectionLayout = Regex.Match(source,
            @"(?ms)^\$assertSelectionBesideList = \{.*?^\}");
        Assert.True(selectionLayout.Success);
        Assert.Contains("$candidatePane = By-Id 'ContainerInspectorName'",
            selectionLayout.Value, StringComparison.Ordinal);
        Assert.Contains("ContainerSelectionCount must stay absent for a single selection",
            selectionLayout.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("'ContainerSelectionCount', 'ContainerClearSelection'",
            selectionLayout.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerRowHeightGuardScalesTextWithoutAllowing100PercentRegression()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerRowHeight"],
            """
            function Row([double] $Height) {
                [pscustomobject]@{
                    Current = [pscustomobject]@{
                        BoundingRectangle = [pscustomobject]@{ Height = $Height }
                    }
                }
            }

            $text200Height = Assert-ContainerRowHeight (Row 112) 1 2 'Selected' 'Dark'
            $regression = $false
            try {
                Assert-ContainerRowHeight (Row 81) 1 1 'Selected' 'Dark' | Out-Null
            }
            catch {
                $regression = $true
            }
            [pscustomobject]@{
                Text200Height = $text200Height
                RejectedAt100 = $regression
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Container row height probe failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(112, document.RootElement.GetProperty("Text200Height").GetDouble());
        Assert.True(document.RootElement.GetProperty("RejectedAt100").GetBoolean());
        Assert.Equal("", run.Error);
    }

    [Fact]
    public void MaximizedVerticalPageTitleToDescriptionGapUsesTheEightDipSmallSpacingToken()
    {
        var source = HarnessSource.ReadSource()
            .ReplaceLineEndings("\n");
        Assert.Contains("$expectedSmallSpacingDip = 8.0", source, StringComparison.Ordinal);
        Assert.Contains("$gapToleranceDip = 2.0", source, StringComparison.Ordinal);
        Assert.Contains("maximize vertical PageTitle-to-PageDescription gap=", source,
            StringComparison.Ordinal);
        Assert.Contains("tolerance=±2 DIP; PASS", source, StringComparison.Ordinal);
    }
}
