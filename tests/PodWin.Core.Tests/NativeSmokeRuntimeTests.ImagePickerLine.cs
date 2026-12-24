using System.Text.Json;

namespace PodWin.Core.Tests;

// The line above the buttons of the Pull image dialog is a Border, which has no UI Automation element, so the journey measures it
// by what its texts cover. A text that is off screen has been pushed out of the line, so the line is not whole. The check must fail
// for it, as it did not when it skipped that text and passed on the texts that were left. These tests run the real harness
// functions against fake UI Automation elements.
public sealed partial class NativeSmokeRuntimeTests
{
    // Physical pixels at 2x display scale and 2x text scale. Every text is 700 px wide and starts 40 px from the left.
    private const string imagePickerLineFakes = """
        Add-Type -AssemblyName WindowsBase
        $script:log = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        $script:page = @{}
        function By-Id([string] $Id) { $script:page[$Id] }
        function New-Part([double] $Left, [double] $Top, [double] $Width, [double] $Height, [bool] $Offscreen = $false) {
            [pscustomobject]@{ Current = [pscustomobject]@{
                IsOffscreen = $Offscreen; IsEnabled = $true
                BoundingRectangle = [System.Windows.Rect]::new($Left, $Top, $Width, $Height) } }
        }
        function New-Text([double] $Top, [double] $Height, [bool] $Offscreen = $false) { New-Part 40 $Top 700 $Height $Offscreen }
        """;

    [Fact]
    public async Task TheLineIsWhatItsTextsCoverAndHasNoBoundsWhileOneOfThemIsOffScreen()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ImagePickerLineBounds", "Test-UiElementUnavailable"],
            imagePickerLineFakes + """

            function Bounds([hashtable] $Texts) {
                $script:page = $Texts
                $bounds = Get-ImagePickerLineBounds
                if ($bounds.IsEmpty) { 'empty' } else { "$($bounds.Left),$($bounds.Top),$($bounds.Right),$($bounds.Bottom)" }
            }
            $chosen = New-Text 840 60
            $reason = New-Text 910 40
            $note = New-Text 960 40

            [pscustomobject]@{
                ReferenceAndNote = Bounds @{ ImagePickerChosen = $chosen; ImagePickerNotice = $note }
                AllThree = Bounds @{ ImagePickerChosen = $chosen; ImagePickerReason = $reason; ImagePickerNotice = $note }
                ReasonAlone = Bounds @{ ImagePickerReason = $reason }
                NoText = Bounds @{}
                NoteOffScreen = Bounds @{ ImagePickerChosen = $chosen; ImagePickerNotice = (New-Text 2000 40 $true) }
                ReferenceOffScreen = Bounds @{ ImagePickerChosen = (New-Text 2000 60 $true); ImagePickerNotice = $note }
                ReasonOffScreen = Bounds @{ ImagePickerChosen = $chosen; ImagePickerReason = (New-Text 2000 40 $true) }
                OnlyTextOffScreen = Bounds @{ ImagePickerNotice = (New-Text 2000 40 $true) }
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The line bounds run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        // Left, top, right and bottom of what the texts cover together.
        Assert.Equal("40,840,740,1000", result.GetProperty("ReferenceAndNote").GetString());
        Assert.Equal("40,840,740,1000", result.GetProperty("AllThree").GetString());
        Assert.Equal("40,910,740,950", result.GetProperty("ReasonAlone").GetString());
        Assert.Equal("empty", result.GetProperty("NoText").GetString());
        Assert.Equal("empty", result.GetProperty("NoteOffScreen").GetString());
        Assert.Equal("empty", result.GetProperty("ReferenceOffScreen").GetString());
        Assert.Equal("empty", result.GetProperty("ReasonOffScreen").GetString());
        Assert.Equal("empty", result.GetProperty("OnlyTextOffScreen").GetString());
    }

    [Fact]
    public async Task TheLayoutCheckOfTheLineTimesOutInItsOwnWordsWhileATextOfTheLineIsOffScreen()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-ImagePickerLayout", "Get-ImagePickerLineBounds", "Test-RectInside", "Test-UiElementUnavailable"],
            imagePickerLineFakes + """

            # The card of the dialog, a scrolling area above the line, the line with its reference and its short note, and the two
            # buttons under it, all on screen in a window of 1600 x 1200.
            $script:window = New-Part 0 0 1600 1200
            $card = New-Part 20 20 800 1100
            function Get-DialogParts { [pscustomobject]@{ Host = $card } }
            function Assert-VisibleBounds($Element, $ViewportRect, [string] $Description, [switch] $UseRoundingTolerance) { }
            # Three probes at the most, so that a wait that never ends is a timeout and not a hang.
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($probe = 0; $probe -lt 3; $probe++) {
                    $result = & $Condition
                    if ($result) { return $result }
                }
                throw "Timed out waiting for $Description."
            }
            function Page([bool] $NoteOffScreen, [bool] $ReferenceOffScreen = $false) {
                $script:page = @{
                    ImagePickerScroll = New-Part 40 200 700 600
                    ImagePullStart = New-Part 40 1040 340 60
                    CloseButton = New-Part 400 1040 340 60
                    ImagePickerChosen = New-Text 840 60 $ReferenceOffScreen
                    ImagePickerNotice = New-Text 910 40 $NoteOffScreen
                }
            }
            function Try-Layout {
                try { Assert-ImagePickerLayout 'Probe'; 'passed' } catch { $_.Exception.Message }
            }

            Page $false
            $whole = Try-Layout
            Page $true
            $noteOff = Try-Layout
            Page $false $true
            $referenceOff = Try-Layout

            [pscustomobject]@{ Whole = $whole; NoteOffScreen = $noteOff; ReferenceOffScreen = $referenceOff } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The line layout run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string timeout = "Timed out waiting for the Probe line above the buttons with every text of it on screen.";
        Assert.Equal("passed", result.GetProperty("Whole").GetString());
        Assert.Equal(timeout, result.GetProperty("NoteOffScreen").GetString());
        Assert.Equal(timeout, result.GetProperty("ReferenceOffScreen").GetString());
    }
}
