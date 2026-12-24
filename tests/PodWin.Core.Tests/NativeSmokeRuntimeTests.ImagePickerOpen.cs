using System.Text.Json;

namespace PodWin.Core.Tests;

// The Pull image dialog opens from a press of Pull image…, and a press can go unanswered: the hosted run of the image picker journey pressed
// it right after a pull and got no dialog, and the step waited thirty seconds for a list that was not coming. A person presses again after a
// few seconds, so does the step, once. These tests run the real step against fake UI Automation elements, in the order of its calls.
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] ImagePickerOpenFunctions =>
        ["Open-ImagePickerDialog", "Wait-ImagePickerFirstFocus", "Get-ImagePickerOpenReport", "Get-UiDiagnosticValue"];

    // Probes stand for time: the optional wait looks three times, the full wait five. The list shows from the press that ListFromPress
    // names, and never when that is 0.
    private const string imagePickerOpenFakes = """
        Add-Type -AssemblyName WindowsBase
        $script:log = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        $script:phase = 'a pull is remembered as recent'
        $script:presses = 0
        $script:listFromPress = 0
        $script:page = @{}
        function Invoke-Button([string] $Id) { if ($Id -ceq 'ImagesPullOpenButton') { $script:presses++ } }
        function By-Id([string] $Id) {
            if ($Id -ceq 'ImagePickerList') {
                if ($script:listFromPress -gt 0 -and $script:presses -ge $script:listFromPress) { return [pscustomobject]@{ Id = $Id } }
                return $null
            }
            $script:page[$Id]
        }
        function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
            for ($probe = 0; $probe -lt 3; $probe++) { $result = & $Condition; if ($result) { return $result } }
        }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            for ($probe = 0; $probe -lt 5; $probe++) { $result = & $Condition; if ($result) { return $result } }
            throw "Timed out waiting for $Description."
        }
        function New-Part($Bounds, [bool] $Enabled = $true) {
            [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = $Bounds; IsEnabled = $Enabled } }
        }
        # A dialog that is in the tree and whose content was never laid out: it was made and its popup opened, its scrolling area holds
        # nothing and its button has no bounds.
        function Set-StuckDialog {
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member -MemberType ScriptMethod -Name FindAll -Value { param($Scope, $Condition) @() }
            $script:page = @{
                ImagePullDialog = [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus = 'created+opened' } }
                ImagePickerScroll = $scroll
                ImagePullStart = New-Part ([System.Windows.Rect]::Empty)
                ImagesPullOpenButton = New-Part ([System.Windows.Rect]::new(943, 163, 100, 33))
            }
        }
        function Try-Open {
            try { Open-ImagePickerDialog; '' } catch { $_.Exception.Message }
        }
        """;

    [Fact]
    public async Task AListThatComesAfterTheFirstPressIsOnePressAndNoNote()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagePickerOpenFunctions,
            imagePickerOpenFakes + """

            $script:listFromPress = 1
            $failure = Try-Open
            [pscustomobject]@{ Presses = $script:presses; Notes = @($script:log | Where-Object { $_ -like 'NOTE:*' }); Failure = $failure } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The open step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal(1, result.GetProperty("Presses").GetInt32());
        Assert.Equal(0, result.GetProperty("Notes").GetArrayLength());
        Assert.Equal("", result.GetProperty("Failure").GetString());
        Assert.DoesNotContain("ImagePickerOpenFailed", run.Error, StringComparison.Ordinal);
    }

    // The dialog moves its first focus to the filter box after its layout. In hosted run 51580454767 the step was at a row before that,
    // so Enter landed in the filter box and chose nothing. The box says it has the focus, or the page does when Windows has not said so yet.
    [Theory]
    [InlineData(1, "ImagePickerFilter = [pscustomobject]@{ Current = New-Late 'HasKeyboardFocus' $false $true }")]
    [InlineData(2, "ImagePickerFilter = [pscustomobject]@{ Current = New-Late 'HasKeyboardFocus' $false $true }")]
    [InlineData(1, "PageTitle = [pscustomobject]@{ Current = New-Late 'ItemStatus' 'NativeSmoke;Focus=ImagePullSource;Channel=Store' 'NativeSmoke;Focus=ImagePickerFilter;Channel=Store' }")]
    public async Task TheStepIsDoneOnceTheFilterBoxHasTheFirstFocusOfTheDialog(int listFromPress, string part)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagePickerOpenFunctions,
            imagePickerOpenFakes + $$"""

            $script:looks = 0
            # A part that has the wanted value from the third look on.
            function New-Late([string] $Name, $Before, $After) {
                $current = [pscustomobject]@{ Before = $Before; After = $After }
                $current | Add-Member -MemberType ScriptProperty -Name $Name -Value {
                    $script:looks++
                    if ($script:looks -ge 3) { $this.After } else { $this.Before }
                }
                $current
            }
            $script:page = @{ {{part}} }
            $script:listFromPress = {{listFromPress}}
            $failure = Try-Open
            [pscustomobject]@{ Looks = $script:looks; Failure = $failure } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The open step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(3, document.RootElement.GetProperty("Looks").GetInt32());
        Assert.Equal("", document.RootElement.GetProperty("Failure").GetString());
    }

    [Fact]
    public async Task ADialogThatDoesNotComeAfterTheFirstPressComesAfterTheSecondWithANoteThatSaysWhatWasThere()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagePickerOpenFunctions,
            imagePickerOpenFakes + """

            Set-StuckDialog
            $script:listFromPress = 2
            $failure = Try-Open
            [pscustomobject]@{ Presses = $script:presses; Notes = @($script:log | Where-Object { $_ -like 'NOTE:*' }); Failure = $failure } |
                ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The open step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal(2, result.GetProperty("Presses").GetInt32());
        Assert.Equal(
            ["NOTE: ImagePickerOpenRetry; Phase=a pull is remembered as recent; Dialog=present; Stages=created+opened; Content=0; Review=Empty; Opener=enabled=True"],
            result.GetProperty("Notes").EnumerateArray().Select(note => note.GetString()));
        Assert.Equal("", result.GetProperty("Failure").GetString());
        Assert.DoesNotContain("ImagePickerOpenFailed", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADialogThatNeverComesIsPressedTwiceAtTheMostAndFailsWithWhatThePageAndTheDialogShowed()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagePickerOpenFunctions,
            imagePickerOpenFakes + """

            Set-StuckDialog
            $stuck = Try-Open
            $script:phase = "a phase; with a`nbreak"
            $script:presses = 0
            $script:page = @{ ImagesPullOpenButton = New-Part ([System.Windows.Rect]::new(943, 163, 100, 33)) }
            $absent = Try-Open
            [pscustomobject]@{ Stuck = $stuck; Absent = $absent; Presses = $script:presses } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The open step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string timeout = "Timed out waiting for the Safe starters list in the Pull image dialog.";
        Assert.Equal(timeout, result.GetProperty("Stuck").GetString());
        Assert.Equal(timeout, result.GetProperty("Absent").GetString());
        // The second run has pressed twice as well: a dialog that never comes is not pressed for again and again.
        Assert.Equal(2, result.GetProperty("Presses").GetInt32());
        // What the failure says is a line that a person can read: the facts of the dialog, in the phase, with no break and no semicolon in a value.
        var lines = run.Error.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("ImagePickerOpenFailed;", StringComparison.Ordinal));
        Assert.Equal(
            [
                "ImagePickerOpenFailed; Phase=a pull is remembered as recent; Dialog=present; Stages=created+opened; Content=0; Review=Empty; Opener=enabled=True",
                "ImagePickerOpenFailed; Phase=a phase  with a break; Dialog=absent; Stages=<unavailable>; Content=none; Review=none; Opener=enabled=True"
            ],
            lines);
    }

    [Fact]
    public async Task APartOfTheReportThatCanNotBeReadSaysSoAndDoesNotHideTheFailure()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagePickerOpenFunctions,
            imagePickerOpenFakes + """

            $vanishing = [pscustomobject]@{}
            $vanishing | Add-Member -MemberType ScriptMethod -Name FindAll -Value {
                param($Scope, $Condition) throw [System.Windows.Automation.ElementNotAvailableException]::new() }
            $script:page = @{ ImagePullDialog = [pscustomobject]@{}; ImagePickerScroll = $vanishing }
            $failure = Try-Open
            [pscustomobject]@{ Failure = $failure } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The open step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        Assert.Equal(
            "Timed out waiting for the Safe starters list in the Pull image dialog.",
            document.RootElement.GetProperty("Failure").GetString());
        Assert.Equal(
            "ImagePickerOpenFailed; Phase=a pull is remembered as recent; Dialog=present; Stages=<unavailable>; Content=<unavailable>; Review=none; Opener=none",
            Assert.Single(
                run.Error.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries),
                line => line.StartsWith("ImagePickerOpenFailed;", StringComparison.Ordinal)));
    }
}
