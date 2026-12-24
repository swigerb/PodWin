namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    // The real Assert-RefreshRetention runs against stub UIA elements. Offsets and bounds follow a
    // 72 DIP row pitch with the anchor row half clipped at 35964, as in the hosted x64 failure. Every list is read before and
    // after its refresh and says what moved when it fails; only the clipped anchor variant prints its readings when it passes
    // and has an extent delta that excuses a moved offset. The timeline of what changed while the refresh ran sleeps and reads
    // for a second and a half, so the cases give it a fixed answer and say whether it began after the refresh was invoked.
    [Fact]
    public async Task RefreshRetentionRecordsGeometryTraceWithoutChangingTheVerdict()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Get-InventoryViewport", "Get-InventoryOffset", "Get-InventoryExtentHeight", "Get-InventoryViewportHeight",
                "Get-RefreshRetentionGeometry", "Get-RefreshAnchorSample", "Assert-RefreshRetention"
            ],
            $$"""
            $TimeoutSeconds = 10
            $global:State = @{}

            function New-Rect([double] $Left, [double] $Top, [double] $Width, [double] $Height) {
                [pscustomobject]@{ Left = $Left; Top = $Top; Width = $Width; Height = $Height }
            }

            function New-Element([string] $Id, [string] $Name, [string] $Kind) {
                $current = [pscustomobject]@{
                    AutomationId = $Id; Name = $Name; IsEnabled = $true; IsOffscreen = $false
                }
                $current | Add-Member -MemberType ScriptProperty -Name ItemStatus -Value {
                    'NativeSmoke;Reads=2;Scrolls=ContainerInventory/ScrollViewer:Viewport=1319x72,Extent=1319x' + $(if ($global:State.Refreshed -and $global:State.DropExtentAfter) { 'n/a' } else { $global:State.Extent }) + ',' +
                        "Offset=0x$($global:State.Offset),Scrollable=0x71928|" +
                        'ContainersPageViewport:Viewport=915x569,Extent=915x900,Offset=0x0,Scrollable=0x331'
                }
                $current | Add-Member -MemberType ScriptProperty -Name BoundingRectangle -Value {
                    if ($this.AutomationId -like 'ContainerRow_*') {
                        $top = if ($global:State.Refreshed -and $null -ne $global:State.RowTopAfter) { $global:State.RowTopAfter }
                        else { 100 + 36000 - $global:State.Offset }
                        New-Rect $(if ($global:State.Refreshed -and $null -ne $global:State.RowLeftAfter) { $global:State.RowLeftAfter } else { 10 }) $top `
                            $(if ($global:State.Refreshed -and $null -ne $global:State.RowWidthAfter) { $global:State.RowWidthAfter } else { 1300 }) `
                            $(if ($global:State.Refreshed -and $null -ne $global:State.RowHeightAfter) { $global:State.RowHeightAfter } else { 72 })
                    }
                    else { New-Rect 10 100 1300 72 }
                }
                $element = [pscustomobject]@{ Current = $current }
                $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
                $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value {}
                $element | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                    param($Pattern)
                    $pattern = [pscustomobject]@{ Current = [pscustomobject]@{} }
                    $pattern.Current | Add-Member -MemberType ScriptProperty -Name IsSelected -Value {
                        $global:State.Selected
                    }
                    $pattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value { param($a, $b) }
                    $pattern | Add-Member -MemberType ScriptMethod -Name Select -Value {}
                    $pattern | Add-Member -MemberType ScriptMethod -Name Invoke -Value {
                        $global:State.Offset += $global:State.Drift
                        $global:State.Extent += $global:State.ExtentDrift
                        $global:State.Refreshed = $true
                        $global:State.Selected = $global:State.SelectedAfter
                        $global:State.Focus = $global:State.FocusAfter
                    }
                    $pattern
                }
                $element
            }

            $global:Elements = @{
                PageTitle = New-Element 'PageTitle' 'Containers'
                ContainerInventory = New-Element 'ContainerInventory' 'Containers'
                RefreshButton = New-Element 'RefreshButton' 'Refresh'
                ContainerRow_1 = New-Element 'ContainerRow_1' 'smoke-web-0500'
                ContainerInspectorName = New-Element 'ContainerInspectorName' 'smoke-web-0500'
            }
            $window = $global:Elements.PageTitle
            function By-Id([string] $Id) { $global:Elements[$Id] }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $result = & $Condition
                if ($result) { $result } else { $true }
            }
            function Wait-ForStableOffset([string] $ListId) { $global:State.Offset }
            function Set-RefreshAnchorClippedAtBottom($ListId, $RowAutomationId, $RowText, $Fraction) { $global:State.Offset }
            function Get-ListItems($List) { @($global:Elements.ContainerRow_1) }
            function Find-RowByText($List, [string] $RowText) { $global:Elements.ContainerRow_1 }
            function Get-RowTexts($Row) { @('smoke-web-0500') }
            function Test-VisibleBounds($Element, $Bounds) { $true }
            function Test-FocusOnRow([string] $RowText) { $global:State.Focus }
            function Test-UiElementUnavailable($Exception) { $false }
            function Assert-Calls($Expected, $Calls) {}
            function Wait-ContainerCaption($Text, $Description) {}
            function Format-FocusedElementFailureDetails($Element, [switch] $IncludeControlType) { 'Id=FocusStub' }
            function Write-Host { param([Parameter(ValueFromRemainingArguments)] $Text) $global:Hosted += ($Text -join ' ') }
            function Start-Sleep {
                param([int] $Milliseconds)
                $global:Slept += $Milliseconds
                if ($global:State.SleepOffsets.Count -gt 0) {
                    $global:State.Offset = $global:State.SleepOffsets[0]
                    $global:State.SleepOffsets = @($global:State.SleepOffsets | Select-Object -Skip 1)
                }
            }
            function Get-RefreshLayoutTimeline([scriptblock] $Read, [int] $Milliseconds) {
                $global:Timelines += [pscustomobject]@{ Milliseconds = $Milliseconds; AfterInvoke = [bool] $global:State.Refreshed }
                '+0ms Frame=735x531; List=72; Refresh=off'
                '+120ms Frame=735x531; List=72; Refresh=on'
            }

            function Invoke-Case(
                [double] $Drift, [bool] $Mouse = $true, [bool] $Clipped = $true,
                [bool] $FocusAfter = $true, [bool] $SelectedAfter = $true, [double[]] $SleepOffsets = @(),
                [double] $ExtentDrift = 0, $RowTopAfter = $null, $RowLeftAfter = $null, $RowWidthAfter = $null,
                $RowHeightAfter = $null, [bool] $DropExtentAfter = $false) {
                $global:State = @{
                    Offset = 35964.0; Drift = $Drift; Selected = $true; SelectedAfter = $SelectedAfter
                    RowWidthAfter = $RowWidthAfter; RowHeightAfter = $RowHeightAfter; DropExtentAfter = $DropExtentAfter
                    RowLeftAfter = $RowLeftAfter
                    Extent = 72000.0; ExtentDrift = $ExtentDrift; RowTopAfter = $RowTopAfter; Refreshed = $false
                    Focus = $true; FocusAfter = $FocusAfter; SleepOffsets = $SleepOffsets
                }
                $global:Hosted = @()
                $global:Slept = @()
                $global:Timelines = @()
                $MinimumSize = $Clipped
                $caught = $null
                try {
                    Assert-RefreshRetention 'Containers mouse' 'ContainerInventory' '^smoke-web-\d{4}$' `
                        { By-Id 'RefreshButton' } 4 'trace' 'ContainerInspectorName' '1,000 of 1,000 containers' `
                        -FocusRefreshButton:$Mouse
                }
                catch { $caught = $_.Exception.Message }
                [pscustomobject]@{
                    Error = $caught; Hosted = ($global:Hosted -join "`n"); Slept = @($global:Slept); Timelines = @($global:Timelines)
                }
            }

            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            foreach ($mouse in $true, $false) {
                $pass = Invoke-Case 0 $mouse
                Assert-True ($null -eq $pass.Error) "Unchanged offset must pass (mouse=$mouse): $($pass.Error)"
                Assert-True ($pass.Slept.Count -eq 0) 'The success path must not sleep or retry.'
                Assert-True ($pass.Timelines.Count -eq 1 -and $pass.Timelines[0].AfterInvoke -and $pass.Timelines[0].Milliseconds -eq 1500) `
                    "The layout is recorded once, from the invoke on, for a second and a half (mouse=$mouse)."
                foreach ($point in 'a-anchor-captured', 'b-refresh-finished', 'c-offset-settled', 'd-assertion') {
                    Assert-True ($pass.Hosted -match "RefreshGeometry\[$point\]: Offset=35964; Extent=72000; ViewportDip=72; Row=10,136 1300x72; List=10,100 1300x72; Focused=Id=FocusStub; Scrolls=ContainerInventory/ScrollViewer:Viewport=1319x72") `
                        "Pass trace is missing or wrong for $point (mouse=$mouse): $($pass.Hosted)"
                }
                Assert-True ($pass.Hosted -notmatch 'e1-after-failure') 'Failure-only samples ran on a passing case.'
                Assert-True ($pass.Hosted -match 'ContainersPageViewport:Viewport=915x569') 'The page scroll metrics are missing.'
                $edge = Invoke-Case 1.0 $mouse
                Assert-True ($null -eq $edge.Error) 'A 1.0 DIP delta stays inside the exact tolerance.'
                $over = Invoke-Case 1.5 $mouse
                Assert-True ($null -ne $over.Error) 'A 1.5 DIP drift must still fail.'

                $drift = Invoke-Case 64 $mouse -SleepOffsets 36028, 36028, 36040, 36040, 36040
                Assert-True ($null -ne $drift.Error -and $drift.Error -match 'lost scroll offset, focus, or selection\.') `
                    "A +64 drift must fail (mouse=$mouse): $($drift.Error)"
                Assert-True ($drift.Slept.Count -eq 5 -and (($drift.Slept | Measure-Object -Sum).Sum -eq 2000)) 'Failure samples must be five 400 ms steps.'
                $messages = @{
                    'a-anchor-captured' = 'Offset=35964; Extent=72000; ViewportDip=72; Row=10,136 1300x72'
                    'b-refresh-finished' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'c-offset-settled' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'd-assertion' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e1-after-failure' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e2-after-failure' = 'Offset=36028; Extent=72000; ViewportDip=72; Row=10,72 1300x72'
                    'e3-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                    'e4-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                    'e5-after-failure' = 'Offset=36040; Extent=72000; ViewportDip=72; Row=10,60 1300x72'
                }
                foreach ($point in $messages.Keys) {
                    Assert-True ($drift.Error.Contains("RefreshGeometry[$point]: $($messages[$point]); List=10,100 1300x72; Focused=")) `
                        "Failure message lacks sample $point with its numbers: $($drift.Error)"
                }

                foreach ($negative in @(
                        (Invoke-Case -64 $mouse), (Invoke-Case 0 $mouse -FocusAfter $false),
                        (Invoke-Case 0 $mouse -SelectedAfter $false))) {
                    Assert-True ($null -ne $negative.Error) 'A negative delta, lost focus or lost selection must fail.'
                    Assert-True ($negative.Slept.Count -eq 5) 'Every clipped failure records the extra samples.'
                }
            }

            # The row sits at top=136 before the refresh. Passing needs a measured extent delta equal to the offset
            # delta and an unmoved anchor row; everything else keeps failing.
            foreach ($mouse in $true, $false) {
                $d7 = Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136
                Assert-True ($null -eq $d7.Error) "The D7 shape (offset +64, extent +64, row unchanged) must pass (mouse=$mouse): $($d7.Error)"
                Assert-True ($d7.Slept.Count -eq 0) 'The extent-compensated pass must not sleep.'
                Assert-True ($d7.Hosted -match 'refresh kept the anchored row in place \(offset delta 64 equals extent delta 64') `
                    "The compensated pass must record the measured deltas: $($d7.Hosted)"
                Assert-True ($d7.Hosted -match 'RefreshGeometry\[d-assertion\]: Offset=36028; Extent=72064;') 'The trace must show the new extent.'
                $shrink = Invoke-Case -64 $mouse -ExtentDrift -64 -RowTopAfter 136
                Assert-True ($null -eq $shrink.Error) "Equal negative offset and extent deltas with an unmoved row must pass: $($shrink.Error)"
                $edge = Invoke-Case 64 $mouse -ExtentDrift 65 -RowTopAfter 137
                Assert-True ($null -eq $edge.Error) "Deltas and row edges exactly 1 DIP apart are inside the tolerance: $($edge.Error)"

                $failures = [ordered]@{
                    'offset +64, extent unchanged (old symptom)' = (Invoke-Case 64 $mouse -RowTopAfter 136)
                    'offset and extent +64 but the row moved 2 px' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 138)
                    'row moved 1.5 px' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 137.5)
                    'row moved 3.5 px' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 139.5)
                    'row shifted 2 px sideways' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -RowLeftAfter 12)
                    'row top moved 2 px down, clipped bottom fixed' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 138 -RowHeightAfter 70)
                    'row left moved 2 px, right fixed' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -RowLeftAfter 12 -RowWidthAfter 1298)
                    'row left edge fixed but 2 px wider' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -RowWidthAfter 1302)
                    'row top edge fixed but 2 px taller' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -RowHeightAfter 74)
                    'extent unreadable after the refresh' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -DropExtentAfter $true)
                    'extent +64 but offset +32' = (Invoke-Case 32 $mouse -ExtentDrift 64 -RowTopAfter 136)
                    'extent +66 but offset +64' = (Invoke-Case 64 $mouse -ExtentDrift 66 -RowTopAfter 136)
                    'offset and extent equal and negative but the row moved' = (Invoke-Case -64 $mouse -ExtentDrift -64 -RowTopAfter 140)
                    'D7 shape with lost focus' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -FocusAfter $false)
                    'D7 shape with lost selection' = (Invoke-Case 64 $mouse -ExtentDrift 64 -RowTopAfter 136 -SelectedAfter $false)
                }
                foreach ($name in $failures.Keys) {
                    Assert-True ($null -ne $failures[$name].Error -and $failures[$name].Error -match 'lost scroll offset, focus, or selection\. Geometry trace: ') `
                        "Must fail with the geometry trace (mouse=$mouse): $name"
                    Assert-True ($failures[$name].Slept.Count -eq 5) "Failure samples must still run: $name"
                }
            }

            $plainCompensated = Invoke-Case 64 $true -Clipped $false -ExtentDrift 64 -RowTopAfter 136
            Assert-True ($null -ne $plainCompensated.Error -and $plainCompensated.Slept.Count -eq 5) `
                'A variant without measured row bounds must keep the strict offset check even when the extent moved.'

            # Every list says what moved when it fails, not only the clipped anchor: the readings before and after the refresh,
            # the five samples after the verdict, and the timeline of what changed while the refresh ran.
            $plain = Invoke-Case 64 $true -Clipped $false
            Assert-True ($null -ne $plain.Error -and $plain.Error -match 'lost scroll offset, focus, or selection\. Geometry trace: ') `
                'The non-clipped variant keeps the exact check and says what moved.'
            foreach ($point in 'a2-before-invoke', 'b-refresh-finished', 'c-offset-settled', 'd-assertion', 'e1-after-failure', 'e5-after-failure') {
                Assert-True ($plain.Error.Contains("RefreshGeometry[$point]: Offset=")) "The non-clipped failure lacks the reading $point."
            }
            Assert-True ($plain.Error.Contains('RefreshGeometry[a2-before-invoke]: Offset=35964;')) 'The reading before the refresh shows the offset before it.'
            Assert-True ($plain.Error.Contains('RefreshGeometry[d-assertion]: Offset=36028;')) 'The reading at the verdict shows the offset after it.'
            Assert-True ($plain.Error -notmatch 'RefreshGeometry\[a-anchor-captured\]') 'The anchor is read where it is set, for the clipped variant only.'
            Assert-True ($plain.Slept.Count -eq 5) 'The non-clipped failure samples five times, after the verdict.'
            $plainPass = Invoke-Case 0 $true -Clipped $false
            Assert-True ($null -eq $plainPass.Error -and $plainPass.Hosted -notmatch 'RefreshGeometry') `
                'The non-clipped passing variant must not trace.'
            Assert-True ($plainPass.Slept.Count -eq 0) 'The non-clipped passing variant must not sample.'
            Assert-True ($plainPass.Timelines.Count -eq 1) 'The non-clipped passing variant records the layout once and prints nothing of it.'
            """);

        Assert.True(run.ExitCode == 0,
            $"Refresh retention geometry trace behavior failed: {run.Output}\n{run.Error}");
        // A failure says whether the list changed its height while its offset moved, and what changed while the refresh ran.
        Assert.Contains(
            "RefreshRetentionMoved; Label=Containers mouse; ListBefore=72; ListAfter=72; OffsetMoved=64",
            run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "RefreshRetentionTimeline; Label=Containers mouse; +0ms Frame=735x531; List=72; Refresh=off",
            run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "RefreshRetentionTimeline; Label=Containers mouse; +120ms Frame=735x531; List=72; Refresh=on",
            run.Error, StringComparison.Ordinal);
    }
}
