using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// When a journey fails, the harness saves the window as it was, beside the failure record. A capture that fails never hides the
// failure, and none is saved while a hidden value could be on screen.
public sealed partial class NativeSmokeRuntimeTests
{
    private static readonly string[] failureCaptureFunctions =
        ["Save-FailureCapture", "Get-FailureCapturePath", "Suspend-FailureCapture", "Resume-FailureCapture"];

    private static string NewCaptureDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-capture-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    [Fact]
    public async Task AFailedJourneySavesItsWindowBesideTheFailureRecordAndSaysSoWithoutAName()
    {
        var directory = NewCaptureDirectory();
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(failureCaptureFunctions, $$"""
                $FailureRecordPath = '{{Path.Combine(directory, "failure.json")}}'
                $process = [pscustomobject] @{ HasExited = $false }
                $window = [pscustomobject] @{}
                $script:saved = @()
                function Save-WindowCapture([string] $Path) { $script:saved += $Path }
                Save-FailureCapture
                $script:saved -join '|'
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(Path.Combine(directory, "failure.png"), run.Output.Trim());
            Assert.Equal("FailureCapture=saved", run.Error.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task TheCaptureIsLeftOutWhileAHiddenValueCouldBeOnScreenAndComesBackWhenItIsGone()
    {
        var directory = NewCaptureDirectory();
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(failureCaptureFunctions, $$"""
                $FailureRecordPath = '{{Path.Combine(directory, "failure.json")}}'
                $process = [pscustomobject] @{ HasExited = $false }
                $window = [pscustomobject] @{}
                $script:saved = @()
                $script:failureCaptureHold = $null
                function Save-WindowCapture([string] $Path) { $script:saved += $Path }
                Suspend-FailureCapture 'a hidden value is typed in the Run form'
                Save-FailureCapture
                $held = $script:saved.Count
                Resume-FailureCapture
                Save-FailureCapture
                "held=$held;resumed=$($script:saved.Count)"
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal("held=0;resumed=1", run.Output.Trim());
            Assert.Equal(
                ["FailureCaptureSkipped; Reason=a hidden value is typed in the Run form", "FailureCapture=saved"],
                run.Error.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ACaptureThatFailsNeverRaisesAndNeverSaysWhy()
    {
        var directory = NewCaptureDirectory();
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(failureCaptureFunctions, $$"""
                $FailureRecordPath = '{{Path.Combine(directory, "failure.json")}}'
                $process = [pscustomobject] @{ HasExited = $false }
                $window = [pscustomobject] @{}
                function Save-WindowCapture([string] $Path) { throw 'the window of Alice in C:\Users\alice' }
                Save-FailureCapture
                'went on'
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal("went on", run.Output.Trim());
            Assert.Equal("FailureCaptureFailed; Type=RuntimeException", run.Error.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task NothingIsSavedWithoutAWindowOrAPlaceForTheFileOrOverAnEarlierCapture()
    {
        var directory = NewCaptureDirectory();
        File.WriteAllText(Path.Combine(directory, "taken.png"), "earlier");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(failureCaptureFunctions, $$"""
                $script:saved = @()
                function Save-WindowCapture([string] $Path) { $script:saved += $Path }
                $running = [pscustomobject] @{ HasExited = $false }
                $gone = [pscustomobject] @{ HasExited = $true }
                $present = [pscustomobject] @{}
                $FailureRecordPath = '{{Path.Combine(directory, "failure.json")}}'
                $process = $running; $window = $null
                Save-FailureCapture
                $process = $gone; $window = $present
                Save-FailureCapture
                $process = $null
                Save-FailureCapture
                $process = $running; $window = $present
                $FailureRecordPath = 'HKCU:\Software\PodWinNever.json'
                Save-FailureCapture
                $FailureRecordPath = '{{directory}}\'
                Save-FailureCapture
                $FailureRecordPath = '{{Path.Combine(directory, "taken.json")}}'
                Save-FailureCapture
                Remove-Variable FailureRecordPath
                Save-FailureCapture
                "saved=$($script:saved.Count)"
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal("saved=0", run.Output.Trim());
            Assert.Equal("", run.Error.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WithoutAFailureRecordPathTheCaptureGoesToTheEvidenceDirectoryAndNameFailure()
    {
        var directory = NewCaptureDirectory();
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(failureCaptureFunctions, $$"""
                $EvidenceDirectory = '{{directory}}'
                $process = [pscustomobject] @{ HasExited = $false }
                $window = [pscustomobject] @{}
                $script:saved = @()
                function Save-WindowCapture([string] $Path) { $script:saved += $Path }
                Save-FailureCapture
                $script:saved -join '|'
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(Path.Combine(directory, "failure.png"), run.Output.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ADetailsScreenshotKeepsItsNameInTheEvidenceDirectoryAndIsSkippedWithoutOne()
    {
        var directory = NewCaptureDirectory();
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Save-DetailsScreenshot"], $$"""
                $script:saved = @()
                function Save-WindowCapture([string] $Path) { $script:saved += $Path }
                $EvidenceDirectory = ''
                Save-DetailsScreenshot 'skipped'
                $EvidenceDirectory = '{{directory}}'
                Save-DetailsScreenshot 'details-view'
                $script:saved -join '|'
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(Path.Combine(directory, "details-view.png"), run.Output.Trim());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // The capture comes in the one catch where a journey's failure ends, before the line that says that it failed, so that the
    // order of the lines that follow (the failure line, the script line and the record) is as it was.
    [Fact]
    public async Task TheMainCatchSavesTheCaptureInAGuardedCallBeforeItReportsTheFailure()
    {
        var run = await RunExtractedHarnessFunctionsAsync(["Save-FailureCapture"], """
            $commandType = [System.Management.Automation.Language.CommandAst]
            $calls = @($ast.FindAll({ param($node)
                $node -is $commandType -and $node.GetCommandName() -ceq 'Save-FailureCapture' }, $true))
            if ($calls.Count -ne 1) { throw "Save-FailureCapture is invoked $($calls.Count) times; expected 1." }
            $mainCatches = @($ast.FindAll({ param($node)
                $node -is [System.Management.Automation.Language.CatchClauseAst] -and
                @($node.Body.Statements | Where-Object { $_.Extent.Text -ceq '$failed = $true' }).Count -eq 1 -and
                $node.Body.Extent.Text.Contains('exception details were withheld') }, $true))
            if ($mainCatches.Count -ne 1) { throw 'The main catch was not found exactly once.' }
            $statements = @($mainCatches[0].Body.Statements)
            $captureIndex = -1; $withheldIndex = -1
            for ($i = 0; $i -lt $statements.Count; $i++) {
                if ($statements[$i].Extent.Text.Contains('Save-FailureCapture')) { $captureIndex = $i }
                if ($statements[$i].Extent.Text.Contains('exception details were withheld')) { $withheldIndex = $i }
            }
            if ($captureIndex -lt 0 -or $captureIndex -ge $withheldIndex) { throw "Capture=$captureIndex Withheld=$withheldIndex." }
            $expected = "try { Save-FailureCapture } catch { [Console]::Error.WriteLine('Failure capture unavailable.') }"
            if ($statements[$captureIndex].Extent.Text -cne $expected) { throw "Unexpected call: $($statements[$captureIndex].Extent.Text)" }
            'ok'
            """);

        Assert.True(run.ExitCode == 0, $"Failure-capture AST pin failed: {run.Output}\n{run.Error}");
        Assert.Equal("ok", run.Output.Trim());
    }

    // The harness asks the UI thread of a journey that failed for an answer, and prints what it said: "yes", "no" with a dump of
    // its threads, or nothing in time. The app answers in a file, and nothing of the question is left behind.
    [Theory]
    [InlineData("yes", false, "UiThreadProbe; Answered=yes; Dump=False; ")]
    [InlineData("no", true, "UiThreadProbe; Answered=no; Dump=True; ")]
    [InlineData("", false, "UiThreadProbe; Answered=none; Dump=False; ")]
    public async Task AFailedJourneyAsksTheUiThreadForAnAnswer(string answer, bool dumps, string expected)
    {
        var directory = NewCaptureDirectory();
        try
        {
            var dump = Path.Combine(directory, "hang.dmp");
            var run = await RunExtractedHarnessFunctionsAsync(["Write-UiThreadProbe"], $$"""
                $env:PODWIN_SMOKE_HANG_DUMP = '{{dump}}'
                $process = [pscustomobject] @{ HasExited = $false }
                $script:looks = 0
                # The app looks for the question, and answers it at the second look. An app that never answers is gone at the third.
                function Start-Sleep {
                    $script:looks++
                    if (-not [IO.File]::Exists('{{dump}}.ask')) { throw 'Nobody asked.' }
                    if ($script:looks -eq 2 -and '{{answer}}') {
                        if ('{{dumps}}' -eq 'True') { [IO.File]::WriteAllText('{{dump}}', 'stacks') }
                        [IO.File]::WriteAllText('{{dump}}.answer', '{{answer}}')
                    }
                    if ($script:looks -eq 3) { $process.HasExited = $true }
                }
                Write-UiThreadProbe
                "looks=$script:looks"
                $env:PODWIN_SMOKE_HANG_DUMP = $null
                Write-UiThreadProbe
                """);

            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
            Assert.Equal(answer.Length > 0 ? "looks=2" : "looks=3", run.Output.Trim());
            // One line: without the name of a file nobody is asked.
            Assert.StartsWith(expected, Assert.Single(run.Error.Trim().Split('\n')), StringComparison.Ordinal);
            Assert.Equal(dumps ? [dump] : [], Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
    [Fact]
    public void TheCaptureOfTheWindowIsOneFunctionThatTheScreenshotsAndTheFailureShare()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");

        Assert.Single(Regex.Matches(source, @"PrintWindow\(\$process\.MainWindowHandle"));
        Assert.Contains("Save-WindowCapture (Join-Path $EvidenceDirectory \"$Name.png\")", source, StringComparison.Ordinal);
        Assert.Contains("Save-WindowCapture $path", source, StringComparison.Ordinal);
        // What the failure says about its capture names no path, no user and no message.
        Assert.DoesNotMatch(@"FailureCapture[^\n]*\$path", source);
        Assert.DoesNotMatch(@"FailureCaptureFailed[^\n]*\$_\.Exception\.Message", source);
    }
}
