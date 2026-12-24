namespace PodWin.Core.Tests;

// The harness step for the focus and the state line after Stop or the end of a log stream (#342, #330). The step runs only in
// the VM and on the hosted runners. Here it runs in PowerShell against fake elements, with the real functions of the harness.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheLogRevealVerdictCountsTheFocusedButtonFirstAndLetsTheStateScrollOnlyWhenBothCouldNotFit()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LogRevealVerdict"],
            """
            foreach ($follow in $true, $false) {
                foreach ($state in $true, $false) {
                    foreach ($fit in $true, $false) {
                        "follow=$follow;state=$state;fit=$fit=" + (Get-LogRevealVerdict $follow $state $fit)
                    }
                }
            }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var verdicts = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.LastIndexOf('=')], line => line[(line.LastIndexOf('=') + 1)..]);
        Assert.Equal(8, verdicts.Count);
        // The focused button must always be in view, whatever the state line does.
        foreach (var state in new[] { "True", "False" })
            foreach (var fit in new[] { "True", "False" })
                Assert.Equal("FollowNotInView", verdicts[$"follow=False;state={state};fit={fit}"]);
        Assert.Equal("Ok", verdicts["follow=True;state=True;fit=True"]);
        Assert.Equal("Ok", verdicts["follow=True;state=True;fit=False"]);
        // A state line out of view counts against the app when both fit, and only when they could not does the button win.
        Assert.Equal("StateNotInViewAlthoughBothFit", verdicts["follow=True;state=False;fit=True"]);
        Assert.Equal("ScrollToState", verdicts["follow=True;state=False;fit=False"]);
    }

    [Fact]
    public async Task TheFollowAndStateCheckFailsForTheReportedBugAndScrollsToTheStateOnlyWhenBothCouldNotFit()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LogRevealVerdict", "Get-LogRevealFacts", "Assert-LogFollowAndStateInView", "Test-RectInside",
                "Throw-LogTimerFailure"],
            """
            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 1
            $script:elements = @{}
            $script:viewport = [System.Windows.Rect]::new(0, 100, 560, 280)
            $script:scrolled = 0
            $script:notes = [System.Collections.ArrayList]::new()
            function By-Id([string] $Id) { $script:elements[$Id] }
            function Get-ViewportChain($Element) { [pscustomobject]@{ Element = $Element; Rect = $script:viewport; Viewers = @() } }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) { $script:scrolled++ }
            function Write-Host { [void] $script:notes.Add(($args -join ' ')) }
            function Item([System.Windows.Rect] $Bounds, [bool] $Offscreen = $false) {
                [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $Bounds; IsOffscreen = $Offscreen } }
            }
            function Try-Case([string] $Name, $Follow, $State) {
                $script:elements = @{ ContainerLogsFollow = $Follow; ContainerLogsState = $State }
                $script:scrolled = 0
                $script:notes.Clear()
                try {
                    Assert-LogFollowAndStateInView 'Log following stopped' $Name *> $null
                    "$Name=passed;scrolled=$($script:scrolled);notes=$($script:notes.Count)"
                }
                catch { "$Name=failed;scrolled=$($script:scrolled)" }
            }
            $followInView = Item ([System.Windows.Rect]::new(0, 120, 120, 64))

            # What the app does now: both are in view.
            Try-Case 'both-in-view' $followInView (Item ([System.Windows.Rect]::new(136, 120, 300, 64)))
            # The reported bug at 200% text: the dialog stayed scrolled, so the focused button and the state are out of view.
            Try-Case 'neither-in-view' (Item ([System.Windows.Rect]::new(0, -90, 120, 64)) $true) (Item ([System.Windows.Rect]::new(136, -90, 300, 64)) $true)
            # The button inside the bounds of the viewport is not enough when Windows says that it is offscreen.
            Try-Case 'follow-offscreen-flag' (Item ([System.Windows.Rect]::new(0, 120, 120, 64)) $true) (Item ([System.Windows.Rect]::new(136, 120, 300, 64)))
            # The button is in view and the state line is not, although the two fit together: the app should have shown it.
            Try-Case 'state-out-although-both-fit' $followInView (Item ([System.Windows.Rect]::new(136, 330, 300, 64)))
            # The two could not fit together: the button stays in view, and the script scrolls to the state once and says so.
            Try-Case 'cannot-fit-together' $followInView (Item ([System.Windows.Rect]::new(136, 500, 300, 64)) $true)
            # Bounds that Windows does not give prove nothing about fitting, and the state is out of view: the same fallback.
            Try-Case 'state-without-bounds' $followInView (Item ([System.Windows.Rect]::Empty) $true)
            # Nothing found at all is a failure, not a pass.
            Try-Case 'no-elements' $null $null
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal("passed;scrolled=0;notes=0", results["both-in-view"]);
        Assert.Equal("failed;scrolled=0", results["neither-in-view"]);
        Assert.Equal("failed;scrolled=0", results["follow-offscreen-flag"]);
        Assert.Equal("failed;scrolled=0", results["state-out-although-both-fit"]);
        Assert.Equal("passed;scrolled=1;notes=1", results["cannot-fit-together"]);
        Assert.Equal("passed;scrolled=1;notes=1", results["state-without-bounds"]);
        Assert.Equal("failed;scrolled=0", results["no-elements"]);
        // Each failure says why, in the line that the log keeps, and the fallback says that it scrolled.
        var errors = run.Error.ReplaceLineEndings("\n");
        Assert.Contains("LogRevealFailed; Step=neither-in-view; Verdict=FollowNotInView;", errors, StringComparison.Ordinal);
        Assert.Contains("LogRevealFailed; Step=follow-offscreen-flag; Verdict=FollowNotInView;", errors, StringComparison.Ordinal);
        Assert.Contains("LogRevealFailed; Step=state-out-although-both-fit; Verdict=StateNotInViewAlthoughBothFit;", errors, StringComparison.Ordinal);
        Assert.Contains("LogTimerFailed; Step=state-out-although-both-fit; Reason=StateNotInViewAlthoughBothFit;", errors, StringComparison.Ordinal);
        Assert.Contains("LogTimerFailed; Step=no-elements; Reason=FactsMissing;", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Step=both-in-view", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("Step=cannot-fit-together", errors, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStoppedAndEndedStatesAskForTheFocusedButtonAndTheStateLineInViewAndNoCheckGotWeaker()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var stopped = FunctionBody(source, "function Wait-ContainerLogStoppedStatus(");
        var assert = FunctionBody(source, "function Assert-LogFollowAndStateInView(");
        var facts = FunctionBody(source, "function Get-LogRevealFacts {");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");

        // The state text is waited for, and the view of it is asked outside the try, so its failure keeps its own reason.
        Assert.Contains("By-Id 'ContainerLogsState'", stopped, StringComparison.Ordinal);
        Assert.Contains("Read-ElementText $status", stopped, StringComparison.Ordinal);
        Assert.Matches(
            @"catch \{ \$status = \$null \}\s+if \(\$status\) \{[^}]*Assert-LogFollowAndStateInView 'Log following stopped' \$Step\s+return \$status",
            stopped);
        Assert.Contains("Throw-LogTimerFailure $Step 'StoppedStateMissing'", stopped, StringComparison.Ordinal);
        // The same step follows the natural end, after the focus has been asked for.
        Assert.Matches(
            @"Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after natural stream end'\s+" +
            @"Assert-LogFollowAndStateInView 'Log stream ended' ""NaturalEnd-\$opening""",
            details);
        // Both elements are measured against their own viewports, and a flag of Windows that says offscreen counts.
        Assert.Contains("$follow.Current.IsOffscreen", facts, StringComparison.Ordinal);
        Assert.Contains("$state.Current.IsOffscreen", facts, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $followBounds $followChain.Rect", facts, StringComparison.Ordinal);
        Assert.Contains("Test-RectInside $stateBounds $stateChain.Rect", facts, StringComparison.Ordinal);
        // Without the app's scroll nothing in the script scrolls first, and the one scroll says so.
        Assert.True(assert.IndexOf("Get-LogRevealFacts", StringComparison.Ordinal)
            < assert.IndexOf("Wait-InViewport", StringComparison.Ordinal));
        Assert.Contains("the script scrolls to the state once", assert, StringComparison.Ordinal);
        Assert.Contains("-PreserveFocus", assert, StringComparison.Ordinal);
        Assert.Contains("Throw-LogTimerFailure $Step $verdict", assert, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(assert, "Wait-InViewport"));
        // The wait is bounded like every other wait of the script.
        Assert.Contains("AddSeconds($TimeoutSeconds)", assert, StringComparison.Ordinal);
    }
}
