namespace PodWin.Core.Tests;

// -DialogGeometry clears the selection of a container and waits for the container list to use the room that the selection area
// leaves. It waited for the list to grow, and the hosted run at 200% text in the smallest window failed: the list is one row
// high there (92 DIP, a row of 92 DIP) before and after, because the page has no room to give it, so nothing could grow. The
// check now asks that the list is not lower than before, that the space of the area is free, and that the list is taller or,
// at larger text only, had no room to use. At 100% text the list must still grow, as it did. The next hosted run at 200% text
// stopped one step later: the selected row is 92 DIP high and the same row without its selection is 90, so the list of one
// row is 92 before the clear and 90 after it. A list that follows its row is not lower. It is lower when it cuts a row or lost
// more than its rows lost. These tests run the real functions against a fake page.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheContainerListMustBeTallerOrHaveNeededNoRoomWhenTheSelectionAreaCloses()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ContainerListFit", "Test-ContainerListUsesTheClosedArea", "Assert-ContainerListAfterSelectionClears",
                "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Write-Host { $script:log.Add(($args -join ' ')) }
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # The container list and its selection area, as the page shows them. While the area is open the list is BeforeHeight
            # high; after the clear it is AfterHeight high, once it has gone through Settling, one value for each look of a wait.
            # The parts of the area are gone after the clear, except the one that Stays. Text is the text scale of the page. It is
            # 2 unless a case says otherwise: only at larger text can a list have no room to use, and the cases that look for
            # another fault (lower, scrolling, moving) need that exception on, or they would fail for the wrong reason. Row is
            # the height of the row while the area is open, and RowAfter the height of the same row after the clear, which is
            # Row when a case does not say.
            $script:cleared = $false
            $script:state = $null
            $script:calls = @()
            $script:clock = 0
            function New-State([hashtable] $Overrides = @{}) {
                $state = @{
                    BeforeHeight = 140.0; AfterHeight = 260.0; BeforeWidth = 800.0; AfterWidth = 800.0; Row = 72.0; RowAfter = $null
                    ScrollsBefore = $false; ScrollsAfter = $false; Stays = ''; Settling = @(); Text = 2.0
                }
                foreach ($key in $Overrides.Keys) { $state[$key] = $Overrides[$key] }
                $script:cleared = $false
                $script:calls = @()
                $script:clock = 0
                $script:log.Clear()
                $script:state = [pscustomobject] $state
            }
            function Get-ListSize {
                $state = $script:state
                if (-not $script:cleared) { return @($state.BeforeWidth, $state.BeforeHeight) }
                if ($script:clock -lt @($state.Settling).Count) { return @($state.AfterWidth, $state.Settling[$script:clock]) }
                @($state.AfterWidth, $state.AfterHeight)
            }
            # UI Automation: the percent of the content that the viewport shows, 100 when nothing scrolls.
            function Get-ViewSize {
                $scrolls = if ($script:cleared) { $script:state.ScrollsAfter } else { $script:state.ScrollsBefore }
                if ($scrolls) { 60.0 } else { 100.0 }
            }
            function New-Row {
                $height = if ($script:cleared -and $null -ne $script:state.RowAfter) { $script:state.RowAfter } else { $script:state.Row }
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 300, 800, $height) } }
            }
            function By-Id([string] $Id) {
                if ($Id -eq 'ContainerInventory') {
                    $size = Get-ListSize
                    $list = [pscustomobject]@{ Current = [pscustomobject]@{
                        BoundingRectangle = [System.Windows.Rect]::new(0, 300, $size[0], $size[1]) } }
                    $list | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value {
                        param($Pattern, [ref] $Out)
                        $Out.Value = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalViewSize = (Get-ViewSize) } }
                        $true
                    }
                    return $list
                }
                if ($Id -in 'ContainerInspectorName', 'ContainerSelectionCount', 'ContainerSelectionViewport') {
                    $open = (-not $script:cleared) -and $Id -ne 'ContainerSelectionCount'
                    if ($open -or ($script:cleared -and $Id -eq $script:state.Stays)) {
                        return [pscustomobject]@{ Current = [pscustomobject]@{} }
                    }
                }
            }
            function Get-ListItems($List) { @(New-Row) }
            function Get-NativeScale { [pscustomobject]@{ Text = $script:state.Text } }
            function Invoke-Button([string] $Id) { $script:calls += $Id; if ($Id -eq 'ContainerClearSelection') { $script:cleared = $true } }
            # Six looks at the most, one step of the page each, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 6; $probe++) {
                    $script:clock = $probe
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Try-Clear([string] $Arrangement = 'Narrow') {
                try { Assert-ContainerListAfterSelectionClears 'Light' $Arrangement; 'passed' } catch { $_.Exception.Message }
            }
            $tooRoomy = 'Timed out waiting for container inventory to use the room of the Narrow selection pane after it collapses.'

            # 100% text in the smallest window: there is room, so the list grows when the area closes, as it did.
            New-State @{ Text = 1.0; BeforeHeight = 140; AfterHeight = 260 }
            Assert-True ((Try-Clear) -ceq 'passed') 'A list that grows when the area closes must pass.'
            Assert-True ($script:calls -contains 'ContainerClearSelection') 'The selection is cleared by its own button.'
            $measured = 'MEASURED: container list after the Narrow selection area closed (Light): before=800x140, after=800x260; rows=72 -> 72; grew=True; had no room=False.'
            Assert-True (@($script:log | Where-Object { $_ -ceq $measured }).Count -eq 1) "The measurement is written: $($script:log -join ' | ')"

            # 200% text in the smallest window: the list is one row high, 92 DIP, before and after. The page has no room to give it.
            New-State @{ BeforeHeight = 92; AfterHeight = 92; Row = 92 }
            Assert-True ((Try-Clear) -ceq 'passed') 'A list that shows its only row in the least room that the page gives must pass at 200% text.'
            # A pixel of rounding either way is no change.
            New-State @{ BeforeHeight = 184.4; AfterHeight = 183.6; Row = 184 }
            Assert-True ((Try-Clear) -ceq 'passed') 'A pixel of rounding is no change.'
            # The same list at 100% text: having no room to use is an exception for larger text only, so a list that does not grow fails.
            New-State @{ Text = 1.0; BeforeHeight = 92; AfterHeight = 92; Row = 92 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that shows its only row and does not grow must fail at 100% text.'
            Assert-True ($script:log.Count -eq 0) 'No measurement is written for a list that failed.'

            # The selected row is a little higher than the same row without its selection (92 and 90 DIP at 200% text), and the list
            # of one row follows it: 92 before the clear and 90 after it. Only its row made it lower, so it is not lower, and it had
            # no room to use. This is what the hosted run at 200% text in the smallest window showed.
            New-State @{ BeforeHeight = 92; AfterHeight = 90; Row = 92; RowAfter = 90 }
            Assert-True ((Try-Clear) -ceq 'passed') 'A list of one row that follows its row when the row gets lower must pass at 200% text.'
            $measured = 'MEASURED: container list after the Narrow selection area closed (Light): before=800x92, after=800x90; rows=92 -> 90; grew=False; had no room=True.'
            Assert-True (@($script:log | Where-Object { $_ -ceq $measured }).Count -eq 1) "The rows after the clear are written: $($script:log -join ' | ')"
            # At 100% text the list must grow: a list that only follows its row has not used the room that the area left.
            New-State @{ Text = 1.0; BeforeHeight = 92; AfterHeight = 90; Row = 92; RowAfter = 90 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list of one row that does not grow must fail at 100% text, also when its row got lower.'
            # Whatever the rows did, the list shows them whole and is lower by no more than they are.
            New-State @{ BeforeHeight = 92; AfterHeight = 90; Row = 92; RowAfter = 92 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that is lower while its row is not must fail.'
            New-State @{ BeforeHeight = 92; AfterHeight = 80; Row = 92; RowAfter = 90 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that is lower than its row cuts the row and must fail.'
            New-State @{ BeforeHeight = 92; AfterHeight = 90; Row = 92; RowAfter = 90; ScrollsAfter = $true }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that scrolls after the clear shows only a part of its rows and must fail, also when its row got lower.'
            New-State @{ BeforeHeight = 140; AfterHeight = 100; Row = 92; RowAfter = 90 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that lost more than its rows lost must fail.'
            New-State @{ BeforeHeight = 92; AfterHeight = 90; Row = 92; RowAfter = 94 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that is lower while its row got higher must fail.'
            # A list with room beyond its rows must grow, also when it is lower by no more than its rows are.
            New-State @{ BeforeHeight = 140; AfterHeight = 138; Row = 92; RowAfter = 90 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list with room beyond its rows must grow, also when its row got lower.'
            # The scroll pattern can say that a list shows all its rows when it does not, so the list must also be as high as them.
            New-State @{ BeforeHeight = 80; AfterHeight = 70; Row = 92; RowAfter = 80 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that is lower than its rows cuts them, whatever the scroll pattern says.'

            # The app is wrong: the room that the area leaves is not given to the list. That fails at every text size, also when the
            # list has room beyond its row.
            foreach ($text in 1.0, 2.0) {
                New-State @{ Text = $text; BeforeHeight = 140; AfterHeight = 140 }
                Assert-True ((Try-Clear) -ceq $tooRoomy) "A list that has room and does not grow must fail at text scale $text."
                Assert-True ($script:log.Count -eq 0) 'No measurement is written for a list that failed.'
                # Room beyond its row is room that the list must use.
                New-State @{ Text = $text; BeforeHeight = 100; AfterHeight = 100; Row = 72 }
                Assert-True ((Try-Clear) -ceq $tooRoomy) "A list with room beyond its row must grow at text scale $text."
            }

            # The list is lower after the area closes.
            New-State @{ BeforeHeight = 92; AfterHeight = 70; Row = 92 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that gets lower must fail.'
            New-State @{ BeforeHeight = 260; AfterHeight = 200 }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that gets lower must fail also when it was tall.'

            # A list that scrolls shows only a part of its rows, so staying as high as before is not enough.
            New-State @{ BeforeHeight = 92; AfterHeight = 92; Row = 92; ScrollsBefore = $true; ScrollsAfter = $true }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that scrolls must grow.'
            New-State @{ BeforeHeight = 92; AfterHeight = 92; Row = 92; ScrollsBefore = $false; ScrollsAfter = $true }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that shows all its rows before and only a part after must fail.'

            # A part of the selection area stays: the space is not free.
            foreach ($stays in 'ContainerInspectorName', 'ContainerSelectionCount', 'ContainerSelectionViewport') {
                New-State @{ BeforeHeight = 92; AfterHeight = 92; Row = 92; Stays = $stays }
                Assert-True ((Try-Clear) -ceq 'Timed out waiting for selection pane collapsed after clear.') "$stays must be gone."
            }

            # The list is read when it holds still. One that is lower a moment later fails, also when its first look was fine, and
            # one that is still growing passes when it stops.
            New-State @{ BeforeHeight = 92; AfterHeight = 80; Row = 72; Settling = @(92, 92) }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that gets lower a moment later must fail.'
            New-State @{ BeforeHeight = 92; AfterHeight = 70; Row = 92; Settling = @(92) }
            Assert-True ((Try-Clear) -ceq $tooRoomy) 'A list that was fine at its first look and gets lower must fail.'
            New-State @{ BeforeHeight = 140; AfterHeight = 260; Settling = @(140, 200) }
            Assert-True ((Try-Clear) -ceq 'passed') 'A list that is still growing is read when it holds still.'

            # The Wide arrangement: the list is wider when the area beside it has gone, and a list that is not wider fails.
            $wideWords = 'Timed out waiting for container inventory to widen after the Wide selection pane collapses.'
            New-State @{ BeforeWidth = 800; AfterWidth = 1100; BeforeHeight = 92; AfterHeight = 92; Row = 92 }
            Assert-True ((Try-Clear 'Wide') -ceq 'passed') 'A list that is wider must pass.'
            New-State @{ BeforeWidth = 800; AfterWidth = 800; BeforeHeight = 92; AfterHeight = 92; Row = 92 }
            Assert-True ((Try-Clear 'Wide') -ceq $wideWords) 'A list that is not wider must fail, whatever its height.'
            """);

        Assert.True(run.ExitCode == 0, $"The list after the selection area closed was judged wrongly: {run.Output}\n{run.Error}");
        // A failure says what it saw: both sizes, the height of the rows, and what the list did.
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x140; After=800x140; RowsHeight=72; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=False; HadNoRoom=False",
            run.Error, StringComparison.Ordinal);
        // At 100% text a list that shows its only row and doesn't grow fails: having no room to use is an exception for larger text only.
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x92; After=800x92; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=False; HadNoRoom=False",
            run.Error, StringComparison.Ordinal);
        // The rows after the clear are part of what a failure says. A list that follows its row is not lower (Smaller=False), and
        // a list that is lower while its row is not is (Smaller=True).
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x92; After=800x90; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=False; HadNoRoom=False; RowsHeightAfter=90",
            run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x92; After=800x90; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=True; HadNoRoom=True; RowsHeightAfter=92",
            run.Error, StringComparison.Ordinal);
        // Each part of "follows its rows" decides: a list that lost more than its rows lost, a list that scrolls after the clear,
        // and a list that is lower than its rows are all lower, whatever else is true of them.
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x140; After=800x100; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=True; HadNoRoom=False; RowsHeightAfter=90",
            run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x92; After=800x90; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=False; Grew=False; Smaller=True; HadNoRoom=False; RowsHeightAfter=90",
            run.Error, StringComparison.Ordinal);
        Assert.Contains(
            "ContainerListAfterClearFailed; Theme=Light; Arrangement=Narrow; Before=800x80; After=800x70; RowsHeight=92; " +
            "ShowedAllRowsBefore=True; ShowsAllRowsAfter=True; Grew=False; Smaller=True; HadNoRoom=True; RowsHeightAfter=80",
            run.Error, StringComparison.Ordinal);
    }

    // The step stands where the clear used to be, after View logs closed and before the check of the cleared row, and the wait for
    // growth that failed at 200% text is gone from it.
    [Fact]
    public void TheDialogGeometryJourneyClearsTheSelectionThroughTheCheckOfTheListAndNotThroughAWaitForGrowth()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-DialogGeometryJourney {");
        AssertOrdered(journey,
        [
            "Close-Dialog 'View logs' 'ContainerInspectorLogs' -GoneId 'ContainerDetailsTabs'",
            "$script:phase = \"$theme clear selection\"",
            "Assert-ContainerListAfterSelectionClears $theme $selectionArrangement",
            "$null = & $assertContainerRowFit 'Cleared' $theme",
        ], "the dialog geometry journey");
        Assert.DoesNotContain("grow taller", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("listBeforeClear", journey, StringComparison.Ordinal);
        Assert.DoesNotContain("grow taller",
            FunctionBody(source, "function Assert-ContainerListAfterSelectionClears("), StringComparison.Ordinal);
    }
}
