using System.Text.Json;

namespace PodWin.Core.Tests;

// PodWin can be closed within the 1.5 seconds that the reveal of a result runs. A timer or a queued callback that runs
// after the window is gone ends the process with an error (Wave 1 shipped that). The harness closes PodWin at the end of
// every scenario and requires exit code zero, so a scenario that ends right after a result checks it. These tests run the
// real harness functions against fakes: the order is forced here, and the VM and hosted runs show the app.
public sealed partial class NativeSmokeRuntimeTests
{
    private const string closeAfterResultFakes = """
        $script:log = @()
        $script:events = @()
        $script:open = $true
        function Write-Host { $script:log += ($args -join ' ') }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            $result = & $Condition
            if (-not $result) { throw "Timed out waiting for $Description." }
            $result
        }
        function By-Id([string] $Id) { if ($script:open) { [pscustomobject]@{ Id = $Id } } }
        # The Close button of the bar. Invoking it closes the bar, unless the fake is told that the click does nothing.
        $script:clickCloses = $true
        $invoke = [pscustomobject]@{}
        $invoke | Add-Member ScriptMethod Invoke { $script:events += 'invoke'; if ($script:clickCloses) { $script:open = $false } }
        $button = [pscustomobject]@{}
        $button | Add-Member ScriptMethod GetCurrentPattern { param($Pattern) $invoke }
        $script:closeButton = $button
        function Find-OutcomeCloseButton($Bar) { $script:closeButton }
        # The one click that made the result.
        $script:showCalls = 0
        $script:showBringsItBack = $true
        $show = { $script:events += 'show'; $script:showCalls++; if ($script:showBringsItBack) { $script:open = $true } }
        function Try-ShowAgain {
            try { Show-ResultAgainBeforeTheClose 'ImagesOutcome' $show 'empty unused-image preview'; 'passed' }
            catch { $_.Exception.Message }
        }
        """;

    [Fact]
    public async Task AScenarioThatShowsItsLastResultAgainClosesTheBarThenRepeatsTheClickAndStartsTheClock()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Set-OutcomeSeen", "Show-ResultAgainBeforeTheClose"],
            closeAfterResultFakes + """

            $passed = Try-ShowAgain
            $shownEvents = @($script:events)
            $clock = $script:OutcomeSeenAt
            $shownLog = @($script:log)

            # No Close button: the check cannot run, and says so.
            $script:closeButton = $null
            $script:events = @()
            $script:open = $true
            $noButton = Try-ShowAgain
            $noButtonEvents = @($script:events).Count
            $script:closeButton = $button

            # The click leaves the bar open, so it was never closed.
            $script:clickCloses = $false
            $script:events = @()
            $stillOpen = Try-ShowAgain
            $stillOpenEvents = @($script:events)
            $script:clickCloses = $true

            # The click does not bring the result back, so there is no result for the close to come after.
            $script:showBringsItBack = $false
            $script:open = $true
            $gone = Try-ShowAgain
            $script:showBringsItBack = $true

            [pscustomobject]@{
                Passed = $passed; Events = $shownEvents
                ClockStarted = ($clock -is [System.Diagnostics.Stopwatch] -and $clock.IsRunning)
                Log = $shownLog
                NoButton = $noButton; NoButtonEvents = $noButtonEvents
                StillOpen = $stillOpen; StillOpenEvents = $stillOpenEvents; Gone = $gone
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Show again failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("passed", result.GetProperty("Passed").GetString());
        // The bar is closed first, so that the click makes a new result, which starts a reveal.
        Assert.Equal(["invoke", "show"], result.GetProperty("Events").EnumerateArray().Select(e => e.GetString()!));
        Assert.True(result.GetProperty("ClockStarted").GetBoolean());
        Assert.Equal(
            ["The empty unused-image preview result is shown again. The scenario ends now, so that PodWin is closed while its reveal runs."],
            result.GetProperty("Log").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(
            "The empty unused-image preview result has no Close button that the harness can invoke.",
            result.GetProperty("NoButton").GetString());
        Assert.Equal(0, result.GetProperty("NoButtonEvents").GetInt32());
        Assert.Equal(
            "Timed out waiting for the empty unused-image preview result to close.", result.GetProperty("StillOpen").GetString());
        Assert.Equal(["invoke"], result.GetProperty("StillOpenEvents").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(
            "Timed out waiting for the empty unused-image preview result shown again.", result.GetProperty("Gone").GetString());
    }

    // The Close button is looked for inside the bar, by the identifier or the name that InfoBar gives it.
    [Fact]
    public async Task TheCloseButtonOfTheBarIsFoundInsideTheBarByItsIdOrItsName()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Find-OutcomeCloseButton"],
            """
            $bar = [pscustomobject]@{ Scope = $null; Condition = $null }
            $bar | Add-Member ScriptMethod FindFirst { param($Scope, $Condition) $this.Scope = $Scope; $this.Condition = $Condition; 'the button' }
            $found = Find-OutcomeCloseButton $bar
            $conditions = @($bar.Condition.GetConditions())
            [pscustomobject]@{
                Found = $found
                Scope = [string] $bar.Scope
                Kind = $bar.Condition.GetType().Name
                Ids = @($conditions | Where-Object { $_.Property -eq [System.Windows.Automation.AutomationElement]::AutomationIdProperty } | ForEach-Object { $_.Value })
                Names = @($conditions | Where-Object { $_.Property -eq [System.Windows.Automation.AutomationElement]::NameProperty } | ForEach-Object { $_.Value })
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Close button lookup failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("the button", result.GetProperty("Found").GetString());
        Assert.Equal("Descendants", result.GetProperty("Scope").GetString());
        Assert.Equal("OrCondition", result.GetProperty("Kind").GetString());
        Assert.Equal("CloseButton", Assert.Single(result.GetProperty("Ids").EnumerateArray()).GetString());
        Assert.Equal("Close", Assert.Single(result.GetProperty("Names").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task EveryResultTheHarnessChecksStartsTheClockThatTheCloseReads()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OperationOutcome", "Set-OutcomeSeen"],
            outcomeFramingFakes + """

            function Test-ElementText($Element, [string] $Text) { $true }
            function Test-OutcomeSeverity($Bar, [string] $Severity) { $true }
            function Get-OutcomeFramingNow($Framing) { 'Legacy' }
            Set-Page
            $before = Get-Variable -Name OutcomeSeenAt -Scope Script -ErrorAction SilentlyContinue
            Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'completed pull' -OffersRefresh
            $after = $script:OutcomeSeenAt
            [pscustomobject]@{
                NoClockBefore = ($null -eq $before)
                Started = ($after -is [System.Diagnostics.Stopwatch] -and $after.IsRunning)
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The clock check failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.True(document.RootElement.GetProperty("NoClockBefore").GetBoolean());
        Assert.True(document.RootElement.GetProperty("Started").GetBoolean());
    }

    [Fact]
    public void TheNormalCloseSaysWhatTheAppExitedWithAndHowLongAfterTheLastResultItCame()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var finalizer = source[source.LastIndexOf("finally {\n    if (Get-Variable closeWithDialogWatchdog", StringComparison.Ordinal)..];

        // The clock is read right before the close request, after everything else that the close waits for.
        var read = finalizer.IndexOf("Get-Variable -Name OutcomeSeenAt -Scope Script -ErrorAction SilentlyContinue", StringComparison.Ordinal);
        var request = finalizer.IndexOf("$process.CloseMainWindow()", StringComparison.Ordinal);
        Assert.True(read > 0 && request > read, "the time since the last result is read before the close is requested");
        Assert.Contains("$closeAfterResultMs = $null\n        try {", finalizer, StringComparison.Ordinal);
        // A clean exit says whether it came inside the reveal. A failure names the app's own exit code and the time, and the
        // cleanup that kills a process that is still up comes after them.
        Assert.Contains(
            "Write-Host 'PASS: normal close exited with code zero and no remaining top-level windows.'\n" +
            "                $closeAfterResultText = Get-CloseAfterResultText $closeAfterResultMs $true\n" +
            "                if ($closeAfterResultText) { Write-Host $closeAfterResultText }",
            finalizer, StringComparison.Ordinal);
        var failure = finalizer.IndexOf("[Console]::Error.WriteLine((Get-NativeSmokeExitFailureText $_ $process))", StringComparison.Ordinal);
        Assert.True(failure > 0);
        Assert.Contains("$closeAfterResultText = Get-CloseAfterResultText $closeAfterResultMs $false", finalizer, StringComparison.Ordinal);
        Assert.True(failure < finalizer.IndexOf("Stop-Process -Id $process.Id -Force", StringComparison.Ordinal));
    }

    [Fact]
    public void TheScenariosThatEndWithAResultCloseWhileItsRevealRuns()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");

        // The empty prune preview needs one click and no dialog, so the scenario shows it again and ends.
        var prune = HarnessFunction(source, "Assert-ImagePruneJourney");
        Assert.EndsWith(
            "    # The scenario ends with that result shown again, so that the close comes while its reveal runs.\n" +
            "    Show-ResultAgainBeforeTheClose 'ImagesOutcome' { Invoke-Button 'ImagesPruneButton' } 'empty unused-image preview'\n}",
            prune, StringComparison.Ordinal);
        // The Run result lives in a dialog that the scenario closes right after it, so it marks the time itself.
        var run = HarnessFunction(source, "Assert-ContainerRunOutcome");
        Assert.Contains(
            "$text = Wait-ForUi { Get-ContainerRunDialogText } \"the $($Scenario.Name) outcome dialog\"\n    Set-OutcomeSeen\n",
            run, StringComparison.Ordinal);
        var outcome = HarnessFunction(source, "Assert-OperationOutcome");
        Assert.Contains("\"the $Label result: $Severity, '$Title', '$Message'\"\n    Set-OutcomeSeen\n", outcome, StringComparison.Ordinal);
    }

    // A function of the harness, up to its closing brace in the first column.
    private static string HarnessFunction(string source, string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            source, @"(?ms)^function " + System.Text.RegularExpressions.Regex.Escape(name) + @"\b.*?^\}");
        Assert.True(match.Success, $"Missing function {name}.");
        return match.Value;
    }
}
