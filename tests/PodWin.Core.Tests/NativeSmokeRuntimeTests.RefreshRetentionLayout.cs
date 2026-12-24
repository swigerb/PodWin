namespace PodWin.Core.Tests;

// The hosted runs at 200% text stopped at the unchanged refresh of the Images list: the offset moved by 12 DIP in the default
// window (45900 to 45912) and by 20 DIP in the smallest one (45944 to 45964) while the list kept its height and its extent,
// and the row stayed selected and focused. The final readings are the same as the ones before the refresh, so nothing in them
// says what moved the offset. A failure now says the height of the list before and after, reads the page before and after,
// and records what changed while the refresh ran. These tests run the real functions against a fake page.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ARefreshReadingNamesTheFrameTheScrollersTheRowTheFooterAndTheButton()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RefreshLayoutReading"],
            """
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
            function New-Rect([double] $Left, [double] $Top, [double] $Width, [double] $Height) {
                [pscustomobject]@{ Left = $Left; Top = $Top; Width = $Width; Height = $Height }
            }
            function New-Element([hashtable] $Current) { [pscustomobject]@{ Current = [pscustomobject] $Current } }

            $status = 'NativeSmoke;Reads=8;Frame=735x531;Scrolls=ImagesControlsViewport:Viewport=735x319,Extent=735x371,Offset=0x0,Scrollable=0x52|' +
                'ContentElement:Viewport=246x34,Extent=246x34,Offset=0x0,Scrollable=0x0|' +
                'ImageInventory/ScrollViewer:Viewport=735x200,Extent=735x92000,Offset=0x45912,Scrollable=0x91800|' +
                'EmptyStateViewport:Viewport=0x0,Extent=0x0,Offset=0x0,Scrollable=0x0;Close=Running=False'
            $title = New-Element @{ ItemStatus = $status }
            $list = New-Element @{ BoundingRectangle = New-Rect 793 637 735 200 }
            $row = New-Element @{ BoundingRectangle = New-Rect 793 725 735 92 }
            $footer = New-Element @{ BoundingRectangle = New-Rect 793 1000 735 32 }
            $refresh = New-Element @{ IsEnabled = $true }

            $scrollers = 'ImagesControlsViewport:319@0,ContentElement:34@0,ImageInventory/ScrollViewer:200@45912,EmptyStateViewport:0@0'
            $whole = Get-RefreshLayoutReading $title $list $row $footer $refresh
            Assert-True ($whole -ceq "Frame=735x531; Scrollers=$scrollers; List=200; Row=88..180; Footer=32; Refresh=on") "The reading: $whole"

            # The row is read within the list, so a list that moves in the window does not look like a row that moved.
            $moved = Get-RefreshLayoutReading $title (New-Element @{ BoundingRectangle = New-Rect 793 600 735 200 }) `
                (New-Element @{ BoundingRectangle = New-Rect 793 688.25 735 92 }) $footer $refresh
            Assert-True ($moved -match 'Row=88\.25\.\.180\.25;') "The row is read within the list: $moved"
            $off = Get-RefreshLayoutReading $title $list $row $footer (New-Element @{ IsEnabled = $false })
            Assert-True ($off -match 'Refresh=off$') "The button is off while the refresh runs: $off"

            # A part that is not there reads gone, and a reading never throws.
            $gone = Get-RefreshLayoutReading $title $list $null $null $null
            Assert-True ($gone -ceq "Frame=735x531; Scrollers=$scrollers; List=200; Row=gone; Footer=gone; Refresh=gone") "Gone: $gone"
            $none = Get-RefreshLayoutReading $null $null $null $null $null
            Assert-True ($none -ceq 'Frame=n/a; Scrollers=; List=gone; Row=gone; Footer=gone; Refresh=gone') "Nothing: $none"
            $odd = Get-RefreshLayoutReading 5 'list' 7 'footer' 'refresh'
            Assert-True ($odd -ceq 'Frame=n/a; Scrollers=; List=gone; Row=gone; Footer=gone; Refresh=gone') "Odd elements: $odd"
            """);

        Assert.True(run.ExitCode == 0, $"The reading of the layout was wrong: {run.Output}\n{run.Error}");
    }

    [Fact]
    public async Task TheLayoutTimelineKeepsOnlyWhatChangedAndStopsAtItsLimits()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-RefreshLayoutTimeline"],
            """
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
            $script:now = 0
            $script:tick = 0
            $script:values = @()
            function Start-Sleep { param([int] $Milliseconds) $script:now += $Milliseconds }
            $clock = { $script:now }
            $reader = {
                $script:tick++
                $script:values[[Math]::Min($script:tick - 1, $script:values.Count - 1)]
            }
            function Start-Over([string[]] $Values) { $script:now = 0; $script:tick = 0; $script:values = $Values }

            # A reading is kept when it differs from the one before, with the time at which it was first seen.
            Start-Over @('A', 'A', 'B', 'B', 'C', 'C', 'C')
            $lines = @(Get-RefreshLayoutTimeline $reader 105 15 24 $clock)
            Assert-True (($lines -join '|') -ceq '+0ms A|+30ms B|+60ms C') "Only the changes: $($lines -join '|')"
            Assert-True ($script:tick -eq 7) "One reading for every step of the time: $script:tick"

            # A reading that goes back to an earlier value is a change again.
            Start-Over @('A', 'B', 'A')
            $back = @(Get-RefreshLayoutTimeline $reader 45 15 24 $clock)
            Assert-True (($back -join '|') -ceq '+0ms A|+15ms B|+30ms A') "A change back is kept: $($back -join '|')"

            # A reader that fails is read as unavailable, and it does not throw.
            Start-Over @('x')
            $failing = @(Get-RefreshLayoutTimeline { throw 'the page went away' } 60 15 24 $clock)
            Assert-True (($failing -join '|') -ceq '+0ms unavailable') "A failing reader: $($failing -join '|')"

            # It reads at least once, also when it is given no time.
            Start-Over @('only')
            $once = @(Get-RefreshLayoutTimeline $reader 0 15 24 $clock)
            Assert-True (($once -join '|') -ceq '+0ms only' -and $script:tick -eq 1) "One reading for no time: $($once -join '|') after $script:tick"

            # A page that never holds still fills no more than the lines that it is given.
            Start-Over (1..100 | ForEach-Object { "state $_" })
            $capped = @(Get-RefreshLayoutTimeline $reader 1500 15 2 $clock)
            Assert-True ($capped.Count -eq 2 -and $capped[1] -ceq '+15ms state 2') "Two lines at most: $($capped -join '|')"
            Start-Over (1..100 | ForEach-Object { "state $_" })
            $usual = @(Get-RefreshLayoutTimeline $reader 1500 15 24 $clock)
            Assert-True ($usual.Count -eq 24) "The usual limit is 24 lines: $($usual.Count)"
            """);

        Assert.True(run.ExitCode == 0, $"The timeline of the layout was wrong: {run.Output}\n{run.Error}");
    }

    // The Images list at 200% text, as the two hosted runs read it. The list is 200 DIP high in the default window and 148 in the
    // smallest, and it is the same height after the refresh as before. The page is a fake: one moment of it for every look of
    // the timeline, with the moments that follow the invoke given by each case, and the last one stays. A moment is what the
    // page reported: the frame, the height of the list, its offset, the footer and whether the refresh button is off.
    [Fact]
    public async Task AnImageListThatMovesWhileKeepingItsHeightSaysWhatItReadBeforeAndWhatChangedWhileTheRefreshRan()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [
                "Get-InventoryViewport", "Get-InventoryOffset", "Get-InventoryExtentHeight", "Get-InventoryViewportHeight",
                "Get-RefreshRetentionGeometry", "Get-RefreshAnchorSample", "Get-RefreshLayoutReading",
                "Get-RefreshLayoutTimeline", "Assert-RefreshRetention"
            ],
            """
            $TimeoutSeconds = 10
            $MinimumSize = $false
            $global:State = @{}
            $global:Hosted = @()

            function New-Rect([double] $Left, [double] $Top, [double] $Width, [double] $Height) {
                [pscustomobject]@{ Left = $Left; Top = $Top; Width = $Width; Height = $Height }
            }
            function New-Moment([int] $Frame, [int] $Viewport, [double] $Offset, [int] $Footer = 32, [bool] $RefreshOff = $false) {
                @{ Frame = $Frame; Viewport = $Viewport; Offset = $Offset; Footer = $Footer; RefreshOff = $RefreshOff }
            }
            # Before the invoke the page is the Before moment, while the timeline runs it is the moment of the look, and then the last one.
            function Get-Moment {
                $state = $global:State
                if ($state.Phase -eq 'Before') { return $state.Before }
                $moments = @($state.Moments)
                if ($state.Phase -eq 'Timeline') { return $moments[[Math]::Min($state.Look, $moments.Count - 1)] }
                $moments[$moments.Count - 1]
            }
            function Get-Status {
                $moment = Get-Moment
                $parts = @(
                    ('NativeSmoke;Reads=8;Frame=735x{0};Scrolls=ImagesControlsViewport:Viewport=735x319,Extent=735x371,Offset=0x0,Scrollable=0x52' -f $moment.Frame),
                    'ContentElement:Viewport=246x34,Extent=246x34,Offset=0x0,Scrollable=0x0',
                    ('ImageInventory/ScrollViewer:Viewport=735x{0},Extent=735x92000,Offset=0x{1},Scrollable=0x{2}' -f $moment.Viewport, $moment.Offset, (92000 - $moment.Viewport)),
                    'EmptyStateViewport:Viewport=0x0,Extent=0x0,Offset=0x0,Scrollable=0x0;Close=Running=False')
                $parts -join '|'
            }

            function New-Element([string] $Id, [string] $Name) {
                $current = [pscustomobject]@{ AutomationId = $Id; Name = $Name; IsOffscreen = $false }
                $current | Add-Member -MemberType ScriptProperty -Name IsEnabled -Value { -not (Get-Moment).RefreshOff }
                $current | Add-Member -MemberType ScriptProperty -Name ItemStatus -Value { Get-Status }
                $current | Add-Member -MemberType ScriptProperty -Name BoundingRectangle -Value {
                    $moment = Get-Moment
                    switch ($this.AutomationId) {
                        'ImageInventory' { New-Rect 793 637 735 $moment.Viewport }
                        'SnapshotText' { New-Rect 793 1000 735 $moment.Footer }
                        'ImagesRow_unidentified-500' { New-Rect 793 (637 + 46000 - $moment.Offset) 735 92 }
                        default { New-Rect 793 100 735 40 }
                    }
                }
                $element = [pscustomobject]@{ Current = $current }
                $element | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
                $element | Add-Member -MemberType ScriptMethod -Name SetFocus -Value {}
                $element | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                    param($Pattern)
                    $pattern = [pscustomobject]@{ Current = [pscustomobject]@{ IsSelected = $true } }
                    $pattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value { param($a, $b) }
                    $pattern | Add-Member -MemberType ScriptMethod -Name Select -Value {}
                    $pattern | Add-Member -MemberType ScriptMethod -Name Invoke -Value {
                        $global:State.Phase = 'Timeline'
                        $global:State.Look = 0
                    }
                    $pattern
                }
                $element
            }

            $global:Elements = @{
                PageTitle = New-Element 'PageTitle' 'Images'
                ImageInventory = New-Element 'ImageInventory' 'Images'
                ImagesRefreshButton = New-Element 'ImagesRefreshButton' 'Refresh'
                'ImagesRow_unidentified-500' = New-Element 'ImagesRow_unidentified-500' 'smoke-0500'
                SnapshotText = New-Element 'SnapshotText' 'footer'
            }
            $window = $global:Elements.PageTitle
            function By-Id([string] $Id) { $global:Elements[$Id] }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $result = & $Condition
                if ($result) { $result } else { throw "Timed out waiting for $Description" }
            }
            function Wait-ForStableOffset([string] $ListId) { (Get-Moment).Offset }
            function Get-ListItems($List) { @($global:Elements['ImagesRow_unidentified-500']) }
            function Find-RowByText($List, [string] $RowText) { $global:Elements['ImagesRow_unidentified-500'] }
            function Get-RowTexts($Row) { @('smoke-0500') }
            function Test-VisibleBounds($Element, $Bounds) { $true }
            function Test-FocusOnRow([string] $RowText) { -not ($global:State.FocusLostAfter -and $global:State.Phase -eq 'After') }
            function Test-UiElementUnavailable($Exception) { $false }
            function Assert-Calls($Expected, $Calls) { $global:State.Phase = 'After' }
            function Format-FocusedElementFailureDetails($Element, [switch] $IncludeControlType) { 'Id=FocusStub' }
            function Write-Host { param([Parameter(ValueFromRemainingArguments)] $Text) $global:Hosted += ($Text -join ' ') }
            # The timeline takes one look for every step. The failure samples do not wait.
            function Start-Sleep {
                param([int] $Milliseconds)
                [System.Threading.Thread]::Sleep(1)
                if ($global:State.Phase -eq 'Timeline') { $global:State.Look++ }
            }

            function Invoke-Case([hashtable] $Before, [hashtable[]] $Moments, [bool] $FocusLostAfter = $false) {
                $global:State = @{ Phase = 'Before'; Look = 0; Before = $Before; Moments = $Moments; FocusLostAfter = $FocusLostAfter }
                $global:Hosted = @()
                $original = [Console]::Error
                $captured = [System.IO.StringWriter]::new()
                [Console]::SetError($captured)
                $message = $null
                try {
                    try {
                        # Three hundred milliseconds are many looks for the few moments of a case.
                        Assert-RefreshRetention 'Images' 'ImageInventory' '^smoke-\d{4}$' { By-Id 'ImagesRefreshButton' } `
                            8 'trace' $null $null -TimelineMilliseconds 300
                    }
                    catch { $message = $_.Exception.Message }
                }
                finally { [Console]::SetError($original) }
                [pscustomobject]@{ Message = $message; Reading = $captured.ToString(); Hosted = ($global:Hosted -join "`n") }
            }
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # The default window: the list is 200 DIP high, the row is 8 DIP above the bottom, and the offset moves by 12 while
            # the page shows a footer that is 20 DIP higher for a moment. This is a page that the case made up; what the
            # moments say is what the timeline has to show.
            $before = New-Moment 531 200 45900
            $default = Invoke-Case $before @(
                (New-Moment 531 200 45900 32 $true), (New-Moment 511 180 45912 52 $true), (New-Moment 531 200 45912 32 $false))
            Assert-True ($null -ne $default.Message -and $default.Message -match 'Images unchanged refresh lost scroll offset, focus, or selection\. Geometry trace: ') `
                "The Images list that moved must fail with the trace: $($default.Message)"
            $reading = $default.Reading
            Assert-True ($reading.Contains('Images retention failed; Expected offset=45900; Actual offset=45912; Row=smoke-0500; Selected=True;')) "The offsets: $reading"
            # The list is as high after the refresh as before it: the move is not the move of a lower list.
            Assert-True ($reading.Contains('RefreshRetentionMoved; Label=Images; ListBefore=200; ListAfter=200; OffsetMoved=12')) "The heights: $reading"
            $scrollers = 'ImagesControlsViewport:319@0,ContentElement:34@0,ImageInventory/ScrollViewer:'
            $lines = @($reading -split "`r?`n" | Where-Object { $_ -like 'RefreshRetentionTimeline; Label=Images; +*' })
            Assert-True ($lines.Count -eq 3) "One line for each change while the refresh ran: $($lines -join ' | ')"
            Assert-True ($lines[0] -match "^RefreshRetentionTimeline; Label=Images; \+\d+ms Frame=735x531; Scrollers=$([regex]::Escape($scrollers))200@45900,EmptyStateViewport:0@0; List=200; Row=100\.\.192; Footer=32; Refresh=off$") "First: $($lines[0])"
            Assert-True ($lines[1] -match "Frame=735x511; Scrollers=$([regex]::Escape($scrollers))180@45912,EmptyStateViewport:0@0; List=180; Row=88\.\.180; Footer=52; Refresh=off$") "Second: $($lines[1])"
            Assert-True ($lines[2] -match "Frame=735x531; Scrollers=$([regex]::Escape($scrollers))200@45912,EmptyStateViewport:0@0; List=200; Row=88\.\.180; Footer=32; Refresh=on$") "Third: $($lines[2])"
            foreach ($point in 'a2-before-invoke', 'b-refresh-finished', 'c-offset-settled', 'd-assertion', 'e1-after-failure', 'e5-after-failure') {
                Assert-True ($default.Message.Contains("RefreshGeometry[$point]: Offset=")) "The reading $point is missing: $($default.Message)"
            }
            Assert-True ($default.Message.Contains('RefreshGeometry[a2-before-invoke]: Offset=45900; Extent=92000; ViewportDip=200; Row=793,737 735x92;')) "Before: $($default.Message)"
            Assert-True ($default.Message.Contains('RefreshGeometry[d-assertion]: Offset=45912; Extent=92000; ViewportDip=200; Row=793,725 735x92;')) "After: $($default.Message)"

            # The smallest window: the list is 148 DIP high, the row is flush with the bottom, and the offset moves by 20.
            $smallest = Invoke-Case (New-Moment 371 148 45944) @(
                (New-Moment 371 148 45944 32 $true), (New-Moment 351 128 45964 52 $true), (New-Moment 371 148 45964 32 $false))
            Assert-True ($null -ne $smallest.Message) 'The smallest window must fail as well.'
            Assert-True ($smallest.Reading.Contains('Actual offset=45964;') -and
                $smallest.Reading.Contains('RefreshRetentionMoved; Label=Images; ListBefore=148; ListAfter=148; OffsetMoved=20')) "The smallest: $($smallest.Reading)"

            # A list that holds its place passes, and says nothing: no reading, no timeline.
            $holds = Invoke-Case $before @((New-Moment 531 200 45900 32 $true), (New-Moment 531 200 45900 32 $false))
            Assert-True ($null -eq $holds.Message) "An unchanged offset passes: $($holds.Message)"
            Assert-True ($holds.Reading -eq '') "A pass prints no reading: $($holds.Reading)"
            Assert-True ($holds.Hosted -notmatch 'RefreshGeometry|Timeline') "A pass prints no trace: $($holds.Hosted)"
            # The tolerance of one DIP stays; two DIP is a move.
            $one = Invoke-Case $before @((New-Moment 531 200 45901 32 $false))
            Assert-True ($null -eq $one.Message) "One DIP is inside the tolerance: $($one.Message)"
            $two = Invoke-Case $before @((New-Moment 531 200 45902 32 $false))
            Assert-True ($null -ne $two.Message) 'Two DIP must fail.'

            # When the list changed its height as well, the line says what it was before and after. The row also lost its focus, so
            # that this case fails whatever the check makes of an offset that moved with the height of its list.
            $lower = Invoke-Case $before @((New-Moment 531 200 45900 32 $true), (New-Moment 531 180 45912 32 $false)) -FocusLostAfter $true
            Assert-True ($null -ne $lower.Message) 'A row that lost its focus must fail.'
            Assert-True ($lower.Reading.Contains('RefreshRetentionMoved; Label=Images; ListBefore=200; ListAfter=180; OffsetMoved=12')) "The lower list: $($lower.Reading)"
            Assert-True ($lower.Reading.Contains('FocusOnRow=False')) "The lost focus: $($lower.Reading)"
            """);

        Assert.True(run.ExitCode == 0,
            $"The failed refresh retention of an Images list did not say what it read: {run.Output}\n{run.Error}");
    }
}
