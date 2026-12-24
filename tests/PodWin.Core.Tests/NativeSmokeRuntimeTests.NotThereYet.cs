namespace PodWin.Core.Tests;

// A wait asks again when what it looks for is not there yet. The hosted run of -Volumes at 100% text failed once with "You
// cannot call a method on a null-valued expression" in Find-DescendantByExactName: the result bar is gone for a moment while
// the page replaces it, and the check of a result asked the missing bar for its title.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task FindDescendantByExactNameAnswersNothingForARootThatIsNotThereYetAndStillThrowsOtherFailures()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Find-DescendantByExactName", "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            class FakeRoot {
                [object] $Child
                [object] $Failure
                [int] $Asked
                [object] FindFirst($scope, $condition) {
                    $this.Asked++
                    if ($this.Failure) { throw $this.Failure }
                    return $this.Child
                }
            }
            $child = [pscustomobject]@{ Name = 'found' }
            $root = [FakeRoot]::new(); $root.Child = $child
            $withoutChild = [FakeRoot]::new()
            $stale = [FakeRoot]::new(); $stale.Failure = [System.Windows.Automation.ElementNotAvailableException]::new()
            $broken = [FakeRoot]::new(); $broken.Failure = [System.InvalidOperationException]::new('the tree is broken')

            # No root: nothing, so that a wait that holds the answer of By-Id keeps waiting.
            $forNull = @(try { Find-DescendantByExactName $null 'x' } catch { "threw: $($_.Exception.Message)" })
            Assert-True ($forNull.Count -eq 0) "A root that is not there yet must answer nothing, got: $forNull"
            # A pipeline that filters with the helper sees no match, not an error.
            $matched = @(@($null, $root, $withoutChild) | Where-Object { Find-DescendantByExactName $_ 'x' })
            Assert-True ($matched.Count -eq 1 -and [object]::ReferenceEquals($matched[0], $root)) 'Only the root with the descendant may match.'
            Assert-True ([object]::ReferenceEquals((Find-DescendantByExactName $root 'x'), $child)) 'A root with the descendant must return it.'
            Assert-True ($null -eq (Find-DescendantByExactName $withoutChild 'x')) 'A root without the descendant must answer nothing.'
            # A root that was replaced since it was found has no such descendant yet either.
            $forStale = @(try { Find-DescendantByExactName $stale 'x' } catch { "threw: $($_.Exception.Message)" })
            Assert-True ($forStale.Count -eq 0) "A root that was replaced must answer nothing, got: $forStale"
            Assert-True ($stale.Asked -eq 1) 'A root that was replaced is asked once.'
            # Any other failure is a fault of the harness or of the page, and stays one.
            $forBroken = try { Find-DescendantByExactName $broken 'x'; 'no failure' } catch { $_.Exception.Message }
            Assert-True ($forBroken -ceq 'the tree is broken') "Any other failure must be thrown, got: $forBroken"
            """);

        Assert.True(run.ExitCode == 0,
            $"Find-DescendantByExactName does not treat a root that is not there as not yet: {run.Output}\n{run.Error}");
    }

    // The bar of a result is gone for a moment while the page replaces it. The wait of the old check, the result text and its
    // refresh button on screen together, asks again, and says what it waited for when the bar never comes back.
    [Fact]
    public async Task TheOldResultCheckWaitsWhileItsBarIsReplacedAndTimesOutInItsOwnWordsWhenTheBarNeverComes()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OperationOutcome", "Set-OutcomeSeen", "Find-DescendantByExactName", "Test-UiElementUnavailable"],
            """
            Add-Type -AssemblyName WindowsBase
            function Write-Host { }
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # A bar with a title, a message and its refresh button, all whole in the view. After the check has chosen its
            # path, the bar is missing for the first probes of the wait that reads its parts.
            $script:probes = 0
            $script:missing = 0
            $script:choseAPath = $false
            function New-Element([double] $Top, [double] $Bottom) {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    IsOffscreen = $false; BoundingRectangle = [System.Windows.Rect]::new(0, $Top, 400, $Bottom - $Top) } }
            }
            $script:title = New-Element 100 160
            $script:message = New-Element 160 220
            $script:refresh = New-Element 230 290
            class FakeBar {
                [hashtable] $Parts
                [object] FindFirst($scope, $condition) { return $this.Parts[[string] $condition.Value] }
            }
            $script:bar = [FakeBar]::new()
            function Reset-Page([int] $Missing, [bool] $PartsPresent = $true) {
                $script:probes = 0
                $script:missing = $Missing
                $script:choseAPath = $false
                $script:timeouts = @()
                $script:bar.Parts = if ($PartsPresent) { @{ T = $script:title; M = $script:message } } else { @{} }
            }
            function By-Id([string] $Id) {
                if ($Id -eq 'VolumesOutcomeRefresh') { return $script:refresh }
                if (-not $script:choseAPath) { return $script:bar }
                $script:probes++
                if ($script:probes -le $script:missing) { return $null }
                $script:bar
            }
            function Test-ElementText($Element, [string] $Text) { $null -ne $Element }
            function Test-OutcomeSeverity($Bar, [string] $Severity) { $null -ne $Bar }
            function Get-OutcomeFramingNow($Framing) { $script:choseAPath = $true; 'Legacy' }
            function Get-NativeScale { [pscustomobject]@{ Text = 2.0; Rasterization = 1.0 } }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
                [pscustomobject]@{ Element = $Element; Rect = [System.Windows.Rect]::new(0, 0, 1000, 600); Viewers = @() }
            }
            # Typed like the real one: a missing viewport can't be handed to it.
            function Test-VisibleBounds($Element, [System.Windows.Rect] $ViewportRect, [switch] $UseRoundingTolerance) {
                if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
                $bounds = $Element.Current.BoundingRectangle
                $bounds.Width -gt 0 -and $bounds.Height -gt 0 -and $bounds.Left -ge $ViewportRect.Left -and
                    $bounds.Top -ge $ViewportRect.Top -and $bounds.Right -le $ViewportRect.Right -and
                    $bounds.Bottom -le $ViewportRect.Bottom
            }
            # Four probes at the most, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 4; $probe++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Write-OutcomeLegacyTimeout([string] $Id, [string] $Label, $Seen, [double] $Raster) { $script:timeouts += $Label }
            function Try-Outcome {
                try { Assert-OperationOutcome 'VolumesOutcome' 'Warning' 'T' 'M' 'volume Delete with a failed refresh' -OffersRefresh; 'passed' }
                catch { $_.Exception.Message }
            }
            $expectedTimeout = 'Timed out waiting for the volume Delete with a failed refresh result text and its refresh button on screen together.'

            # The bar is missing for two probes and then it is there: the wait asks again, and the result passes.
            Reset-Page 2
            $replaced = Try-Outcome
            Assert-True ($replaced -ceq 'passed') "A bar that is replaced for a moment must be waited for, got: $replaced"
            Assert-True ($script:probes -ge 3) "The wait must ask again after the bar was missing; it asked $($script:probes) time(s)."
            Assert-True ($script:timeouts.Count -eq 0) 'A bar that came back is no timeout.'

            # The bar never comes back: a timeout that says what was waited for, not a null-valued expression or a failed conversion.
            Reset-Page 100
            $gone = Try-Outcome
            Assert-True ($gone -ceq $expectedTimeout) "A bar that never comes back must time out in its own words, got: $gone"
            Assert-True ($script:timeouts.Count -eq 1) 'The timeout of a bar that never came back is reported once.'

            # The bar is there and its text is not: the same timeout, so the wait still fails for what it is there to fail for.
            Reset-Page 0 $false
            $withoutText = Try-Outcome
            Assert-True ($withoutText -ceq $expectedTimeout) "A bar without its text must time out, got: $withoutText"
            """);

        Assert.True(run.ExitCode == 0,
            $"The old check of a result does not wait for a bar that is replaced: {run.Output}\n{run.Error}");
    }

    // The wait of Close-StackedRow ends when the labels of a row are gone from the tree. The finder answers nothing for a row that
    // the page has replaced, as it does for a root that is not there yet, so that wait passed on a row that was no longer there.
    // The row itself is asked first, with a call: Windows PowerShell gives nothing for a property that fails, so the
    // Current.AutomationId of a row that is not available is $null and no error. A row that is not available is not drawn closed,
    // and the wait asks again.
    [Fact]
    public async Task AStackedRowThatIsNotAvailableIsNotDrawnClosedAndTheWaitAsksAgain()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Close-StackedRow", "Find-DescendantByExactName", "Test-UiElementUnavailable"],
            """
            function Assert-True([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

            # UI Automation throws when a row that the page has replaced is asked for something. Windows PowerShell gives nothing for
            # a property that throws, so $row.Current.AutomationId of such a row is $null and no exception, and only a call fails.
            # The row is a type whose Current has a property that throws and whose calls throw, as the real element does. At each
            # look of a wait it is in the state that its Plan lists for that look, and in the last listed state for every look
            # after it: Stale (the page has replaced it, so UI Automation says that it is not available), Open (its labels are in
            # the tree), Closed (they are gone) or Broken (a fault that is not about availability).
            Add-Type -TypeDefinition @'
            public sealed class FakeStackedRow
            {
                public string[] Plan = new string[0];
                public int Look;
                public System.Exception NotAvailable;
                public sealed class Information
                {
                    private readonly FakeStackedRow row;
                    public Information(FakeStackedRow row) { this.row = row; }
                    public string AutomationId { get { row.State(); return "row"; } }
                }
                public sealed class Found { public string Name; }
                private string State()
                {
                    string state = Plan[System.Math.Min(Look, Plan.Length - 1)];
                    if (state == "Stale") { throw NotAvailable; }
                    if (state == "Broken") { throw new System.InvalidOperationException("the tree is broken"); }
                    return state;
                }
                public Information Current { get { return new Information(this); } }
                public object GetCurrentPropertyValue(object property) { State(); return "row"; }
                public Found FindFirst(object scope, object condition)
                {
                    if (State() != "Open") { return null; }
                    return new Found { Name = (string) condition.GetType().GetProperty("Value").GetValue(condition, null) };
                }
            }
            '@
            $row = [FakeStackedRow]::new()
            $row.NotAvailable = [System.Windows.Automation.ElementNotAvailableException]::new()
            $script:endedAt = -1
            function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) { 'more' }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) { & $Find }
            function Set-StackedRowExpanded($Row, [string] $MorePrefix, [bool] $Expanded, [string] $Label) { }
            # Six looks at the most, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($look = 0; $look -lt 6; $look++) {
                    $row.Look = $look
                    $result = & $Condition
                    if ($result) { $script:endedAt = $look; return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Try-Close([string[]] $Plan) {
                $row.Plan = $Plan
                $script:endedAt = -1
                try { Close-StackedRow $row 'VolumesRowMore_' @('Driver', 'Scope') 'Volumes'; 'closed' } catch { $_.Exception.Message }
            }
            $timedOut = 'Timed out waiting for Volumes stacked row to be drawn closed again.'

            # The labels are in the tree for two looks and then they are gone: the row is drawn closed at the third look. Labels that
            # stay are not closed.
            Assert-True ((Try-Close @('Open', 'Open', 'Closed')) -ceq 'closed') 'A row whose labels are gone must be drawn closed.'
            Assert-True ($script:endedAt -eq 2) "The wait must end at the look that finds the labels gone, and it ended at $($script:endedAt)."
            Assert-True ((Try-Close @('Open')) -ceq $timedOut) 'A row whose labels stay must not be drawn closed.'

            # The page replaces the row. While UI Automation says that it is not available it has no labels to find, which is not
            # the same as having none: the wait asks again, and it ends when the row is there and its labels are gone.
            Assert-True ((Try-Close @('Stale', 'Stale', 'Open', 'Closed')) -ceq 'closed') 'A row that is back and drawn closed must pass.'
            Assert-True ($script:endedAt -eq 3) "A row that is not available is not drawn closed: the wait ended at look $($script:endedAt), not at 3."
            # A row that never comes back is not drawn closed, and the wait says what it waited for.
            $gone = Try-Close @('Stale')
            Assert-True ($gone -ceq $timedOut) "A row that is not available must time out in its own words, got: $gone"

            # Any other failure is a fault of the harness or of the page, and stays one.
            $broken = Try-Close @('Broken')
            Assert-True ($broken -like '*the tree is broken*') "Any other failure must be thrown, got: $broken"
            """);

        Assert.True(run.ExitCode == 0,
            $"A stacked row that is not available counts as drawn closed: {run.Output}\n{run.Error}");
    }
}
