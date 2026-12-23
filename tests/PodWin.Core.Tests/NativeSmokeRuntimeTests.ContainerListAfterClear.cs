namespace PodWin.Core.Tests;

// -DialogGeometry clears the selection of a container and waits for the container list to use the room that the selection area
// leaves. It waited for the list to grow, and the hosted run at 200% text in the smallest window failed: the list is one row
// high there (92 DIP, a row of 92 DIP) before and after, because the page has no room to give it, so nothing could grow. The
// check now asks that the list is not lower than before, that the space of the area is free, and that the list is taller or,
// at larger text only, had no room to use. At 100% text the list must still grow, as it did. These tests run the real
// functions against a fake page.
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
            # another fault (lower, scrolling, moving) need that exception on, or they would fail for the wrong reason.
            $script:cleared = $false
            $script:state = $null
            $script:calls = @()
            $script:clock = 0
            function New-State([hashtable] $Overrides = @{}) {
                $state = @{
                    BeforeHeight = 140.0; AfterHeight = 260.0; BeforeWidth = 800.0; AfterWidth = 800.0; Row = 72.0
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
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 300, 800, $script:state.Row) } }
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
            $measured = 'MEASURED: container list after the Narrow selection area closed (Light): before=800x140, after=800x260; rows=72; grew=True; had no room=False.'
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
