using System.Text.Json;

namespace PodWin.Core.Tests;

// A status line waits 400 ms after its text changes before it says it, and it has a timer and queued callbacks of its own for
// that time. PodWin can be closed in that time, and a callback that runs after the window is gone ends the process with an
// error (see the tests of the close after a result). The harness closes PodWin at the end of every scenario and requires exit
// code zero, so a scenario that ends right after a status line changed checks it. These tests run the real harness functions
// against fakes: the order is forced here, and the VM run shows the app.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task MarkingAStatusLineStartsTheClockThatTheCloseReads()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Set-StatusLineChanged"],
            """
            $before = Get-Variable -Name StatusLineChangedAt -Scope Script -ErrorAction SilentlyContinue
            Set-StatusLineChanged
            $first = $script:StatusLineChangedAt
            Start-Sleep -Milliseconds 30
            Set-StatusLineChanged
            $second = $script:StatusLineChangedAt
            [pscustomobject]@{
                NoClockBefore = ($null -eq $before)
                Started = ($first -is [System.Diagnostics.Stopwatch] -and $first.IsRunning)
                # Every mark starts the clock again, so that it counts from the last change.
                StartedAgain = (-not [object]::ReferenceEquals($first, $second) -and $second.IsRunning)
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The clock check failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("NoClockBefore").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Started").GetBoolean());
        Assert.True(document.RootElement.GetProperty("StartedAgain").GetBoolean());
    }

    // The clock is read right before the close request, with the one for the last result, and what it says is written after
    // the exit was checked: a pass on a clean exit, and a measurement on a failure, before the cleanup kills what is left.
    [Fact]
    public void TheNormalCloseSaysHowLongAfterTheLastStatusLineChangeItCame()
    {
        // Without its comments, so that a line that is commented out is not found.
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var finalizer = source[source.LastIndexOf("finally {\n    if (Get-Variable closeWithDialogWatchdog", StringComparison.Ordinal)..];

        var read = finalizer.IndexOf("Get-Variable -Name StatusLineChangedAt -Scope Script -ErrorAction SilentlyContinue", StringComparison.Ordinal);
        var request = finalizer.IndexOf("$process.CloseMainWindow()", StringComparison.Ordinal);
        Assert.True(read > 0 && request > read, "the time since the last status line change is read before the close is requested");
        Assert.Contains("$closeAfterStatusLineMs = $null\n        $closeAfterResultMs = $null\n        try {", finalizer, StringComparison.Ordinal);
        Assert.Contains(
            "$closeAfterStatusLineMs = if ($statusLineChanged -and $statusLineChanged.Value) { [long] $statusLineChanged.Value.ElapsedMilliseconds } else { $null }",
            finalizer, StringComparison.Ordinal);
        Assert.Contains(
            "                $closeAfterStatusLineText = Get-CloseAfterStatusLineText $closeAfterStatusLineMs $true\n" +
            "                if ($closeAfterStatusLineText) { Write-Host $closeAfterStatusLineText }",
            finalizer, StringComparison.Ordinal);
        var failure = finalizer.IndexOf("[Console]::Error.WriteLine((Get-NativeSmokeExitFailureText $_ $process))", StringComparison.Ordinal);
        Assert.True(failure > 0);
        var measured = finalizer.IndexOf(
            "$closeAfterStatusLineText = Get-CloseAfterStatusLineText $closeAfterStatusLineMs $false", StringComparison.Ordinal);
        Assert.True(measured > failure && measured < finalizer.IndexOf("Stop-Process -Id $process.Id -Force", StringComparison.Ordinal));
    }

    // The Create journey makes the PodWin session and leaves it running, so closing PodWin asks to release it. Nothing answered
    // the dialog, and the run ended in "Native smoke left a top-level window or crash dialog after close; HasExited=False"
    // (the hosted run of 54acb2ea, all four variants of -Volumes at 100%). The close answers it, like the other scenarios that
    // hold an owned session, and only then waits for the exit.
    [Fact]
    public void TheVolumesScenarioAnswersTheExitConsentOfTheSessionThatItMadeBeforeItWaitsForTheExit()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var finalizer = source[source.LastIndexOf("finally {\n    if (Get-Variable closeWithDialogWatchdog", StringComparison.Ordinal)..];

        var request = finalizer.IndexOf("$process.CloseMainWindow()", StringComparison.Ordinal);
        var branch = finalizer.IndexOf("elseif ($Volumes) {", request, StringComparison.Ordinal);
        var wait = finalizer.IndexOf("$process.WaitForExit($TimeoutSeconds * 1000)", branch, StringComparison.Ordinal);
        Assert.True(request > 0 && branch > request && wait > branch,
            "the close of the Volumes scenario answers the exit consent after it asked for the close and before it waits for the exit");

        var answer = finalizer[branch..wait];
        Assert.Matches(@"Get-ExpectedUiText \(\s*Get-ResourceValue 'OwnedSessionExitTitle'\)", answer);
        Assert.Contains("Wait-ForUi { Visible-Name $exitTitle } 'owned-session exit consent'", answer, StringComparison.Ordinal);
        Assert.Contains("Invoke-Button 'PrimaryButton'", answer, StringComparison.Ordinal);
        // The journey does make that session, through the session flyout.
        Assert.Contains("Connect-VolumesOwnedSession", FunctionBody(source, "function Assert-VolumesJourney {"), StringComparison.Ordinal);
    }

    // The Volumes journey ends with the check that clears the filter, which changes the count line once more: the close comes
    // while that line waits. Nothing that takes time comes between the check and the end of the journey but the stop of the
    // listener, so the deleted volume is looked for before the filter is typed.
    [Fact]
    public void TheVolumesScenarioEndsWithTheFilterCheckThatClearsTheFilterWhileTheCountLineWaits()
    {
        // Without its comments: a check that is commented out does nothing, and the comment that opens the next harness part
        // follows the last function of this one.
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var journey = FunctionBody(source, "function Assert-VolumesJourney {");

        var refreshed = journey.IndexOf(
            "Assert-VolumesResultSpeaksAlone 'the Volumes lines after the result refreshed the list'", StringComparison.Ordinal);
        var deleted = journey.IndexOf("throw 'The deleted volume is still listed after the refresh.'", refreshed, StringComparison.Ordinal);
        var filter = journey.IndexOf(
            "Assert-FilterCountAnnouncedOnce 'VolumesSearch' 'no-such-volume' 'VolumesInventoryCount'", deleted, StringComparison.Ordinal);
        Assert.True(refreshed > 0 && deleted > refreshed && filter > deleted);

        // The check is the last thing the scenario does, and the function ends right after the listener stops.
        Assert.EndsWith(
            "'the Volumes count that a filter changed while the result is open'\n    }\n    finally {\n        Stop-LiveRegionListener\n    }\n}",
            journey[filter..].TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(journey, @"Assert-FilterCountAnnouncedOnce 'VolumesSearch'"));

        // The check marks the status line before it clears the filter.
        var check = FunctionBody(source, "function Assert-FilterCountAnnouncedOnce(");
        var announced = check.IndexOf("Assert-LiveRegionAnnouncedOnce $CountId", StringComparison.Ordinal);
        var marked = check.IndexOf("    Set-StatusLineChanged\n", announced, StringComparison.Ordinal);
        var cleared = check.IndexOf("    Set-UiValue $FilterId '' \"$Description cleared filter\"", marked, StringComparison.Ordinal);
        Assert.True(announced > 0 && marked > announced && cleared > marked);
    }
}
