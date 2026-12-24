namespace PodWin.Core.Tests;

// The unknown-usage check of the large inventory compares the heights of different image rows. At 200% text in the smallest
// window the Images list is 148 DIP high and a stacked row is 87 DIP, so it shows one whole row at the most, and the hosted run
// failed with "Not enough visible image rows to prove uniform unknown-usage height". The check now looks at the rows that are
// whole, scrolls the list and looks again, until it has seen two different rows. These tests run the real harness functions
// against a fake list that scrolls, once with a viewer that reports a row that it cuts off by its visible part and once with
// one that reports the whole row, because the harness can't tell which way UI Automation does it.
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] ImageRowHeightFunctions =>
        ["Get-WholeListRows", "Read-StableWholeRows", "Measure-DifferentRowHeights", "Test-UiElementUnavailable"];

    // Rows of 1,000 in a viewport. A row that is out of the viewport is not read, as Get-ListItems reads only rows that are not
    // offscreen. SetScrollPercent moves the offset, unless the list can't scroll.
    private const string imageRowListFakes = """
        Add-Type -AssemblyName WindowsBase
        function Write-Host { }
        function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

        $script:model = $null
        $script:scrolls = @()
        $script:listMissing = 0
        function New-Model([double[]] $Heights, [double] $Viewport, [bool] $Clipped, [bool] $CanScroll, [double] $Offset) {
            $tops = [double[]]::new($Heights.Count)
            $sum = 0.0
            for ($index = 0; $index -lt $Heights.Count; $index++) { $tops[$index] = $sum; $sum += $Heights[$index] }
            $script:scrolls = @()
            $script:model = [pscustomobject]@{
                Heights = $Heights; Tops = $tops; Extent = $sum; Viewport = $Viewport; Offset = $Offset
                ListTop = 300.0; Clipped = $Clipped; CanScroll = $CanScroll
            }
        }
        function Get-ModelRows {
            $model = $script:model
            for ($index = 0; $index -lt $model.Heights.Count; $index++) {
                $top = $model.Tops[$index]
                $bottom = $top + $model.Heights[$index]
                if ($bottom -le $model.Offset -or $top -ge $model.Offset + $model.Viewport) { continue }
                $shownTop = if ($model.Clipped) { [Math]::Max($top, $model.Offset) } else { $top }
                $shownBottom = if ($model.Clipped) { [Math]::Min($bottom, $model.Offset + $model.Viewport) } else { $bottom }
                [pscustomobject]@{ Current = [pscustomobject]@{
                    AutomationId = "ImagesRow_$index"; IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(
                        0, $model.ListTop + $shownTop - $model.Offset, 800, $shownBottom - $shownTop) } }
            }
        }
        $script:scrollPattern = [pscustomobject]@{}
        $script:scrollPattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value {
            param($Horizontal, $Vertical)
            $script:scrolls += $Vertical
            if ($script:model.CanScroll) {
                $script:model.Offset = $Vertical / 100 * [Math]::Max(0, $script:model.Extent - $script:model.Viewport)
            }
        }
        function By-Id([string] $Id) {
            if ($Id -ne 'ImageInventory') { return }
            if ($script:listMissing -gt 0) { $script:listMissing--; return }
            $list = [pscustomobject]@{ Current = [pscustomobject]@{
                AutomationId = 'ImageInventory'
                BoundingRectangle = [System.Windows.Rect]::new(0, $script:model.ListTop, 800, $script:model.Viewport) } }
            $list | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value { param($Pattern) $script:scrollPattern }
            $list
        }
        function Get-ListItems($List) { @(Get-ModelRows) }
        function Wait-ForStableOffset([string] $ListId) { $script:model.Offset }
        # Three probes at the most, so that a wait that never ends is a timeout and not a hang.
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
            throw "Timed out waiting for $Description."
        }
        function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
            for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
            $null
        }
        # Typed like the real one, for the viewport.
        function Test-VisibleBounds($Element, [System.Windows.Rect] $ViewportRect, [switch] $UseRoundingTolerance) {
            if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
            $bounds = $Element.Current.BoundingRectangle
            $bounds.Width -gt 0 -and $bounds.Height -gt 0 -and $bounds.Left -ge $ViewportRect.Left -and
                $bounds.Top -ge $ViewportRect.Top -and $bounds.Right -le $ViewportRect.Right -and
                $bounds.Bottom -le $ViewportRect.Bottom
        }
        function New-Heights([double] $Row, [int] $Count = 1000) {
            $heights = [double[]]::new($Count)
            for ($index = 0; $index -lt $Count; $index++) { $heights[$index] = $Row }
            , $heights
        }
        function Try-Measure([double[]] $Heights, [double] $Viewport, [bool] $Clipped, [double] $Offset, [bool] $CanScroll = $true) {
            New-Model $Heights $Viewport $Clipped $CanScroll $Offset
            try { Measure-DifferentRowHeights 'ImageInventory' 2 } catch { $_.Exception.Message }
        }
        """;

    [Fact]
    public async Task ASmallListIsScrolledUntilTwoDifferentRowsWereSeenWholeAndNoRowThatIsCutOffIsMeasured()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImageRowHeightFunctions,
            imageRowListFakes + """

            # 200% text in the smallest window: a list of 148 DIP shows one row of 87 DIP whole at the most. Wherever the list is,
            # scrolling finds two different rows. A row that the viewport cuts off has a shorter height in one model and its
            # whole height in the other; either way it is not measured, so every height is the whole one.
            $scrolled = 0
            foreach ($clipped in $true, $false) {
                $rows = New-Heights 87
                foreach ($fraction in 0, 0.2, 0.5, 0.987) {
                    foreach ($shift in 0, 20, 45, 70) {
                        $offset = $fraction * (1000 * 87 - 148) + $shift
                        $result = Try-Measure $rows 148 $clipped $offset
                        Assert-True ($result -isnot [string]) "Clipped=$clipped offset ${offset}: $result"
                        Assert-True (@($result.Heights).Count -ge 2) "Clipped=$clipped offset ${offset}: fewer than two rows."
                        $cutOff = @($result.Heights | Where-Object { $_ -ne 87 })
                        Assert-True ($cutOff.Count -eq 0) "Clipped=$clipped offset ${offset}: a row that was cut off was measured: $($result.Heights -join ', ')"
                        Assert-True (@($result.Rows).Count -ge 1) 'The rows of the last look are returned for the check that follows.'
                        if ($script:scrolls.Count -gt 0) { $scrolled++ }
                    }
                }
            }
            Assert-True ($scrolled -gt 0) 'A list that shows one row at a time must have been scrolled.'

            # Only rows that were seen are measured: two different rows, not one row twice.
            $rows = New-Heights 87
            $result = Try-Measure $rows 148 $true (0.5 * 1000 * 87 + 40)
            Assert-True (@($result.Heights).Count -eq 2) "Two rows are what is asked for, not $(@($result.Heights).Count)."
            """);

        Assert.True(run.ExitCode == 0,
            $"A list that shows one row at a time was not scrolled from row to row: {run.Output}\n{run.Error}");
    }

    [Fact]
    public async Task AListThatShowsTwoRowsAtOnceIsNotScrolledAndAListThatCannotShowTwoRowsWholeFailsWithWhatItSaw()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImageRowHeightFunctions,
            imageRowListFakes + """

            # 100% text at the default window: a list of 174 DIP shows two rows of 56 DIP at once, as it always did. It is not scrolled.
            $result = Try-Measure (New-Heights 56) 174 $true (500 * 56 + 0.0)
            Assert-True ($result -isnot [string] -and $script:scrolls.Count -eq 0 -and $result.Looks -eq 1) "A list that shows two rows at once must not be scrolled: $result"
            Assert-True (@($result.Heights).Count -ge 2) 'Two rows at once are two rows.'

            # One whole row and a list that does not scroll: the check fails, and says how many rows it saw in how many looks.
            New-Model (New-Heights 87) 148 $true $false 40
            $one = try { Measure-DifferentRowHeights 'ImageInventory' 2 } catch { $_.Exception.Message }
            Assert-True ($one -is [string] -and $one -like '*showed 1 different row(s) whole in 9 look(s)*') "One row must not be enough: $one"
            Assert-True ($script:scrolls.Count -eq 8) "A list that does not scroll is scrolled eight times, not $($script:scrolls.Count)."

            # A list so low that no row has room above and below it: no row is whole, and it says so.
            $none = Try-Measure (New-Heights 92) 100 $true 0
            Assert-True ($none -is [string] -and $none -like '*showed 0 different row(s) whole*') "No whole row: $none"

            # The list is missing for a moment: the look waits for it.
            $script:listMissing = 2
            $late = Try-Measure (New-Heights 56) 174 $true 28000
            Assert-True ($late -isnot [string]) "A list that is back after a moment must be read: $late"
            """);

        Assert.True(run.ExitCode == 0, $"The look at a list that shows enough rows, or too few, is wrong: {run.Output}\n{run.Error}");
        Assert.Contains("RowHeightsNotMeasured; List=ImageInventory; Needed=2; Measured=1; Looks=9; Heights=87",
            run.Error, StringComparison.Ordinal);
    }

    // The check fails when a row that can only be reached by scrolling is taller than the one that is whole at the start.
    [Fact]
    public async Task TheUnknownUsageCheckFindsARowOfAnotherHeightThatIsOnlyReachedByScrolling()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [.. ImageRowHeightFunctions, "Assert-CompactUnknownImageUsage"],
            imageRowListFakes + """

            function Get-RowTexts($Row) { throw 'Nothing may be read from a row once the heights differ.' }
            $list = [pscustomobject]@{ Current = [pscustomobject]@{ AutomationId = 'ImageInventory' } }
            function Try-Usage { try { Assert-CompactUnknownImageUsage $list; 'passed' } catch { $_.Exception.Message } }

            foreach ($clipped in $true, $false) {
                # The first 100 rows are 87 DIP, the rest 100 DIP. At the start one row of 87 is whole; the next looks are in the
                # part of 100.
                $heights = New-Heights 87
                for ($index = 100; $index -lt $heights.Count; $index++) { $heights[$index] = 100 }
                New-Model $heights 148 $clipped $true 40
                $mixed = Try-Usage
                Assert-True ($mixed -ceq 'Unknown image usage produced mixed row heights: 87, 100.') "Clipped=${clipped}: rows of 87 and 100 DIP: $mixed"
            }
            """);

        Assert.True(run.ExitCode == 0, $"A row of another height was not found by scrolling: {run.Output}\n{run.Error}");
        Assert.Contains("ImageUsageRowHeightsFailed; Count=2; Heights=87,100", run.Error, StringComparison.Ordinal);
    }

    // What the check does with the row that it measured: it reads the name while the row is closed and whole, opens a stacked row,
    // scrolls to the badge like to a field of the row, and closes the row again.
    [Fact]
    public async Task TheUnknownUsageCheckMeasuresTheNameBeforeTheRowOpensScrollsToTheBadgeAndClosesTheRowAgain()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-CompactUnknownImageUsage"],
            """
            Add-Type -AssemblyName WindowsBase
            function Write-Host { }
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:measured = $null
            $script:stacked = $true
            $script:rowTexts = @('smoke-0123', 'v1', 'unknown')
            $script:badge = $null
            $script:name = $null
            function New-Element([string] $Name, [string] $Help, [double] $Height, [string] $AutomationId = '') {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    Name = $Name; HelpText = $Help; AutomationId = $AutomationId
                    BoundingRectangle = [System.Windows.Rect]::new(0, 0, 100, $Height) } }
            }
            $row = New-Element 'row' '' 87 'ImagesRow_unidentified-123'
            $list = New-Element 'list' '' 148 'ImageInventory'
            function Measure-DifferentRowHeights([string] $ListId, [int] $Count) { $script:log.Add("measure:${ListId}:$Count"); $script:measured }
            function Get-RowTexts($Row) { $script:rowTexts }
            function Find-DescendantByExactName($Root, [string] $Name) { $script:log.Add("name:$Name"); $script:name }
            function Test-StackedRowsExpected([string] $HeaderId, $List) { $script:stacked }
            function Get-StackedRowMap([string] $HeaderId) {
                @{ More = 'ImagesRowMore_'; Labels = @('ImagesColumnCreated.Text', 'ImagesColumnSize.Text', 'ImagesColumnUsage.Text') }
            }
            function Set-StackedRowExpanded($Row, [string] $MorePrefix, [bool] $Expanded, [string] $Label) { $script:log.Add("expand:${MorePrefix}:$Expanded") }
            function Close-StackedRow($Row, [string] $MorePrefix, [string[]] $Labels, [string] $Label) { $script:log.Add("close:$($Labels -join '|')") }
            function Get-ResourceValue([string] $Key) { $Key }
            function Get-ExpectedUiText([string] $Text) { "<$Text>" }
            function By-Id([string] $Id) { if ($Id -eq 'ImagesRow_unidentified-123') { $row } }
            function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
                $script:log.Add("badge:${Prefix}:$([bool] $IncludeOffscreen)")
                $script:badge
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $script:log.Add("scroll:${Description}:$([bool] $PreserveFocus)")
                & $Find
            }
            function Reset-Case([double[]] $Heights, [bool] $Stacked, [double] $NameHeight = 40, [double] $BadgeHeight = 40) {
                $script:log.Clear()
                $script:stacked = $Stacked
                $script:rowTexts = @('smoke-0123', 'v1', 'unknown')
                $script:measured = [pscustomobject]@{ Heights = $Heights; Rows = @($row); Looks = 3 }
                $script:name = New-Element 'smoke-0123' '' $NameHeight
                $script:badge = New-Element 'Usage unknown' 'Image identity could not be resolved unambiguously.' $BadgeHeight 'ImageUsage_unidentified-123'
            }
            function Try-Usage {
                try { Assert-CompactUnknownImageUsage $list; 'passed' } catch { $_.Exception.Message }
            }
            $labels = '<ImagesColumnCreated.Text>|<ImagesColumnSize.Text>|<ImagesColumnUsage.Text>'

            # A stacked row: the name is measured while the row is closed and whole, then the row opens, the badge is scrolled to
            # like a field of the row, and the row closes again with its labels to be gone.
            Reset-Case @(87, 87) $true
            $stacked = Try-Usage
            Assert-True ($stacked -ceq 'passed') "A stacked row with a one-line badge must pass: $stacked"
            $expected = @('measure:ImageInventory:2', 'name:smoke-0123', 'expand:ImagesRowMore_:True',
                'scroll:one compact unknown image usage badge:True', 'badge:ImageUsage_:True', "close:$labels")
            Assert-True (($script:log -join ' > ') -ceq ($expected -join ' > ')) "Steps of a stacked row: $($script:log -join ' > ')"

            # Columns: the badge is in the row, so the row is neither opened nor closed.
            Reset-Case @(56, 56, 56) $false
            $columns = Try-Usage
            Assert-True ($columns -ceq 'passed') "A row with columns and a one-line badge must pass: $columns"
            Assert-True (@($script:log -match '^(expand|close):').Count -eq 0) "Columns must not open a row: $($script:log -join ' > ')"
            Assert-True (@($script:log -match '^scroll:').Count -eq 1) 'The badge is scrolled to once.'

            # Rows of different heights fail before anything is opened. One pixel is still one height.
            Reset-Case @(87, 88.5) $true
            $mixed = Try-Usage
            Assert-True ($mixed -ceq 'Unknown image usage produced mixed row heights: 87, 88.5.') "Mixed heights: $mixed"
            Assert-True (($script:log -join ' > ') -ceq 'measure:ImageInventory:2') "Nothing may be opened for mixed heights: $($script:log -join ' > ')"
            Reset-Case @(87, 88) $true
            Assert-True ((Try-Usage) -ceq 'passed') 'One pixel of difference is one height.'

            # What the badge says and how tall it is.
            Reset-Case @(87, 87) $true
            $script:badge = New-Element 'Usage known' 'Image identity could not be resolved unambiguously.' 40
            Assert-True ((Try-Usage) -ceq "Unknown image usage displayed 'Usage known' instead of 'Usage unknown'.") 'The text of the badge.'
            Reset-Case @(87, 87) $true
            $script:badge = New-Element 'Usage unknown' 'Something else.' 40
            Assert-True ((Try-Usage) -ceq "Unknown image usage help was 'Something else.', expected 'Image identity could not be resolved unambiguously.'.") 'The help of the badge.'
            Reset-Case @(87, 87) $true 40 49
            Assert-True ((Try-Usage) -ceq 'Unknown image usage wrapped beyond one compact text line.') 'A badge that is more than 8 taller than the name wrapped.'
            Reset-Case @(87, 87) $true 40 48
            Assert-True ((Try-Usage) -ceq 'passed') 'A badge that is 8 taller than the name is one line.'

            # A row without a name has nothing to compare the badge with, and is not opened.
            Reset-Case @(87, 87) $true
            $script:rowTexts = @('v1', 'unknown')
            Assert-True ((Try-Usage) -ceq 'The image row ImagesRow_unidentified-123 has no name to compare the usage badge with.') 'A row without a name.'
            Assert-True (@($script:log -match '^expand:').Count -eq 0) 'A row without a name is not opened.'
            """);

        Assert.True(run.ExitCode == 0, $"The unknown-usage check does not do what the journey needs: {run.Output}\n{run.Error}");
    }
}
