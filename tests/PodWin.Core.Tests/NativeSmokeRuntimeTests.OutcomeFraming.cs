using System.Text.Json;

namespace PodWin.Core.Tests;

// How the harness reads a result on the Images page. The page shows the result as its room allows (ImagesVerticalBudget):
// with the buttons of its operation, or else from the top. These tests run the real harness functions against fake
// UI Automation elements, so that a result that is cut off, or a button that is gone, fails them.
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] OutcomeFramingFunctions =>
    [
        "Get-OutcomeFramingMode", "New-OutcomeFraming", "Test-OutcomeLastLineWhole", "Get-OutcomeBottomGap",
        "Read-OutcomeFraming", "Get-OutcomeView", "Get-OutcomeShownHeight",
        "Test-OutcomeFramingMet", "Assert-OutcomeFraming", "Assert-OutcomeRefreshReachable", "Restore-OutcomeScroll",
        "Get-OutcomeFramingModeWithoutButtons", "New-OutcomeFramingWithoutButtons",
        .. OutcomeTimeoutFunctions
    ];

    // What a check of a result prints when it times out, and what it needs for that.
    private static string[] OutcomeTimeoutFunctions =>
    [
        "Get-OutcomeScrollState", "Get-OutcomeElementDip", "Format-OutcomeFramingDetail", "Format-OutcomeScroll",
        "Format-OutcomePageSplit", "Write-OutcomeFramingTimeout", "Save-OutcomeTimeoutScreenshot",
        "Write-OutcomeLegacyTimeout", "Format-OutcomePartReading"
    ];

    // Physical pixels at 2x display scale and 2x text scale, as the VM runs measure them. Test-VisibleBounds takes only
    // real automation elements, so the fake page brings the same rule for its own elements.
    private const string outcomeFramingFakes = """
        Add-Type -AssemblyName WindowsBase
        $script:log = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        function Get-NativeScale { [pscustomobject]@{ Text = 2.0; Rasterization = 2.0 } }
        function Test-UiElementUnavailable($Exception) { $false }
        $script:slept = 0
        $script:afterSleep = $null
        function Start-Sleep { param([int] $Milliseconds) $script:slept += $Milliseconds; if ($script:afterSleep) { & $script:afterSleep } }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            $result = & $Condition
            if (-not $result) { throw "Timed out waiting for $Description." }
            $result
        }
        function Test-VisibleBounds($Element, $ViewportRect, [switch] $UseRoundingTolerance) {
            if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
            $bounds = $Element.Current.BoundingRectangle
            $bounds.Width -gt 0 -and $bounds.Height -gt 0 -and $bounds.Left -ge $ViewportRect.Left -and
                $bounds.Top -ge $ViewportRect.Top -and $bounds.Right -le $ViewportRect.Right -and
                $bounds.Bottom -le $ViewportRect.Bottom
        }
        function New-Element([double] $Top, [double] $Bottom, [bool] $Offscreen = $false) {
            $element = [pscustomobject]@{ Current = [pscustomobject]@{
                IsOffscreen = $Offscreen; IsEnabled = $true; IsKeyboardFocusable = $true
                BoundingRectangle = [System.Windows.Rect]::new(0, $Top, 400, $Bottom - $Top) } }
            # No text pattern: the bounds are all there is.
            $element | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value { param($Pattern, [ref] $Out) $false }
            $element
        }
        function Test-RectInside($Inner, $Outer) {
            $Inner.Left -ge $Outer.Left - 1 -and $Inner.Top -ge $Outer.Top - 1 -and
                $Inner.Right -le $Outer.Right + 1 -and $Inner.Bottom -le $Outer.Bottom + 1
        }
        # The text of a message, with the areas of its lines and of its last character.
        function Get-TextCharacterRange($Document, [int] $Index) { $Document.LastCharacter }
        function New-TextElement([double] $Top, [double] $Bottom, [string] $Text, $LineAreas, $LastCharacterAreas) {
            $element = New-Element $Top $Bottom
            $last = [pscustomobject]@{ Areas = $LastCharacterAreas }
            $last | Add-Member -MemberType ScriptMethod -Name GetBoundingRectangles -Value { $this.Areas }
            $document = [pscustomobject]@{ Text = $Text; Lines = $LineAreas; LastCharacter = $last }
            $document | Add-Member -MemberType ScriptMethod -Name GetText -Value { param($Length) $this.Text }
            $document | Add-Member -MemberType ScriptMethod -Name GetBoundingRectangles -Value { $this.Lines }
            $textPattern = [pscustomobject]@{ DocumentRange = $document }
            $element | Add-Member -Force -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = $textPattern; $true }.GetNewClosure())
            $element
        }
        $script:view = [System.Windows.Rect]::new(0, 0, 1500, 500)
        $script:viewers = @()
        $script:byId = @{}
        $script:byName = @{}
        $script:reached = @()
        $script:listRows = @()
        # What the page keeps for its list is read from the page's report, which the split tests cover.
        function Assert-ImagesListKeepsItsRow([string] $Label, [double] $ResultDip) { $script:listRows += "$Label|$ResultDip" }
        function By-Id([string] $Id) { $script:byId[$Id] }
        function Find-DescendantByExactName($Bar, [string] $Name) { $script:byName[$Name] }
        function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label) {
            [pscustomobject]@{ Element = $Element; Rect = $script:view; Viewers = $script:viewers }
        }
        function Wait-InViewport([scriptblock] $Find, [string] $Description) { $script:reached += $Description; & $Find }
        # A whole completed pull at 1200 x 800 DIP: the button row, then the result with its Refresh inventory button.
        function Set-Page([hashtable] $Overrides = @{}) {
            $page = @{
                ViewBottom = 500; NoButton = $false
                Button = @(40, 133, $false); Bar = @(170, 495); Title = @(207, 273); Message = @(275, 341)
                Refresh = @(360, 448, $false)
            }
            foreach ($key in $Overrides.Keys) { $page[$key] = $Overrides[$key] }
            $script:view = [System.Windows.Rect]::new(0, 0, 1500, $page.ViewBottom)
            $script:byId = @{
                ImagesOutcome = New-Element $page.Bar[0] $page.Bar[1]
                ImagesOutcomeRefresh = New-Element $page.Refresh[0] $page.Refresh[1] $page.Refresh[2]
                ImagesPullOpenButton = New-Element $page.Button[0] $page.Button[1] $page.Button[2]
            }
            if ($page.NoButton) { $script:byId.Remove('ImagesPullOpenButton') }
            $script:byName = @{ T = New-Element $page.Title[0] $page.Title[1]; M = New-Element $page.Message[0] $page.Message[1] }
            $script:slept = 0
            $script:afterSleep = $null
            $script:reached = @()
            $script:listRows = @()
        }
        function Try-Framing([string] $Mode, [bool] $OffersRefresh = $true) {
            $framing = New-OutcomeFraming @('ImagesPullOpenButton') 93 -Short
            try { Assert-OutcomeFraming $Mode 'ImagesOutcome' 'T' 'M' 'completed pull' $framing $OffersRefresh; 'passed' }
            catch { $_.Exception.Message }
        }
        """;

    [Fact]
    public async Task TheFramingModeFollowsTheRoomThatTheWindowAndTheTextLeave()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-OutcomeFramingMode"],
            """
            function Mode($text, $width, $english, $short) { Get-OutcomeFramingMode $text $width $english $short }
            $wide = @(foreach ($width in 1000, 1200, 1920) { foreach ($scale in 1.0, 1.5, 2.0, 2.25, 3.0) {
                foreach ($english in $true, $false) { foreach ($short in $true, $false) {
                    if ((Mode $scale $width $english $short) -eq 'First') { "$width|$scale|$english|$short" } } } } })
            $narrow = @(foreach ($width in 800, 900, 999) { foreach ($scale in 2.0, 2.25, 3.0) {
                foreach ($english in $true, $false) { foreach ($short in $true, $false) {
                    if (-not ($english -and $short)) { Mode $scale $width $english $short } } } } })
            [pscustomobject]@{
                FirstAtTheDefaultWindow = $wide
                FirstBelowTheDefaultWindow = $narrow
                DefaultWindow200 = Mode 2.0 1200 $true $true
                DefaultWindow200Long = Mode 2.0 1200 $true $false
                DefaultWindow100 = Mode 1.0 1200 $true $false
                LeastDefaultWidth = Mode 2.0 1000 $true $true
                BelowDefaultWidth = Mode 2.0 999 $true $true
                Smallest200Short = Mode 2.0 900 $true $true
                Smallest200Long = Mode 2.0 900 $true $false
                Smallest100 = Mode 1.0 900 $true $true
                Smallest150 = Mode 1.5 900 $true $true
                OtherLanguageDefault200 = Mode 2.0 1200 $false $true
                OtherLanguageSmallest200 = Mode 2.0 900 $false $true
                OtherLanguageDefault100 = Mode 1.0 1200 $false $true
                OtherLanguageSmallest100 = Mode 1.0 900 $false $false
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Framing mode run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var modes = document.RootElement;
        // English at the default window: the buttons and the result together, at every text size.
        Assert.Equal("Pair", modes.GetProperty("DefaultWindow200").GetString());
        Assert.Equal("Pair", modes.GetProperty("DefaultWindow200Long").GetString());
        Assert.Equal("Pair", modes.GetProperty("DefaultWindow100").GetString());
        Assert.Equal("Pair", modes.GetProperty("LeastDefaultWidth").GetString());
        Assert.Equal("Whole", modes.GetProperty("BelowDefaultWidth").GetString());
        // The smallest window at 200% text: a short English result whole, any other result from the top.
        Assert.Equal("Whole", modes.GetProperty("Smallest200Short").GetString());
        Assert.Equal("First", modes.GetProperty("Smallest200Long").GetString());
        // Below 200% text nothing more is asked than before.
        Assert.Equal("Legacy", modes.GetProperty("Smallest100").GetString());
        Assert.Equal("Legacy", modes.GetProperty("Smallest150").GetString());
        // Another language at the smallest window: from the top. At the default window the relaxed check does not apply:
        // the whole result is asked for, in every language.
        Assert.Equal("Whole", modes.GetProperty("OtherLanguageDefault200").GetString());
        Assert.Equal("First", modes.GetProperty("OtherLanguageSmallest200").GetString());
        Assert.Equal("Legacy", modes.GetProperty("OtherLanguageDefault100").GetString());
        Assert.Equal("Legacy", modes.GetProperty("OtherLanguageSmallest100").GetString());
        // The relaxed check is for the smallest window only: no result at a window that is 1000 DIP wide or more, in
        // any language, at any text size, is asked for less than its whole.
        Assert.Empty(modes.GetProperty("FirstAtTheDefaultWindow").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(["First"], modes.GetProperty("FirstBelowTheDefaultWindow").EnumerateArray().Select(e => e.GetString()!).Distinct());
    }

    // A result without a button ends 14 DIP below its last line, and the check lets 6 of them be cut. That is padding. The
    // text is never cut, so a last line that is cut fails whatever the bar's edge says, in every mode that asks for the
    // whole result, and a result that is read from the top doesn't need it.
    [Fact]
    public async Task TheLastLineOfTheTextIsNeverCutWhateverThePaddingBelowItIs()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            # A line is 66 px high at 2x display and 2x text. The message ends at 341, and the view at 500.
            $line = [System.Windows.Rect]::new(0, 275, 400, 66)
            function Message([hashtable] $Overrides = @{}) {
                $options = @{ Last = @($line) }
                foreach ($key in $Overrides.Keys) { $options[$key] = $Overrides[$key] }
                $script:byName['M'] = New-TextElement 275 341 'Refresh inventory to see the current list.' @($line) $options.Last
            }
            function WithoutButton { Set-Page @{ Bar = @(170, 360); Refresh = @(0, 0, $true) } }

            # The whole last line, a bar that ends 19 px below it: nothing is cut.
            WithoutButton
            Message
            $whole = Try-Framing 'Pair' $false

            # The bar ends 16 px (8 DIP) below the message, as far as the padding may be cut, and the line is whole.
            Set-Page @{ ViewBottom = 357; Bar = @(170, 357); Refresh = @(0, 0, $true) }
            Message
            $paddingCut = Try-Framing 'Pair' $false

            # The same edge, but the area of the last character says that the line is cut: no area at all, below the
            # view, or shorter than the lines above it.
            WithoutButton
            Message @{ Last = @() }
            $noArea = Try-Framing 'Pair' $false
            WithoutButton
            Message @{ Last = @([System.Windows.Rect]::new(0, 460, 400, 66)) }
            $outside = Try-Framing 'Whole' $false
            WithoutButton
            Message @{ Last = @([System.Windows.Rect]::new(0, 275, 400, 30)) }
            $clipped = Try-Framing 'Pair' $false

            # A message with a button above the view that can't show its text whole is read from the top: the last line
            # doesn't come into it.
            $viewer = [pscustomobject]@{}
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value { param($Pattern, [ref] $Out) $false }
            $script:viewers = @($viewer)
            Set-Page @{ ViewBottom = 300; Button = @(-100, -7, $true); Bar = @(0, 300); Title = @(37, 103)
                Message = @(105, 171); Refresh = @(330, 418, $true) }
            $script:byName['M'] = New-TextElement 105 171 'Refresh inventory to see the current list.' @($line) @()
            $fromTheTop = Try-Framing 'First'

            [pscustomobject]@{
                Whole = $whole; PaddingCut = $paddingCut; NoArea = $noArea; Outside = $outside; Clipped = $clipped
                FromTheTop = $fromTheTop
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Last line run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("passed", result.GetProperty("Whole").GetString());
        Assert.Equal("passed", result.GetProperty("PaddingCut").GetString());
        Assert.Equal(
            "Timed out waiting for the completed pull result in view as 'Pair' requires.", result.GetProperty("NoArea").GetString());
        Assert.Equal(
            "Timed out waiting for the completed pull result in view as 'Whole' requires.", result.GetProperty("Outside").GetString());
        Assert.Equal(
            "Timed out waiting for the completed pull result in view as 'Pair' requires.", result.GetProperty("Clipped").GetString());
        Assert.Equal("passed", result.GetProperty("FromTheTop").GetString());
    }

    [Fact]
    public async Task AResultIsInViewOnlyWhenTheButtonAndTheWholeBarAreThereWithoutAnyScrolling()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            Set-Page
            $whole = Try-Framing 'Pair'
            $measured = @($script:log | Where-Object { $_ -like 'MEASURED: the completed pull result, framing Pair*' }).Count
            $scrolled = $script:reached.Count
            $waited = $script:slept

            # UI Automation reports the visible part: the view ends at 456 px, and the bar ends 8 px below its button.
            Set-Page @{ ViewBottom = 456; Bar = @(170, 456) }
            $cut = Try-Framing 'Pair'
            Set-Page @{ ViewBottom = 456; Bar = @(170, 456) }
            $cutForWhole = Try-Framing 'Whole'

            # A button that is only partly in view is shorter than its 93 px.
            Set-Page @{ Button = @(90, 133, $false) }
            $clippedButton = Try-Framing 'Pair'
            Set-Page @{ Button = @(-100, -7, $true) }
            $buttonAbove = Try-Framing 'Pair'
            $buttonNotRequiredForWhole = Try-Framing 'Whole'
            Set-Page @{ NoButton = $true }
            $noButton = Try-Framing 'Pair'

            # The page may still correct the place of the result after it first looks right.
            Set-Page
            $script:afterSleep = { $script:byId['ImagesPullOpenButton'] = New-Element -200 -107 $true }
            $movesAway = Try-Framing 'Pair'

            # A result without a button ends 14 DIP below its message. A bar cut inside that padding still shows it all.
            Set-Page @{ Bar = @(170, 360); Refresh = @(0, 0, $true) }
            $withoutRefresh = Try-Framing 'Pair' $false
            Set-Page @{ ViewBottom = 350; Bar = @(170, 350) }
            $withoutRefreshCut = Try-Framing 'Pair' $false

            [pscustomobject]@{
                Whole = $whole; Measured = $measured; Scrolled = $scrolled; Waited = $waited
                Cut = $cut; CutForWhole = $cutForWhole
                ClippedButton = $clippedButton; ButtonAbove = $buttonAbove
                ButtonNotRequiredForWhole = $buttonNotRequiredForWhole; NoButton = $noButton
                MovesAway = $movesAway; WithoutRefresh = $withoutRefresh; WithoutRefreshCut = $withoutRefreshCut
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Framing run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string unmet = "Timed out waiting for the completed pull result in view as 'Pair' requires.";
        Assert.Equal("passed", result.GetProperty("Whole").GetString());
        Assert.Equal(1, result.GetProperty("Measured").GetInt32());
        // Nothing is scrolled, and the page gets its 1.5 seconds to correct the place before it is read again.
        Assert.Equal(0, result.GetProperty("Scrolled").GetInt32());
        Assert.Equal(1700, result.GetProperty("Waited").GetInt32());
        Assert.Equal(unmet, result.GetProperty("Cut").GetString());
        Assert.Equal(
            "Timed out waiting for the completed pull result in view as 'Whole' requires.",
            result.GetProperty("CutForWhole").GetString());
        Assert.Equal(unmet, result.GetProperty("ClippedButton").GetString());
        Assert.Equal(unmet, result.GetProperty("ButtonAbove").GetString());
        Assert.Equal("passed", result.GetProperty("ButtonNotRequiredForWhole").GetString());
        Assert.Equal(unmet, result.GetProperty("NoButton").GetString());
        Assert.Equal(
            "The completed pull result did not stay in view as 'Pair' requires after the page settled.",
            result.GetProperty("MovesAway").GetString());
        Assert.Equal("passed", result.GetProperty("WithoutRefresh").GetString());
        Assert.Equal(unmet, result.GetProperty("WithoutRefreshCut").GetString());
    }

    // At 100% text a short result has its title, message and button in one line: InfoBar puts the button beside the text
    // and centers it in a bar that has 8 DIP below the button, where a button below the text has 18. The check asks for
    // what the layout leaves, so that a result that is whole passes in both and a bar that is cut off fails in both.
    [Fact]
    public async Task AResultWithItsButtonBesideTheTextNeedsOnlyTheRoomThatInfoBarLeavesThereAndAStackedOneKeepsItsOwn()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            # 100% text at 100% display scale: a pixel is a DIP. The button row is 32 high, the bar is 48.
            function Get-NativeScale { [pscustomobject]@{ Text = 1.0; Rasterization = 1.0 } }
            function Page100([hashtable] $Overrides = @{}) {
                $page = @{
                    ViewBottom = 500; Button = @(40, 72, $false); Bar = @(100, 148)
                    Title = @(114, 134); Message = @(114, 134); Refresh = @(108, 140, $false)
                }
                foreach ($key in $Overrides.Keys) { $page[$key] = $Overrides[$key] }
                Set-Page $page
            }
            # The title, the message and the button beside each other, the button centered: 8 DIP remain below it. A bar
            # that is cut off ends where the view does, as UI Automation reports it.
            function Beside([double] $BarBottom) { Page100 @{ ViewBottom = $BarBottom; Bar = @(100, $BarBottom) } }
            # The text on two lines and the button below it: the bar leaves 18 DIP under the button.
            function Stacked([double] $BarBottom) {
                Page100 @{ ViewBottom = $BarBottom; Bar = @(100, $BarBottom); Title = @(118, 138)
                           Message = @(138, 158); Refresh = @(162, 194, $false) }
            }
            function Try-100([string] $Mode = 'Pair') {
                $framing = New-OutcomeFraming @('ImagesPullOpenButton') 32 -Short
                try { Assert-OutcomeFraming $Mode 'ImagesOutcome' 'T' 'M' 'completed pull' $framing $true; 'passed' }
                catch { $_.Exception.Message }
            }

            Page100
            $beside = Try-100
            $measured = @($script:log | Where-Object { $_ -like 'MEASURED: the completed pull result, framing Pair*' })
            # 8 DIP below the button is whole. Down to 6 is padding that may be cut. Less is not.
            Beside 148; $bottom8 = Try-100
            Beside 146; $bottom6 = Try-100
            Beside 145; $bottom5 = Try-100
            Beside 143; $bottom3 = Try-100
            Beside 140; $bottom0 = Try-100

            # Below the text the bar leaves 18 DIP, and 12 are the least. The 8 that are whole beside the text are cut here.
            Stacked 212; $stacked18 = Try-100
            Stacked 206; $stacked12 = Try-100
            Stacked 205; $stacked11 = Try-100
            Stacked 202; $stacked8 = Try-100
            Stacked 200; $stackedCut = Try-100

            # A button that is cut off, or a message that is, fails beside the text too: the gap is not all that is asked.
            Page100 @{ Refresh = @(120, 140, $false) }
            $shortButton = Try-100
            Page100 @{ Message = @(124, 134) }
            $shortMessage = Try-100

            # The page may still cut the bar after it first looks right. The failure says which layout was read.
            Page100
            $script:afterSleep = { Beside 143 }
            $movesAway = Try-100

            [pscustomobject]@{
                Beside = $beside; Measured = $measured
                Bottom8 = $bottom8; Bottom6 = $bottom6; Bottom5 = $bottom5; Bottom3 = $bottom3; Bottom0 = $bottom0
                Stacked18 = $stacked18; Stacked12 = $stacked12; Stacked11 = $stacked11; Stacked8 = $stacked8
                StackedCut = $stackedCut; ShortButton = $shortButton; ShortMessage = $shortMessage; MovesAway = $movesAway
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Beside layout run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string unmet = "Timed out waiting for the completed pull result in view as 'Pair' requires.";
        Assert.Equal("passed", result.GetProperty("Beside").GetString());
        var measured = Assert.Single(result.GetProperty("Measured").EnumerateArray()).GetString()!;
        Assert.Contains("bottom edge 8 DIP below its last line; buttons whole=True; button beside the text=True.", measured, StringComparison.Ordinal);
        Assert.Equal("passed", result.GetProperty("Bottom8").GetString());
        Assert.Equal("passed", result.GetProperty("Bottom6").GetString());
        Assert.Equal(unmet, result.GetProperty("Bottom5").GetString());
        Assert.Equal(unmet, result.GetProperty("Bottom3").GetString());
        Assert.Equal(unmet, result.GetProperty("Bottom0").GetString());
        Assert.Equal("passed", result.GetProperty("Stacked18").GetString());
        Assert.Equal("passed", result.GetProperty("Stacked12").GetString());
        Assert.Equal(unmet, result.GetProperty("Stacked11").GetString());
        Assert.Equal(unmet, result.GetProperty("Stacked8").GetString());
        Assert.Equal(unmet, result.GetProperty("StackedCut").GetString());
        Assert.Equal(unmet, result.GetProperty("ShortButton").GetString());
        Assert.Equal(unmet, result.GetProperty("ShortMessage").GetString());
        Assert.Equal(
            "The completed pull result did not stay in view as 'Pair' requires after the page settled.",
            result.GetProperty("MovesAway").GetString());
        Assert.Contains("BottomEdgeShown=False;", run.Error, StringComparison.Ordinal);
        Assert.Contains("LeastGapDip=6; ButtonBeside=True", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFramedImagesResultIsHeldToTheListRowWithItsHeightOnlyWhenItIsWhole()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            # The completed pull is whole: its bar is 325 px, 162.5 DIP, and that is what the list check is given.
            Set-Page
            $null = Try-Framing 'Pair'
            $whole = @($script:listRows)

            # A result that is read from the top is cut off at its bottom. Nothing is known of its height.
            $viewer = [pscustomobject]@{}
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value { param($Pattern, [ref] $Out) $false }
            $script:viewers = @($viewer)
            Set-Page @{ ViewBottom = 300; Button = @(-100, -7, $true); Bar = @(0, 300); Title = @(37, 103)
                Message = @(105, 171); Refresh = @(330, 418, $true) }
            $null = Try-Framing 'First'
            $cutOff = @($script:listRows)

            # A result that failed its framing never gets to the list.
            Set-Page @{ ViewBottom = 456; Bar = @(170, 456) }
            $null = Try-Framing 'Pair'
            $failed = @($script:listRows).Count

            [pscustomobject]@{ Whole = $whole; CutOff = $cutOff; Failed = $failed } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"List room routing failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("completed pull|162.5", Assert.Single(result.GetProperty("Whole").EnumerateArray()).GetString());
        Assert.Equal("completed pull|NaN", Assert.Single(result.GetProperty("CutOff").EnumerateArray()).GetString());
        Assert.Equal(0, result.GetProperty("Failed").GetInt32());
    }

    // UI Automation gives the focus to the search box when it scrolls the controls, and WinUI scrolls that box into view. The first
    // attempt to put the view back is undone that way, so it is repeated until the view stays.
    [Theory]
    [InlineData(1, "23.5", 2)]
    [InlineData(99, "0", 5)]
    public async Task AViewIsPutBackUntilItStays(int undone, string ends, int attempts)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Restore-OutcomeScroll"],
            $$"""
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::InvariantCulture
            $script:attempts = 0
            $script:now = 60.0
            $script:pulled = $false
            function Start-Sleep { param([int] $Milliseconds) if ($script:pulled) { $script:now = 0.0; $script:pulled = $false } }
            $scroll = [pscustomobject]@{}
            $scroll | Add-Member ScriptProperty Current { [pscustomobject]@{ VerticalScrollPercent = $script:now } }
            $scroll | Add-Member ScriptMethod SetScrollPercent {
                param($Horizontal, $Vertical)
                $script:attempts++
                $script:now = $Vertical
                $script:pulled = $script:attempts -le {{undone}}
            }
            Restore-OutcomeScroll $scroll 23.5 'volume Delete result'
            "$script:now after $script:attempts"
            """);

        Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");
        Assert.Equal($"{ends} after {attempts}", run.Output.Trim());
        Assert.Equal(undone > 5, run.Error.Contains("OutcomeScrollNotRestored; Label=volume Delete result; Percent=23.5; Now=0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheButtonsThatMadeAResultAreReachedByScrollingAndFocusAndTheOffsetGoesBack()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [.. OutcomeFramingFunctions, "Assert-OutcomeButtonsReachable"],
            outcomeFramingFakes + """

            $viewer = [pscustomobject]@{}
            $script:setPercents = @()
            $scroll = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalScrollPercent = 62.5 } }
            $scroll | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value {
                param($Horizontal, $Vertical) $script:setPercents += ,@($Horizontal, $Vertical) }
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = $scroll; $true }.GetNewClosure())
            $script:viewers = @($viewer)
            $framing = New-OutcomeFraming @('ImagesPullOpenButton', 'ImagesLoadOpenButton') 93
            function Reach { try { Assert-OutcomeButtonsReachable $framing 'pull at 900 x 640'; 'passed' } catch { $_.Exception.Message } }

            # Both buttons are scrolled out of view. Scrolling reaches each of them, and focus can go to it.
            Set-Page @{ Button = @(-100, -7, $true) }
            $script:byId['ImagesLoadOpenButton'] = New-Element -100 -7 $true
            $reachable = Reach
            $firstReach = @($script:reached)
            $restored = @($script:setPercents | ForEach-Object { "$($_[0]),$($_[1])" })
            $passes = @($script:log | Where-Object { $_ -like 'PASS: the buttons of the pull at 900 x 640 result*' }).Count

            # A button that can't take the keyboard is not reached, and the offset still goes back.
            $script:setPercents = @()
            $script:byId['ImagesLoadOpenButton'].Current.IsKeyboardFocusable = $false
            $noKeyboard = Reach
            $restoredAfterFailure = @($script:setPercents).Count

            # A button that is gone is not reached either.
            $script:byId.Remove('ImagesLoadOpenButton')
            $gone = Reach

            [pscustomobject]@{
                Reachable = $reachable; Reached = $firstReach; Restored = $restored; Passes = $passes
                NoKeyboard = $noKeyboard; RestoredAfterFailure = $restoredAfterFailure; Gone = $gone
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Reaching the buttons failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("passed", result.GetProperty("Reachable").GetString());
        Assert.Equal(
            [
                "the ImagesPullOpenButton button of the pull at 900 x 640 result, reached by scrolling and focus",
                "the ImagesLoadOpenButton button of the pull at 900 x 640 result, reached by scrolling and focus"
            ],
            result.GetProperty("Reached").EnumerateArray().Select(e => e.GetString()!));
        // The offset goes back after each button: no horizontal scroll, 62.5 percent down.
        Assert.Equal(["-1,62.5", "-1,62.5"], result.GetProperty("Restored").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(1, result.GetProperty("Passes").GetInt32());
        Assert.Equal(
            "The ImagesLoadOpenButton button of the pull at 900 x 640 result can't be reached with the keyboard.",
            result.GetProperty("NoKeyboard").GetString());
        Assert.Equal(2, result.GetProperty("RestoredAfterFailure").GetInt32());
        Assert.Equal(
            "Timed out waiting for the ImagesLoadOpenButton button of the pull at 900 x 640 result.",
            result.GetProperty("Gone").GetString());
    }

    [Fact]
    public async Task AResultThatNeedsMoreRoomThanThePageHasIsReadFromTheTopAndItsButtonIsReached()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            # The result starts at the top of a 150 DIP view, and its button is 118 px below the view.
            $viewer = [pscustomobject]@{}
            $script:setPercents = @()
            $scroll = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalScrollPercent = 37.5 } }
            $scroll | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value {
                param($Horizontal, $Vertical) $script:setPercents += ,@($Horizontal, $Vertical) }
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = $scroll; $true }.GetNewClosure())
            $script:viewers = @($viewer)
            function FromTheTop {
                Set-Page @{ ViewBottom = 300; Button = @(-100, -7, $true); Bar = @(0, 300); Title = @(37, 103)
                    Message = @(105, 171); Refresh = @(330, 418, $true) }
            }

            FromTheTop
            $fromTheTop = Try-Framing 'First'
            $reached = @($script:reached)
            $restored = @($script:setPercents | ForEach-Object { "$($_[0]),$($_[1])" })
            $passes = @($script:log | Where-Object { $_ -like 'PASS: the Refresh inventory button*' }).Count

            # Whole and in view already: nothing needs to be reached.
            $script:setPercents = @()
            Set-Page
            $fits = Try-Framing 'First'
            $fitsReached = $script:reached.Count

            # The title is 103 DIP below the top of the view and the buttons are not in view: neither shows.
            FromTheTop
            $script:byName = @{ T = New-Element 207 273; M = New-Element 275 341 }
            $lowTitle = Try-Framing 'First'

            # A button that can't take the keyboard is not reached.
            FromTheTop
            $script:byId['ImagesOutcomeRefresh'].Current.IsKeyboardFocusable = $false
            $noKeyboard = Try-Framing 'First'
            $restoredAfterFailure = @($script:setPercents).Count

            [pscustomobject]@{
                FromTheTop = $fromTheTop; Reached = $reached; Restored = $restored; Passes = $passes
                Fits = $fits; FitsReached = $fitsReached; LowTitle = $lowTitle; NoKeyboard = $noKeyboard
                RestoredAfterFailure = $restoredAfterFailure
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Reading from the top failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("passed", result.GetProperty("FromTheTop").GetString());
        Assert.Equal(
            "the Refresh inventory button of the completed pull result, reached by scrolling and focus",
            Assert.Single(result.GetProperty("Reached").EnumerateArray()).GetString());
        // The offset goes back to where the page had left it: no horizontal scroll, 37.5 percent down.
        Assert.Equal("-1,37.5", Assert.Single(result.GetProperty("Restored").EnumerateArray()).GetString());
        Assert.Equal(1, result.GetProperty("Passes").GetInt32());
        Assert.Equal("passed", result.GetProperty("Fits").GetString());
        Assert.Equal(0, result.GetProperty("FitsReached").GetInt32());
        Assert.Equal(
            "Timed out waiting for the completed pull result in view as 'First' requires.",
            result.GetProperty("LowTitle").GetString());
        Assert.Equal(
            "The Refresh inventory button of the completed pull result can't be reached with the keyboard.",
            result.GetProperty("NoKeyboard").GetString());
        Assert.Equal(1, result.GetProperty("RestoredAfterFailure").GetInt32());
    }

    [Fact]
    public async Task AFramedResultTakesTheFramingPathAndAnUnframedOneKeepsTheOldCheck()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-OperationOutcome", "Set-OutcomeSeen", .. OutcomeTimeoutFunctions],
            outcomeFramingFakes + """

            function Test-ElementText($Element, [string] $Text) { $true }
            function Test-OutcomeSeverity($Bar, [string] $Severity) { $true }
            $script:framed = @()
            function Assert-OutcomeFraming([string] $Mode, [string] $Id, [string] $Title, [string] $Message, [string] $Label, $Framing, [bool] $OffersRefresh) {
                $script:framed += "$Mode|$Label|$OffersRefresh"
            }
            $script:mode = 'Pair'
            function Get-OutcomeFramingNow($Framing) { if ($Framing) { $script:mode } else { 'Legacy' } }
            $framing = [pscustomobject]@{ ButtonIds = @('ImagesPullOpenButton'); WholeButtonHeight = 93; Short = $true }

            Set-Page @{ ViewBottom = 456; Bar = @(170, 456) }
            $script:byId.Remove('ImagesOutcomeRefresh')
            Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'load' -Framing $framing
            $framedPair = @($script:framed)
            $script:mode = 'First'
            Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'load' -Framing $framing
            $framedFirst = @($script:framed)

            # Without a framing the old check stays: the text and the refresh button on screen together.
            Set-Page
            $script:framed = @()
            Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'completed pull' -OffersRefresh
            $unframed = @($script:framed).Count
            Set-Page @{ ViewBottom = 400 }
            $legacyCut = try { Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'completed pull' -OffersRefresh; 'passed' } catch { $_.Exception.Message }

            [pscustomobject]@{
                FramedPair = $framedPair; FramedFirst = $framedFirst; Unframed = $unframed; LegacyCut = $legacyCut
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Outcome routing failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("Pair|load|False",
            Assert.Single(result.GetProperty("FramedPair").EnumerateArray()).GetString());
        Assert.Equal("Pair|load|False,First|load|False",
            string.Join(',', result.GetProperty("FramedFirst").EnumerateArray().Select(e => e.GetString())));
        Assert.Equal(0, result.GetProperty("Unframed").GetInt32());
        Assert.Equal(
            "Timed out waiting for the completed pull result text and its refresh button on screen together.",
            result.GetProperty("LegacyCut").GetString());
    }

    [Fact]
    public void TheImagesJourneysPassTheirButtonsAndTheLegacyChecksAreOnlyForTheOldCases()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        Assert.Contains(
            "$pullFraming = New-OutcomeFraming @('ImagesPullOpenButton') $wholePullHeight -Short", pull, StringComparison.Ordinal);
        Assert.Contains(
            "$failedPullFraming = New-OutcomeFraming @('ImagesPullOpenButton') $wholePullHeight\n", pull, StringComparison.Ordinal);
        foreach (var call in new[]
        {
            "'completed pull' -OffersRefresh -Framing $pullFraming",
            "'pull after Refresh inventory' -Framing $pullFraming",
            "'pull before its failed refresh' -OffersRefresh -Framing $pullFraming",
            "$failedRefreshTrace $refreshTrace 2 2 -AtMinimumSize -Framing $pullFraming",
            "'failed pull' -OffersRefresh -Framing $failedPullFraming",
            "$canceledStatus 'canceled pull' -OffersRefresh -Framing $pullFraming"
        })
            Assert.Contains(call, pull, StringComparison.Ordinal);

        // The harness scrolls the button and the result into view itself only where no framing is asked for.
        var legacyBlock = pull.IndexOf("if ((Get-OutcomeFramingNow $pullFraming) -eq 'Legacy') {", StringComparison.Ordinal);
        var firstScroll = pull.IndexOf(
            "Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the Pull image button in the completed framing'", StringComparison.Ordinal);
        var shared = pull.IndexOf("'the Pull image button and result notice share one viewport'", StringComparison.Ordinal);
        Assert.True(legacyBlock > 0 && firstScroll > legacyBlock && shared > firstScroll,
            "the harness' own scrolling of the completed pull must sit inside the Legacy case");
        Assert.True(pull.IndexOf("Save-DetailsScreenshot 'image-pull-completed'", shared, StringComparison.Ordinal) > shared);
        Assert.Contains(
            "if ((Get-OutcomeFramingNow $failedPullFraming) -eq 'Legacy' -and -not $PseudoLocale) {\n        Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' 'failed pull' $failedNotice\n    }",
            pull, StringComparison.Ordinal);

        var load = FunctionBody(source, "function Assert-ImageLoadJourney {");
        Assert.Contains(
            "$loadFraming = New-OutcomeFraming @('ImagesLoadOpenButton') $loadButton.Current.BoundingRectangle.Height -Short",
            load, StringComparison.Ordinal);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Count(load, @"Assert-OperationOutcome 'ImagesOutcome'"));
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Count(load, @"-Framing \$loadFraming"));

        var recovery = FunctionBody(source, "function Assert-FailedRefreshRecovery(");
        Assert.Contains("\"$Label with a failed refresh\" -OffersRefresh -Framing $Framing", recovery, StringComparison.Ordinal);
        Assert.Contains("\"$Label after Refresh inventory\" -Framing $Framing", recovery, StringComparison.Ordinal);
    }

    // A page without buttons to keep with its result (Volumes, Containers, Networks) keeps the old check, except at the
    // smallest window at 200% text and above: a result in a language with long words can be taller there than the room that
    // its controls get (-Volumes -PseudoLocale, wave1m-t200: a viewport of 166 DIP for a result of about 250).
    [Fact]
    public async Task APageWithoutButtonsShowsItsResultWholeOrFromTheTopOnlyWhereTheRoomIsShort()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-OutcomeFramingModeWithoutButtons", "Get-OutcomeFramingMode", "New-OutcomeFraming", "New-OutcomeFramingWithoutButtons",
                "Get-OutcomeFramingNow"],
            """
            Add-Type -AssemblyName WindowsBase
            function Mode($scale, $width, $english, $short) { Get-OutcomeFramingModeWithoutButtons $scale $width $english $short }
            $script:nativeScale = [pscustomobject]@{ Text = 2.0; Rasterization = 2.0 }
            function Get-NativeScale { $script:nativeScale }
            $script:PseudoLocale = $false
            $script:Language = ''
            $window = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1800, 1280) } }
            function Now($framing) { Get-OutcomeFramingNow $framing }
            $pull = New-OutcomeFraming @('ImagesPullOpenButton') 93 -Short
            $none = New-OutcomeFramingWithoutButtons

            $inEnglish = [pscustomobject]@{ Without = Now $none; Pull = Now $pull; Unframed = Now $null }
            $script:PseudoLocale = $true
            $inPseudo = [pscustomobject]@{ Without = Now $none; Pull = Now $pull; Unframed = Now $null }
            $script:nativeScale = [pscustomobject]@{ Text = 1.0; Rasterization = 2.0 }
            $inPseudo100 = Now $none

            [pscustomobject]@{
                DefaultWindow = @(foreach ($scale in 1.0, 2.0, 3.0) { foreach ($english in $true, $false) { foreach ($short in $true, $false) {
                    Mode $scale 1200 $english $short } } }) | Select-Object -Unique
                LeastDefaultWidth = Mode 2.0 1000 $false $false
                SmallestBelow200 = @(foreach ($english in $true, $false) { Mode 1.5 900 $english $false }) | Select-Object -Unique
                SmallestEnglishShort = Mode 2.0 900 $true $true
                SmallestEnglishLong = Mode 2.0 900 $true $false
                SmallestOtherLanguage = Mode 2.0 900 $false $true
                Smallest300 = Mode 3.0 900 $false $true
                Narrow = Mode 2.0 800 $false $true
                English = $inEnglish; Pseudo = $inPseudo; Pseudo100 = $inPseudo100
            } | ConvertTo-Json -Compress -Depth 4
            """);

        Assert.True(run.ExitCode == 0, $"The framing mode run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var modes = document.RootElement;
        string Mode(string name) => modes.GetProperty(name).GetString()!;
        // The default window, below 200% text, and a short English result at the smallest window keep the old check.
        Assert.Equal("Legacy", Mode("DefaultWindow"));
        Assert.Equal("Legacy", Mode("LeastDefaultWidth"));
        Assert.Equal("Legacy", Mode("SmallestBelow200"));
        Assert.Equal("Legacy", Mode("SmallestEnglishShort"));
        // At the smallest window from 200% text on, any other result is shown whole or from its top.
        Assert.Equal("Top", Mode("SmallestEnglishLong"));
        Assert.Equal("Top", Mode("SmallestOtherLanguage"));
        Assert.Equal("Top", Mode("Smallest300"));
        Assert.Equal("Top", Mode("Narrow"));

        // The mode that a result is checked in follows its framing: no buttons, one button, or no framing at all.
        string Framed(string group, string framing) => modes.GetProperty(group).GetProperty(framing).GetString()!;
        Assert.Equal("Legacy", Framed("English", "Without"));
        Assert.Equal("Whole", Framed("English", "Pull"));
        Assert.Equal("Legacy", Framed("English", "Unframed"));
        Assert.Equal("Top", Framed("Pseudo", "Without"));
        Assert.Equal("First", Framed("Pseudo", "Pull"));
        Assert.Equal("Legacy", Framed("Pseudo", "Unframed"));
        Assert.Equal("Legacy", Mode("Pseudo100"));
    }

    // At the smallest window, in a language with long words, the controls of Volumes had 166 DIP for a result of about 250:
    // the page scrolled the result to its top (title 12 DIP below the top of the view) and the Refresh inventory button was
    // below the view. That is the result as the page shows it when it can't show it whole. The check asks for the button to
    // be within reach, by scrolling and by keyboard, and still fails a result that is neither whole nor at the top.
    [Fact]
    public async Task AResultThatIsTallerThanTheRoomPassesTheTopCheckWhenItStartsAtTheTopAndItsButtonIsWithinReach()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            function PageOf([string] $Id, [hashtable] $Overrides) {
                Set-Page $Overrides
                $script:byId["$Id"] = $script:byId['ImagesOutcome']
                $script:byId["${Id}Refresh"] = $script:byId['ImagesOutcomeRefresh']
                $script:byId.Remove('ImagesOutcome'); $script:byId.Remove('ImagesOutcomeRefresh')
            }
            $none = New-OutcomeFramingWithoutButtons
            function Check([string] $Mode, [bool] $OffersRefresh = $true) {
                try { Assert-OutcomeFraming $Mode 'VolumesOutcome' 'T' 'M' 'volume Delete' $none $OffersRefresh; 'passed' }
                catch { $_.Exception.Message }
            }
            # The viewport is 332 px (166 DIP). The result starts 24 px (12 DIP) below its top, and its Refresh inventory
            # button, 262 to 350 px, is cut off by the view. The title is whole.
            function TallerThanTheRoom { PageOf 'VolumesOutcome' @{ ViewBottom = 332; Bar = @(0, 500); Title = @(24, 90)
                Message = @(92, 224); Refresh = @(262, 350, $false) } }

            TallerThanTheRoom
            $top = Check 'Top'
            $topReachedList = @($script:reached)
            $topMeasured = @($script:log | Where-Object { $_ -like 'MEASURED: the volume Delete result, framing Top*' }).Count
            # The check of Whole fails it: its Refresh inventory button is cut off.
            TallerThanTheRoom
            $whole = Check 'Whole'

            # A result that is whole needs nothing more: the button is in view and nothing is reached. It starts 103.5 DIP
            # below the top of the view, so First, which asks for the pair or the top, fails it: it has no buttons to pair.
            PageOf 'VolumesOutcome' @{}
            $script:reached = @()
            $fits = Check 'Top'
            $fitsReached = $script:reached.Count
            PageOf 'VolumesOutcome' @{}
            $first = Check 'First'

            # Neither whole nor at the top: the title is 83.5 DIP below the top of the view, and the button is cut off.
            PageOf 'VolumesOutcome' @{ ViewBottom = 332; Bar = @(0, 500); Title = @(167, 233); Message = @(235, 301); Refresh = @(360, 448, $true) }
            $lost = Check 'Top'
            # A title that is cut off is no start at the top either.
            PageOf 'VolumesOutcome' @{ ViewBottom = 332; Bar = @(0, 500); Title = @(-30, 36); Message = @(92, 224); Refresh = @(262, 350, $true) }
            $cutTitle = Check 'Top'
            # A result without a button needs none to be within reach.
            PageOf 'VolumesOutcome' @{ ViewBottom = 332; Bar = @(0, 500); Title = @(24, 90); Message = @(92, 224); Refresh = @(0, 0, $true) }
            $script:byId.Remove('VolumesOutcomeRefresh'); $script:reached = @()
            $noButton = Check 'Top' $false
            $noButtonReached = $script:reached.Count

            [pscustomobject]@{
                Top = $top; Reached = $topReachedList; Measured = $topMeasured; First = $first; Whole = $whole
                Fits = $fits; FitsReached = $fitsReached; Lost = $lost; CutTitle = $cutTitle
                NoButton = $noButton; NoButtonReached = $noButtonReached
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The top check run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal("passed", result.GetProperty("Top").GetString());
        Assert.Equal(
            "the Refresh inventory button of the volume Delete result, reached by scrolling and focus",
            Assert.Single(result.GetProperty("Reached").EnumerateArray()).GetString());
        Assert.Equal(1, result.GetProperty("Measured").GetInt32());
        // Without buttons to keep with it, the pair is never there: a result that is whole but starts well below the top
        // passes Top, and the check that asks for the pair or the top fails it. A result that is cut off is not whole.
        Assert.Equal("Timed out waiting for the volume Delete result in view as 'First' requires.", result.GetProperty("First").GetString());
        Assert.Equal("Timed out waiting for the volume Delete result in view as 'Whole' requires.", result.GetProperty("Whole").GetString());
        Assert.Equal("passed", result.GetProperty("Fits").GetString());
        Assert.Equal(0, result.GetProperty("FitsReached").GetInt32());
        const string unmet = "Timed out waiting for the volume Delete result in view as 'Top' requires.";
        Assert.Equal(unmet, result.GetProperty("Lost").GetString());
        Assert.Equal(unmet, result.GetProperty("CutTitle").GetString());
        Assert.Equal("passed", result.GetProperty("NoButton").GetString());
        Assert.Equal(0, result.GetProperty("NoButtonReached").GetInt32());
    }

    // The controls of Volumes at 200% text in the smallest window, scrolled to a result that is taller than the room, with the
    // numbers of a VM run in the pseudo-locale. The result starts at the top of what the viewer shows, its title 15 DIP below.
    // UI Automation gave the viewer a rectangle that starts 54 DIP higher, so the title read as 69 and the check for the top
    // failed. The app publishes the height that the viewer really shows, 186 DIP. On Images the rectangle ends 58 DIP lower
    // instead (the numbers of a hosted run), so the bar tells at which edge the view is: what shows of it is inside the view.
    [Fact]
    public async Task TheViewOfAScrolledViewerHasTheHeightThatTheAppPublishesAtTheEdgeThatHoldsTheResult()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            OutcomeFramingFunctions,
            outcomeFramingFakes + """

            $scroll = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalScrollPercent = 23.49; VerticalViewSize = 28.62 } }
            $scroll | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value { param($Horizontal, $Vertical) }
            $viewer = [pscustomobject]@{ Current = [pscustomobject]@{
                AutomationId = 'VolumesControlsViewport'; BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1500, 480) } }
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = $scroll; $true }.GetNewClosure())
            $script:viewers = @($viewer)
            $none = New-OutcomeFramingWithoutButtons
            function Check([string] $Label, [int[]] $Title = @(138, 271), [string] $Published = 'VolumesControlsViewport:Viewport=790x186,Extent=790x650') {
                Set-Page @{ ViewBottom = 480; Bar = @(108, 480); Title = $Title; Message = @(276, 409); Refresh = @(436, 480, $false) }
                $script:byId['VolumesOutcome'] = $script:byId['ImagesOutcome']
                $script:byId['VolumesOutcomeRefresh'] = $script:byId['ImagesOutcomeRefresh']
                $script:byId['PageTitle'] = [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus =
                    "NativeSmoke;Reads=0;Frame=790x352;Scrolls=$Published,Offset=0x109,Scrollable=0x464|VolumeInventory/ScrollViewer:Viewport=790x112,Extent=790x4060,Offset=0x0,Scrollable=0x3948;Close=" } }
                try { Assert-OutcomeFraming 'Top' 'VolumesOutcome' 'T' 'M' $Label $none $true; 'passed' }
                catch { $_.Exception.Message }
            }

            $atTheTop = Check 'at the top'
            $measured = @($script:log | Where-Object { $_ -like 'MEASURED: the at the top result*' })

            # The rectangle of the viewer is 58 DIP too tall at its lower edge.
            function CheckImages([string] $Label, [string] $Mode, [double] $ViewDip, [double] $ShownDip, [hashtable] $Parts) {
                Set-Page ($Parts + @{ ViewBottom = 2 * $ViewDip })
                $viewer.Current.AutomationId = 'ImagesControlsViewport'
                $viewer.Current.BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1500, 2 * $ViewDip)
                $extent = [Math]::Round(100 * $ShownDip / $scroll.Current.VerticalViewSize, 1)
                $script:byId['PageTitle'] = [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus =
                    "NativeSmoke;Reads=0;Scrolls=ImagesControlsViewport:Viewport=787x$ShownDip,Extent=787x$extent,Offset=0x181,Scrollable=0x286;Close=" } }
                try { Assert-OutcomeFraming $Mode 'ImagesOutcome' 'T' 'M' $Label (New-OutcomeFraming @('ImagesPullOpenButton') 93 -Short) $true; 'passed' }
                catch { $_.Exception.Message }
            }
            # A result that is taller than the room fills the view down to the true lower edge, 200 DIP below the top.
            $filled = @{ Bar = @(0, 400); Title = @(32, 100); Message = @(104, 238); Refresh = @(260, 354, $false); Button = @(0, 0, $true) }
            $belowTheEdge = CheckImages 'filled view' 'First' 258 200 $filled
            $belowMeasured = @($script:log | Where-Object { $_ -like 'MEASURED: the filled view result*' })
            # A bar in the middle fits both edges, so the rectangle stays, and the Pull image button above it is in view.
            $middle = @{ Bar = @(228, 562); Title = @(260, 328); Message = @(330, 398); Refresh = @(428, 522, $false); Button = @(82, 176, $false) }
            $inTheMiddle = CheckImages 'middle of the view' 'Pair' 339 281 $middle
            $viewer.Current.AutomationId = 'VolumesControlsViewport'
            $viewer.Current.BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1500, 480)

            [pscustomobject]@{
                AtTheTop = $atTheTop; Measured = $measured
                BelowTheEdge = $belowTheEdge; BelowMeasured = $belowMeasured; InTheMiddle = $inTheMiddle
                # 60 DIP below the top is not at the top.
                Low = Check 'low title' @(228, 361)
                # The first line of the title is scrolled away. What is left is more than a line, and starts where the bar is cut off.
                Cut = Check 'cut title' @(108, 189)
                # Nothing is published for this viewer, or it was published before the last layout, or it is more than UI Automation has.
                Unknown = Check 'unknown viewer' -Published 'OtherViewport:Viewport=790x186,Extent=790x650'
                Stale = Check 'stale height' -Published 'VolumesControlsViewport:Viewport=790x120,Extent=790x650'
                Taller = Check 'taller height' -Published 'VolumesControlsViewport:Viewport=790x300,Extent=790x1048'
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The view of a scrolled viewer run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.True("passed" == result.GetProperty("AtTheTop").GetString(), run.Error);
        Assert.Contains("title 15 DIP from the top", Assert.Single(result.GetProperty("Measured").EnumerateArray()).GetString());
        Assert.True("passed" == result.GetProperty("BelowTheEdge").GetString(), run.Error);
        Assert.Contains("view=0,0,1500,400; title 16 DIP from the top",
            Assert.Single(result.GetProperty("BelowMeasured").EnumerateArray()).GetString());
        Assert.True("passed" == result.GetProperty("InTheMiddle").GetString(), run.Error);
        foreach (var (name, label) in new[]
            { ("Low", "low title"), ("Cut", "cut title"), ("Unknown", "unknown viewer"), ("Stale", "stale height"), ("Taller", "taller height") })
            Assert.Equal($"Timed out waiting for the {label} result in view as 'Top' requires.", result.GetProperty(name).GetString());
        // A failed run prints the rectangle that UI Automation gave where it is not the one that the check used.
        Assert.Contains("; UiaView=0,0,1500,480", run.Error, StringComparison.Ordinal);
    }

    // A timeout used to say nothing of why. It now prints what the last reading saw (which parts were whole, where the bar
    // ends, how tall the parts and the buttons are, and where the viewer is scrolled to) and saves the window, and the
    // error that it throws is the same as before. A failure that is no timeout prints nothing of this.
    [Fact]
    public async Task ATimeoutPrintsWhatTheLastReadingSawAndWhereTheViewerWasScrolledTo()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [.. OutcomeFramingFunctions, "Assert-OperationOutcome", "Set-OutcomeSeen", "Assert-OutcomeBottomEdgeOnScreen"],
            outcomeFramingFakes + """

            [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::InvariantCulture
            function Test-ElementText($Element, [string] $Text) { $true }
            function Test-OutcomeSeverity($Bar, [string] $Severity) { $true }
            function Get-OutcomeFramingNow($Framing) { 'Legacy' }
            # A viewer of 288 DIP (576 px) over 400 DIP of content, scrolled by a quarter of the 112 DIP that it can scroll.
            $viewer = [pscustomobject]@{ Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 1500, 576) } }
            $scroll = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalScrollPercent = 25.0; VerticalViewSize = 72.0 } }
            $viewer | Add-Member -MemberType ScriptMethod -Name TryGetCurrentPattern -Value ({
                param($Pattern, [ref] $Out) $Out.Value = $scroll; $true }.GetNewClosure())
            $script:viewers = @($viewer)
            $script:shots = @()
            function Save-DetailsScreenshot([string] $Name) { $script:shots += $Name }
            function Frame([string] $Label, [string] $Mode = 'Pair') {
                $framing = New-OutcomeFraming @('ImagesPullOpenButton') 93 -Short
                try { Assert-OutcomeFraming $Mode 'ImagesOutcome' 'T' 'M' $Label $framing $true; 'passed' }
                catch { $_.Exception.Message }
            }

            # The Pull image button is above the view, so the pair is never there.
            Set-Page @{ Button = @(-100, -7, $true) }
            $buttonAbove = Frame 'button above'
            # The bar is gone: nothing was ever read.
            $script:byId = @{}
            $barGone = Frame 'bar gone'
            # A mode that doesn't exist is no timeout, and says nothing of one.
            Set-Page
            $badMode = Frame 'bad mode' 'Nope'
            # A window that can't be saved does not hide the timeout.
            function Save-DetailsScreenshot([string] $Name) { throw 'The window is gone.' }
            Set-Page @{ Button = @(-100, -7, $true) }
            $noWindow = Frame 'no window'
            $savedBeforeTheOthers = @($script:shots)

            # The old check of a result: its text and its button on screen together. The refresh button is below the view.
            function Save-DetailsScreenshot([string] $Name) { $script:shots += $Name }
            Set-Page @{ ViewBottom = 400 }
            $legacy = try { Assert-OperationOutcome 'ImagesOutcome' 'Success' 'T' 'M' 'legacy result' -OffersRefresh; 'passed' } catch { $_.Exception.Message }

            # The bottom edge of a bar that is cut off 2 DIP below its button.
            Set-Page @{ ViewBottom = 452; Bar = @(170, 452) }
            $bottomEdge = try { Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' 'bottom edge' 'M'; 'passed' } catch { $_.Exception.Message }

            [pscustomobject]@{
                ButtonAbove = $buttonAbove; BarGone = $barGone; BadMode = $badMode; NoWindow = $noWindow
                SavedBeforeTheOthers = $savedBeforeTheOthers; Legacy = $legacy; BottomEdge = $bottomEdge
                Shots = @($script:shots)
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The timeout diagnosis run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        // The errors are the ones that the checks threw before.
        Assert.Equal("Timed out waiting for the button above result in view as 'Pair' requires.", result.GetProperty("ButtonAbove").GetString());
        Assert.Equal("Timed out waiting for the bar gone result in view as 'Pair' requires.", result.GetProperty("BarGone").GetString());
        Assert.Equal("Unknown result framing 'Nope'.", result.GetProperty("BadMode").GetString());
        Assert.Equal("Timed out waiting for the no window result in view as 'Pair' requires.", result.GetProperty("NoWindow").GetString());
        Assert.Equal(
            "Timed out waiting for the legacy result result text and its refresh button on screen together.",
            result.GetProperty("Legacy").GetString());
        Assert.Equal(
            "Timed out waiting for the bottom edge of the bottom edge result on screen below its refresh button.",
            result.GetProperty("BottomEdge").GetString());

        var error = run.Error.ReplaceLineEndings("\n");
        var timedOut = error.Split('\n').Single(line => line.StartsWith("OutcomeFramingTimedOut; Label=button above;", StringComparison.Ordinal));
        // What was whole: the text is, and the button is not. Where the bar is, how tall each part is, and where the viewer is.
        Assert.Contains("; Mode=Pair; View=", timedOut, StringComparison.Ordinal);
        Assert.Contains("TitleWhole=True; MessageWhole=True; LastLineWhole=True; RefreshWhole=True;", timedOut, StringComparison.Ordinal);
        Assert.Contains("ButtonsWhole=False;", timedOut, StringComparison.Ordinal);
        Assert.Contains("BarTopDip=85.0; BarHeightDip=162.5; TitleHeightDip=33.0; MessageHeightDip=33.0; RefreshHeightDip=44.0;", timedOut, StringComparison.Ordinal);
        Assert.Contains("Buttons=[ImagesPullOpenButton(whole=False; inView=False; heightDip=46.5)];", timedOut, StringComparison.Ordinal);
        Assert.EndsWith("Scroll=[offsetDip=28.0; viewportDip=288.0; extentDip=400.0]", timedOut, StringComparison.Ordinal);
        Assert.Contains("OutcomeFramingTimedOut; Label=bar gone; Mode=Pair; the result was never read", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Label=bad mode", error, StringComparison.Ordinal);
        Assert.Contains("OutcomeTimeoutScreenshotFailed; Label=no window", error, StringComparison.Ordinal);

        var legacy = error.Split('\n').Single(line => line.StartsWith("OutcomeLegacyTimedOut; Label=legacy result;", StringComparison.Ordinal));
        Assert.Contains("Title(inView=True; heightDip=33.0 of 28.0; topDip=103.5)", legacy, StringComparison.Ordinal);
        Assert.Contains("Message(inView=True; heightDip=33.0 of 28.0; topDip=137.5)", legacy, StringComparison.Ordinal);
        Assert.Contains("Refresh(inView=False; heightDip=44.0 of 30.0; topDip=180.0)", legacy, StringComparison.Ordinal);
        Assert.EndsWith("Scroll=[offsetDip=28.0; viewportDip=288.0; extentDip=400.0]", legacy, StringComparison.Ordinal);
        Assert.Contains("OutcomeBottomEdgeTimedOut; Label=bottom edge; BottomGapDip=2.0; LeastGapDip=12;", error, StringComparison.Ordinal);

        // The window is saved by what the check was about, once for each timeout that could save it.
        Assert.Equal(["outcome-timed-out-button-above", "outcome-timed-out-bar-gone"],
            result.GetProperty("SavedBeforeTheOthers").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(
            ["outcome-timed-out-button-above", "outcome-timed-out-bar-gone", "outcome-timed-out-legacy-result", "outcome-timed-out-bottom-edge"],
            result.GetProperty("Shots").EnumerateArray().Select(e => e.GetString()!));
    }
}
