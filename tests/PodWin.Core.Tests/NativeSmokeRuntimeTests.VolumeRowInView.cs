using System.Text.Json;

namespace PodWin.Core.Tests;

// At 200% text in the smallest window the Volumes list shows hardly more than one row, so the second row is in the list with none
// of it in view. UI Automation still lists it with its cells, but its buttons are offscreen or not there yet, and the in-use
// deletion guard of -Volumes -PseudoLocale called a method on the button that it did not find (the hosted run of 4507de07: "You
// cannot call a method on a null-valued expression"). The step scrolls to the row, as a person does, and then to its actions.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheActionsOfAVolumeRowThatTheListHoldsOutOfViewAreFoundAfterTheRowAndTheButtonWereScrolledTo()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Show-VolumeRowActions", "Test-UiElementUnavailable"],
            """
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($attempt = 0; $attempt -lt 4; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                throw "Timed out waiting for $Description."
            }
            function By-Id([string] $Id) {
                if ($Id -cne 'VolumeInventory') { throw "Unexpected id $Id." }
                [pscustomobject]@{ Id = $Id }
            }
            function Find-RowByTextAnywhere($List, [string] $RowText) {
                @($script:o.Rows | Where-Object { $_.Text -ceq $RowText }) | Select-Object -First 1
            }
            # A row that was never drawn has no buttons, and the button of a row that is out of view is offscreen.
            function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
                if ($Prefix -cne 'VolumesRowActions_') { throw "Unexpected prefix $Prefix." }
                if ($Root.Realized -and ($IncludeOffscreen -or -not $Root.Button.Offscreen)) { $Root.Button }
            }
            # The real one scrolls the list until the element is whole in view. The fake says what it got.
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $element = & $Find
                if (-not $element) { throw "Timed out waiting for $Description." }
                $script:log.Add("in-view:$($element.Id)|offscreen=$($element.Offscreen)$(if ($PreserveFocus) { '|focus-kept' })")
                $element
            }
            function New-Row([string] $Text, [bool] $Realized, [bool] $ButtonOffscreen) {
                $row = [pscustomobject]@{
                    Text = $Text; Realized = $Realized
                    Button = [pscustomobject]@{ Id = "VolumesRowActions_$Text"; Offscreen = $ButtonOffscreen }
                }
                $row | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    $script:attempts++
                    if ($script:o.FirstCallFails -and $script:attempts -eq 1) {
                        throw [System.Windows.Automation.ElementNotAvailableException]::new()
                    }
                    if ($script:o.CallFails) { throw [System.InvalidOperationException]::new('The row broke.') }
                    $scroller = [pscustomobject]@{ Owner = $this }
                    $scroller | Add-Member ScriptMethod ScrollIntoView {
                        $script:log.Add("scroll:$($this.Owner.Text)")
                        $this.Owner.Realized = $true
                    }
                    $scroller
                }
                $row
            }
            function Try-Actions([hashtable] $Case) {
                $script:o = @{ FirstCallFails = $false; CallFails = $false }
                foreach ($key in $Case.Keys) { $script:o[$key] = $Case[$key] }
                $script:attempts = 0
                $script:log.Clear()
                $found = ''
                $failure = ''
                try { $found = (Show-VolumeRowActions 'smoke-volume-001').Id } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Found = $found; Failure = $failure; Log = @($script:log) }
            }
            [pscustomobject]@{
                OutOfView = Try-Actions @{ Rows = @((New-Row 'smoke-volume' $true $false), (New-Row 'smoke-volume-001' $false $true)) }
                InView = Try-Actions @{ Rows = @((New-Row 'smoke-volume-001' $true $false)) }
                NoSuchRow = Try-Actions @{ Rows = @((New-Row 'smoke-volume' $true $false)) }
                RowGoneForAMoment = Try-Actions @{ Rows = @((New-Row 'smoke-volume-001' $true $true)); FirstCallFails = $true }
                OtherFailure = Try-Actions @{ Rows = @((New-Row 'smoke-volume-001' $true $true)); CallFails = $true }
            } | ConvertTo-Json -Depth 5 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The volume actions run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string Found(string name) => result.GetProperty(name).GetProperty("Found").GetString()!;
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(e => e.GetString()!).ToArray();

        // The row is scrolled to first, and then the button of that row is scrolled to and is the answer, with the focus kept.
        Assert.Equal("VolumesRowActions_smoke-volume-001", Found("OutOfView"));
        Assert.Equal(["scroll:smoke-volume-001", "in-view:VolumesRowActions_smoke-volume-001|offscreen=True|focus-kept"], Log("OutOfView"));
        Assert.Equal("VolumesRowActions_smoke-volume-001", Found("InView"));

        // A row that is not there is a timeout that names it. A row that went for a moment is asked again, and a failure
        // that is not about that is not hidden.
        Assert.Equal("Timed out waiting for the volume row smoke-volume-001, scrolled to.", Failure("NoSuchRow"));
        Assert.Equal("VolumesRowActions_smoke-volume-001", Found("RowGoneForAMoment"));
        Assert.Contains("The row broke.", Failure("OtherFailure"), StringComparison.Ordinal);
        Assert.DoesNotContain("Timed out", Failure("OtherFailure"), StringComparison.Ordinal);
    }

    // The deletion guard asks for the actions of the in-use row through that step, in the phase that names it.
    [Fact]
    public void TheInUseDeletionGuardGetsTheActionsOfItsRowThroughTheStepThatScrollsToThem()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");

        var phase = journey.IndexOf("$script:phase = 'in-use volume deletion guard'", StringComparison.Ordinal);
        Assert.True(phase >= 0, "the journey has the phase of the in-use deletion guard");
        var actions = journey.IndexOf("$usedActions = Show-VolumeRowActions 'smoke-volume-001'", phase, StringComparison.Ordinal);
        Assert.True(actions > phase, "the guard gets the actions of the in-use row through the step that scrolls to them");
        var invoke = journey.IndexOf("$usedActions.GetCurrentPattern(", actions, StringComparison.Ordinal);
        Assert.True(invoke > actions, "the guard invokes the actions after it got them");
        Assert.DoesNotContain("Find-DescendantByIdPrefix $usedVolume", journey, StringComparison.Ordinal);
    }
}
