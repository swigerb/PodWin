namespace PodWin.Core.Tests;

// Assert-PinnedInventory scrolls an inventory list to its midpoint and checks the row nearest the middle. In -Volumes -PseudoLocale
// at 200% text in the smallest window the list is 121 DIP high and a stacked row is 102 DIP, so at the midpoint (offset 1,979.5 of
// 3,959) the list cuts both rows it shows at the edge. UI Automation reports only the part of a row that shows, so the check took a
// row for whole, its name was there, its identifier (the second line, which the edge cuts off) was not, and the stacked row
// "did not expose its Identifier". The app shows the identifier in that row. A person scrolls the row into view before they read it,
// and so does the check. These tests run the real functions against a fake list that reports what UI Automation reports.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task ThePinnedInventoryScrollsTheRowNearestTheMiddleIntoViewBeforeItsCellsAreAsked()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-PinnedInventory", "Show-InventoryRowWhole", "Test-StackedRowsExpected", "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Write-Host { $script:log.Add(($args -join ' ')) }

            # The list is at 0, 300 and ListHeight DIP high; it holds 40 rows of RowHeight DIP and is scrolled by $script:offset. The
            # fake reports what UI Automation reports: the part of a row that shows, and a row that is wholly outside as offscreen.
            # A scroll can re-realize a row, and then the element that was found before it is no longer available: it is found again
            # by its identifier. A row without an identifier can't be found again, so it stays as it is.
            $script:page = $null
            $script:offset = 0.0
            $script:epoch = 0
            $script:calls = @()
            $script:noIds = $false
            $script:scrollFails = $false
            $script:scale = [pscustomobject]@{ Text = 2.0; Rasterization = 1.0 }
            function Get-Extent { $script:page.Rows * $script:page.RowHeight }
            function Get-RowRect([int] $Index) {
                $top = $Index * $script:page.RowHeight - $script:offset
                $visibleTop = [Math]::Max($top, 0.0)
                $visibleBottom = [Math]::Min($top + $script:page.RowHeight, $script:page.ListHeight)
                if ($visibleBottom -le $visibleTop) { return $null }
                [System.Windows.Rect]::new(0, 300 + $visibleTop, $script:page.Width, $visibleBottom - $visibleTop)
            }
            function Test-RowWhole([int] $Index) {
                $top = $Index * $script:page.RowHeight - $script:offset
                $top -ge -0.01 -and $top + $script:page.RowHeight -le $script:page.ListHeight + 0.01
            }
            function New-Row([int] $Index) {
                $rect = Get-RowRect $Index
                $id = if ($script:noIds) { '' } else { "VolumesRow_$Index" }
                $row = [pscustomobject]@{ Index = $Index; Epoch = $(if ($script:noIds) { -1 } else { $script:epoch })
                    State = [pscustomobject]@{
                        AutomationId = $id; IsOffscreen = ($null -eq $rect)
                        BoundingRectangle = if ($rect) { $rect } else { [System.Windows.Rect]::Empty } } }
                $row | Add-Member -MemberType ScriptProperty -Name Current -Value {
                    if ($this.Epoch -ne -1 -and $this.Epoch -ne $script:epoch) { throw [System.Windows.Automation.ElementNotAvailableException]::new() }
                    $this.State
                }
                $row
            }
            function New-List {
                $list = [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = 'VolumeInventory'
                    BoundingRectangle = [System.Windows.Rect]::new(0, 300, $script:page.Width, $script:page.ListHeight) } }
                $list | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value {
                    param($Pattern)
                    $scroll = [pscustomobject]@{ Current = [pscustomobject]@{ VerticallyScrollable = $true } }
                    $scroll | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value {
                        param($Horizontal, $Vertical)
                        $script:offset = $Vertical / 100.0 * ((Get-Extent) - $script:page.ListHeight)
                        $script:epoch++
                    }
                    $scroll
                }
                $list
            }
            function By-Id([string] $Id) {
                if ($Id -eq 'VolumeInventory') { return (New-List) }
                if ($Id -eq 'VolumeInventoryHeader') { return }
                if ($Id -like 'VolumesRow_*') { return (New-Row ([int] $Id.Substring(11))) }
            }
            function Get-ListItems($List) { @(0..($script:page.Rows - 1) | ForEach-Object { New-Row $_ } | Where-Object { -not $_.Current.IsOffscreen }) }
            function Wait-ForStableOffset([string] $ListId) { }
            function Get-NativeScale { $script:scale }
            # Three looks at the most, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            # The real one takes an element of UI Automation. This one says the same, for an element of the fake page.
            function Test-VisibleBounds($Element, [System.Windows.Rect] $ViewportRect, [switch] $UseRoundingTolerance) {
                if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
                $bounds = $Element.Current.BoundingRectangle
                $bounds.Width -gt 0 -and $bounds.Height -gt 0 -and $bounds.Left -ge $ViewportRect.Left -and $bounds.Top -ge $ViewportRect.Top -and
                    $bounds.Right -le $ViewportRect.Right -and $bounds.Bottom -le $ViewportRect.Bottom
            }
            # ScrollIntoView: the least scrolling that shows the whole row.
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:calls += "scroll:$Description"
                $element = & $Find
                if (-not $element -or $script:scrollFails) {
                    throw "$Description must settle with positive, on-screen bounds wholly inside its viewport."
                }
                $top = $element.Index * $script:page.RowHeight
                $before = $script:offset
                if ($top -lt $script:offset) { $script:offset = $top }
                elseif ($top + $script:page.RowHeight -gt $script:offset + $script:page.ListHeight) {
                    $script:offset = $top + $script:page.RowHeight - $script:page.ListHeight
                }
                if ($script:offset -ne $before) { $script:epoch++ }
                & $Find
            }
            # The cells of a stacked row are on screen only while the whole row is: the edge of the list cuts off the second line.
            function Assert-StackedRow([string] $HeaderId, $List, $Row) {
                $null = $Row.Current.AutomationId
                $script:calls += "stacked:$($Row.Index)"
                if (-not (Test-RowWhole $Row.Index)) { throw "$HeaderId stacked row did not expose its Identifier." }
            }
            function Reset-Page([double] $ListHeight, [double] $RowHeight) {
                $script:page = @{ Rows = 40; RowHeight = $RowHeight; ListHeight = $ListHeight; Width = 787.0 }
                $script:offset = 0.0
                $script:epoch = 0
                $script:calls = @()
                $script:noIds = $false
                $script:scrollFails = $false
                $script:log.Clear()
            }
            function Try-Pinned {
                try { Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'; 'passed' } catch { $_.Exception.Message }
            }
            $cells = 'VolumeInventoryHeader stacked row did not expose its Identifier.'

            # 200% text in the pseudo-locale in the smallest window: the list is 121 DIP and a row 102 DIP. At the midpoint (1,979.5)
            # the list shows 60.5 DIP of two rows and no row whole. The row nearest the middle is scrolled into view before its cells
            # are asked for, and the check passes.
            Reset-Page 121 102
            Assert-True ((Try-Pinned) -ceq 'passed') "A row that the edge of a small list cuts off must be scrolled to: $($script:calls -join ' | ')"
            Assert-True ($script:offset -ne 1979.5) 'The list was scrolled from its midpoint to show the row whole.'
            $order = @($script:calls | ForEach-Object { if ($_ -like 'scroll:*') { 'scroll' } else { 'stacked' } })
            Assert-True (($order -join '>') -ceq 'scroll>stacked') "The row is scrolled to once and then its cells are asked for: $($script:calls -join ' | ')"
            Assert-True ($script:calls[0] -ceq 'scroll:Volumes row nearest the midpoint of the list') "The scroll says what it scrolls to: $($script:calls -join ' | ')"
            Assert-True (@($script:log | Where-Object { $_ -ceq 'PASS: Volumes stacked rows hold their layout at the midpoint of the virtualized list.' }).Count -eq 1) "The pass is written once: $($script:log -join ' | ')"

            # The list is exactly one row high (92 DIP and a row of 92 DIP, as the containers at 200% text), or has room for several.
            Reset-Page 92 92
            Assert-True ((Try-Pinned) -ceq 'passed') 'A list that is one row high must pass.'
            Reset-Page 400 102
            Assert-True ((Try-Pinned) -ceq 'passed') 'A list with room for several rows must pass.'
            # Rows that carry no identifier are scrolled to by the row itself.
            Reset-Page 121 102
            $script:noIds = $true
            Assert-True ((Try-Pinned) -ceq 'passed') 'A row without an identifier must be scrolled to by the row itself.'
            Assert-True (@($script:calls | Where-Object { $_ -like 'scroll:*' }).Count -eq 1) 'The row is scrolled to once.'

            # A row that can't be scrolled to fails in the words of the scroll, not in the words of a cell.
            Reset-Page 121 102
            $script:scrollFails = $true
            $stuck = Try-Pinned
            Assert-True ($stuck -like '*must settle with positive, on-screen bounds wholly inside its viewport.') "A row that can't be scrolled to must fail: $stuck"
            Assert-True (@($script:calls | Where-Object { $_ -like 'stacked:*' }).Count -eq 0) 'No cell is asked for a row that was not scrolled to.'

            # The fake page shows the failure of the hosted run when the row is not scrolled to: the identifier is out of view.
            function Show-InventoryRowWhole($Row, [string] $Label) { $Row }
            Reset-Page 121 102
            Assert-True ((Try-Pinned) -ceq $cells) 'Without the scroll the row that the edge cuts off has no identifier on screen.'
            """);

        Assert.True(run.ExitCode == 0, $"The row at the midpoint of the pinned inventory was judged wrongly: {run.Output}\n{run.Error}");
    }

    // The pinned inventory takes the row, scrolls it into view and only then passes it on, in both layouts.
    [Fact]
    public void ThePinnedInventoryPassesOnTheRowThatWasScrolledIntoView()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedSourcePath()).ReplaceLineEndings("\n");
        var pinned = FunctionBody(source, "function Assert-PinnedInventory(");
        AssertOrdered(pinned,
        [
            "$midpoint = Wait-ForUi {",
            "$row = Show-InventoryRowWhole $midpoint.Row $Label",
            "Assert-StackedRow $HeaderId $list $row",
            "Assert-InventoryHeaderColumnsAligned $HeaderId $list $row",
        ], "the pinned inventory");
        Assert.DoesNotContain("$row = $midpoint.Row", pinned, StringComparison.Ordinal);
        var show = FunctionBody(source, "function Show-InventoryRowWhole(");
        Assert.Contains("-PreserveFocus", show, StringComparison.Ordinal);
    }
}
