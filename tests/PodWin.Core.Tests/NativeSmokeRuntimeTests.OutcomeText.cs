using System.Text.Json;

namespace PodWin.Core.Tests;

// A long container ID in a result must be drawn whole. OutcomeBar reaches the text parts of InfoBar by their names to let
// a long word wrap anywhere, and a rename there would switch that off without a sign. The harness reads where the last
// character of the ID is drawn, so these tests run it against a fake text, laid out with and without wrapping.
public sealed partial class NativeSmokeRuntimeTests
{
    private const string outcomeTextFakes = """
        Add-Type -AssemblyName WindowsBase
        $script:log = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        function Test-UiElementUnavailable($Exception) { $false }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            $result = & $Condition
            if (-not $result) { throw "Timed out waiting for $Description." }
            $result
        }
        # Every character is 28 px wide and every line 66 px high. What lies past the clip is reported at its edge, with no width.
        function New-Layout([int] $CharsPerLine, [double] $ClipRight) {
            ({
                param($Start, $End)
                $lines = @{}
                for ($i = $Start; $i -lt $End; $i++) {
                    $key = 'L' + [int][Math]::Floor($i / $CharsPerLine)
                    $left = [Math]::Min(($i % $CharsPerLine) * 28.0, $ClipRight)
                    $right = [Math]::Min(($i % $CharsPerLine) * 28.0 + 28.0, $ClipRight)
                    if (-not $lines.ContainsKey($key)) { $lines[$key] = @($left, $right) }
                    else { $lines[$key] = @([Math]::Min($lines[$key][0], $left), [Math]::Max($lines[$key][1], $right)) }
                }
                foreach ($key in @($lines.Keys | Sort-Object { [int] $_.Substring(1) })) {
                    [System.Windows.Rect]::new($lines[$key][0], 40 + [int] $key.Substring(1) * 66.0, $lines[$key][1] - $lines[$key][0], 66)
                }
            }).GetNewClosure()
        }
        function New-FakeRange([string] $Text, [int] $Start, [int] $End, [scriptblock] $Layout, [bool] $Unsupported = $false) {
            $range = [pscustomobject]@{ Text = $Text; Start = $Start; End = $End; Layout = $Layout; Unsupported = $Unsupported }
            $range | Add-Member -MemberType ScriptMethod -Name Clone -Value {
                New-FakeRange $this.Text $this.Start $this.End $this.Layout $this.Unsupported }
            $range | Add-Member -MemberType ScriptMethod -Name MoveEndpointByRange -Value {
                param($Endpoint, $Target, $TargetEndpoint)
                $to = if ("$TargetEndpoint" -eq 'Start') { $Target.Start } else { $Target.End }
                if ("$Endpoint" -eq 'Start') { $this.Start = $to; if ($this.Start -gt $this.End) { $this.End = $this.Start } }
                else { $this.End = $to; if ($this.End -lt $this.Start) { $this.Start = $this.End } } }
            $range | Add-Member -MemberType ScriptMethod -Name MoveEndpointByUnit -Value {
                param($Endpoint, $Unit, [int] $Count)
                if ($this.Unsupported) { throw [System.InvalidOperationException]::new('Not supported.') }
                if ("$Endpoint" -eq 'Start') {
                    $before = $this.Start
                    $this.Start = [Math]::Max(0, [Math]::Min($this.Text.Length, $this.Start + $Count))
                    if ($this.Start -gt $this.End) { $this.End = $this.Start }
                    [Math]::Abs($this.Start - $before)
                } else {
                    $before = $this.End
                    $this.End = [Math]::Max(0, [Math]::Min($this.Text.Length, $this.End + $Count))
                    if ($this.End -lt $this.Start) { $this.Start = $this.End }
                    [Math]::Abs($this.End - $before)
                } }
            $range | Add-Member -MemberType ScriptMethod -Name GetText -Value {
                param([int] $Max)
                $text = $this.Text.Substring($this.Start, $this.End - $this.Start)
                if ($Max -ge 0 -and $text.Length -gt $Max) { $text = $text.Substring(0, $Max) }
                $text }
            $range | Add-Member -MemberType ScriptMethod -Name GetBoundingRectangles -Value {
                & $this.Layout $this.Start $this.End }
            $range
        }
        $script:id = '0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef'
        $script:message = "The container was created and started. Container ID: $($script:id)."
        # A bar 600 px wide with an icon, and the message whose name has the ID.
        function New-Bar([scriptblock] $Layout, [bool] $Unsupported = $false) {
            $document = New-FakeRange $script:message 0 $script:message.Length $Layout $Unsupported
            $icon = [pscustomobject]@{ Current = [pscustomobject]@{ Name = 'Success icon' } }
            $icon | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value { param($Pattern, [ref] $Out) $false }
            $text = [pscustomobject]@{ Current = [pscustomobject]@{ Name = $script:message } }
            $text | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = [pscustomobject]@{ DocumentRange = $document }; $true }.GetNewClosure())
            $bar = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 600, 600) } }
            $bar | Add-Member -MemberType ScriptMethod -Name FindAll -Value ({ param($Scope, $Condition) @($icon, $text) }.GetNewClosure())
            $bar
        }
        function By-Id([string] $Id) { $script:bar }
        function Try-Drawn([scriptblock] $Layout, [bool] $Unsupported = $false) {
            $script:bar = New-Bar $Layout $Unsupported
            $script:log.Clear()
            try { Assert-OutcomeIdDrawn 'ContainerRunOutcome' '[0-9a-f]{64}' 'running run'; 'passed' }
            catch { $_.Exception.Message }
        }
        """;

    [Fact]
    public async Task AnIdThatIsCutOffAtTheEdgeOfTheBarFailsTheDrawnCheck()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OutcomeIdDrawn", "Find-OutcomeTextWithId", "Get-TextCharacterRange", "Test-RectInside"],
            outcomeTextFakes + """

            # Six lines: 20 characters of 28 px fit the 600 px bar, and the message has 118 characters.
            $wrapped = Try-Drawn (New-Layout 20 600)
            $wrappedLog = @($script:log)
            # No wrapping: the ID runs on to 3 300 px, far beyond the bar, where the page reports the area unclipped.
            $unwrapped = Try-Drawn (New-Layout 1000 100000)
            # No wrapping, and the page clips what it reports to the bar: the characters past the edge have no width.
            $unwrappedClipped = Try-Drawn (New-Layout 1000 600)
            # A page that can't give one character's range: the lines are measured, and a wrapped ID takes several.
            $noRangeWrapped = Try-Drawn (New-Layout 20 600) $true
            $noRangeLog = @($script:log)
            $noRangeUnwrapped = Try-Drawn (New-Layout 1000 600) $true
            $noRangeUnwrappedWide = Try-Drawn (New-Layout 1000 100000) $true

            [pscustomobject]@{
                Wrapped = $wrapped; WrappedLog = $wrappedLog
                Unwrapped = $unwrapped; UnwrappedClipped = $unwrappedClipped
                NoRangeWrapped = $noRangeWrapped; NoRangeLog = $noRangeLog
                NoRangeUnwrapped = $noRangeUnwrapped; NoRangeUnwrappedWide = $noRangeUnwrappedWide
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"ID drawn check failed to run: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string notDrawn = "The ID in the running run result isn't drawn whole inside its bar.";

        Assert.True("passed" == result.GetProperty("Wrapped").GetString(),
            $"{result.GetProperty("Wrapped").GetString()}\n{run.Error}");
        Assert.Contains(result.GetProperty("WrappedLog").EnumerateArray(),
            line => line.GetString()!.StartsWith("PASS: the ID in the running run result is drawn whole inside its bar; its last character is at", StringComparison.Ordinal));
        Assert.Equal(notDrawn, result.GetProperty("Unwrapped").GetString());
        Assert.Equal(notDrawn, result.GetProperty("UnwrappedClipped").GetString());

        Assert.Equal("passed", result.GetProperty("NoRangeWrapped").GetString());
        Assert.Contains(result.GetProperty("NoRangeLog").EnumerateArray(),
            line => line.GetString()!.StartsWith("NOTE: the page gave no range for the last character", StringComparison.Ordinal));
        Assert.Equal(notDrawn, result.GetProperty("NoRangeUnwrapped").GetString());
        Assert.Equal(notDrawn, result.GetProperty("NoRangeUnwrappedWide").GetString());
    }

    // The parts of a dialog reach UI Automation one after the other. A result that was read before its title came failed two of
    // twelve runs in the VM. It is read again until it says all that it should, and what is still wrong then is named.
    [Fact]
    public async Task TheRunResultIsReadOnceItsDialogSaysAllThatItShould()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ContainerRunOutcome", "Assert-ContainerRunFacts", "Wait-ForUiOptional"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { }
            function Start-Sleep { param([int] $Milliseconds) }
            function Set-OutcomeSeen { }
            function Assert-OutcomeIdDrawn { }
            function Invoke-Button { }
            function By-Id([string] $Id) { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function Get-ResourceValue([string] $Key) {
                switch ($Key) {
                    'ContainerRunOutcomeContainerId' { 'Container ID: {0}.' }
                    'ContainerRunResultOpenInBrowser' { 'Open in browser' }
                    default { "text of $Key" }
                }
            }
            function Get-ContainerRunDialogText { $script:texts[[Math]::Min($script:reads++, $script:texts.Count - 1)] }
            $id = "Container ID: $('0' * 63)1."
            function Try-Case([string] $Name, [string[]] $Texts) {
                $script:texts = $Texts
                $script:reads = 0
                try { Assert-ContainerRunOutcome @{ Name = 'run'; Id = $true; Link = $true; Texts = @('Title') }; "$Name=passed after $script:reads" }
                catch { "$Name=$($_.Exception.Message)" }
            }

            Try-Case 'complete' @("text of Title $id Open in browser")
            Try-Case 'title comes later' @($id, "$id Open in browser", "text of Title $id Open in browser")
            Try-Case 'title never comes' @("$id Open in browser")
            Try-Case 'no ID' @('text of Title Open in browser')
            Try-Case 'no link' @("text of Title $id")
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(
            ["complete=passed after 2", "title comes later=passed after 3", "title never comes=The run outcome lacked Title.",
                "no ID=The run outcome container ID presence was wrong.", "no link=The run outcome link presence was False."],
            run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void TheRunJourneyChecksThatEveryContainerIdItShowsIsDrawn()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var outcome = FunctionBody(source, "function Assert-ContainerRunOutcome(");
        var presence = outcome.IndexOf("outcome container ID presence was wrong.", StringComparison.Ordinal);
        var drawn = outcome.IndexOf(
            "if ($Scenario.Id) { Assert-OutcomeIdDrawn 'ContainerRunOutcome' '[0-9a-f]{64}' \"$($Scenario.Name) run\" }",
            StringComparison.Ordinal);
        var close = outcome.IndexOf("Invoke-Button 'CloseButton'", StringComparison.Ordinal);
        Assert.True(presence > 0 && drawn > presence && close > drawn,
            "the ID is measured after its text is found and before the dialog closes");

        var helper = FunctionBody(source, "function Assert-OutcomeIdDrawn(");
        Assert.Contains("Get-TextCharacterRange $document ($index + $found.Id.Length - 1)", helper, StringComparison.Ordinal);
        Assert.Contains("$lastCharacter -or $lines -ge 2", helper, StringComparison.Ordinal);
    }
}
