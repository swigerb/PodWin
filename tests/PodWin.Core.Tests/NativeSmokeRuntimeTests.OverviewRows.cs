namespace PodWin.Core.Tests;

// The Created row of the Container details Overview (#342, #330). The rows of the cards come from an ItemsRepeater, which holds
// only the rows near the part of the Overview that shows, and UI Automation does not see the others. The step runs only in the
// VM and on the hosted runners. Here the real functions of the harness run in PowerShell against fake elements.
public sealed partial class NativeSmokeRuntimeTests
{
    // The scroll viewer of the Overview, as far as the lookup uses it: it says whether and how far it scrolls, keeps the requests
    // that it got, and is where it was asked to go.
    private const string overviewFakeClasses = """
        class FakeScrollInfo {
            [bool] $VerticallyScrollable = $true
            [double] $VerticalScrollPercent = 62
        }
        class FakeScroll {
            [FakeScrollInfo] $Current = [FakeScrollInfo]::new()
            [System.Collections.ArrayList] $Requests = [System.Collections.ArrayList]::new()
            [void] SetScrollPercent([double] $horizontal, [double] $vertical) {
                [void] $this.Requests.Add("$horizontal/$vertical")
                $this.Current.VerticalScrollPercent = $vertical
            }
        }
        class FakeViewer {
            [FakeScroll] $Scroll
            [bool] TryGetCurrentPattern([object] $pattern, [ref] $found) {
                $found.Value = $this.Scroll
                return $true
            }
        }
        """;

    // After the published ports the dialog shows a part far from the first rows, and the Created row was not in the tree for the
    // whole wait of 30 seconds (hosted run of 4507de07 at 200% text with High Contrast, second opening). A person scrolls up. The
    // lookup asks the Overview to go to its top while the row is missing and the Overview is away from it, and only then.
    [Fact]
    public async Task TheLookupOfAMissingRuntimeImageRowScrollsTheOverviewToItsTopOnlyWhileItIsAwayFromIt()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Test-UiElementUnavailable", "Find-RuntimeImageRow"],
            overviewFakeClasses + """

            $script:held = $false
            $script:card = $true
            $script:viewer = $null
            $script:viewerCalls = 0
            $script:viewerFailure = $null
            $script:notes = @()
            function Write-Host { $script:notes += ($args -join ' ') }
            function By-Id([string] $Id) {
                if ($Id -ceq 'ContainerDetailsRuntimeImageValue_Created') {
                    if ($script:held) { return [pscustomobject]@{ Name = 'Created' } }
                    return $null
                }
                if ($Id -ceq 'ContainerDetailsRuntimeImageCard' -and $script:card) { return [pscustomobject]@{ Name = 'card' } }
                $null
            }
            function Get-ScrollViewport($Element) {
                $script:viewerCalls++
                if ($script:viewerFailure) { throw $script:viewerFailure }
                $script:viewer
            }
            function Try-Case([string] $Name, [bool] $Held, [bool] $Card, [bool] $HasViewer, [bool] $Scrollable,
                    [double] $Percent, $Failure = $null) {
                $script:held = $Held
                $script:card = $Card
                $script:viewerCalls = 0
                $script:viewerFailure = $Failure
                $script:notes = @()
                $scroll = [FakeScroll]::new()
                $scroll.Current.VerticallyScrollable = $Scrollable
                $scroll.Current.VerticalScrollPercent = $Percent
                $script:viewer = $null
                if ($HasViewer) {
                    $script:viewer = [FakeViewer]::new()
                    $script:viewer.Scroll = $scroll
                }
                $summary = { "requests=$($scroll.Requests -join ',');viewer=$script:viewerCalls;notes=$($script:notes.Count)" }
                try {
                    $found = Find-RuntimeImageRow 'ContainerDetailsRuntimeImageValue_Created'
                    "$Name=returned=$($null -ne $found);" + (& $summary)
                }
                catch { "$Name=failed: $($_.Exception.Message);" + (& $summary) }
            }

            Try-Case 'held' $true $true $true $true 62
            Try-Case 'away-from-the-top' $false $true $true $true 62
            Try-Case 'at-the-top' $false $true $true $true 0
            Try-Case 'not-scrollable' $false $true $true $false 62
            Try-Case 'no-card' $false $false $true $true 62
            Try-Case 'no-viewer' $false $true $false $true 62
            Try-Case 'element-unavailable' $false $true $true $true 62 ([System.Windows.Automation.ElementNotAvailableException]::new())
            Try-Case 'another-error' $false $true $true $true 62 ([InvalidOperationException]::new('boom'))
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        // A row that the card holds is returned as it is, and the Overview is not even looked at.
        Assert.Equal("returned=True;requests=;viewer=0;notes=0", results["held"]);
        // The row is missing and the Overview is away from its top: one request, to the top and with the horizontal position
        // left alone (NoScroll is -1), and a note. The lookup answers nothing, so the wait that called it looks again.
        Assert.Equal("returned=False;requests=-1/0;viewer=1;notes=1", results["away-from-the-top"]);
        // Nothing to ask for when the Overview is at its top, does not scroll, or is not there to ask.
        foreach (var name in new[] { "at-the-top", "not-scrollable", "no-viewer", "element-unavailable" })
            Assert.True(results[name] == "returned=False;requests=;viewer=1;notes=0", $"{name}: {results[name]}");
        Assert.Equal("returned=False;requests=;viewer=0;notes=0", results["no-card"]);
        // An element that went away is not an error of the step, because the next look finds it again. Any other error is.
        Assert.Equal("failed: boom;requests=;viewer=1;notes=0", results["another-error"]);
    }

    // The step as a whole, with the real wait of the harness: the row appears a few looks after the Overview went back to its top,
    // and the wait then settles on it. The step as it was waited for the whole timeout and could not succeed, because nothing
    // moved the Overview.
    [Fact]
    public async Task TheCreatedStepSettlesOnceTheOverviewWentBackToTheRowAndTheStepAsItWasNeverCouldHaveDone()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-InViewport", "Test-RectInside", "Test-UiElementUnavailable", "Find-RuntimeImageRow"],
            overviewFakeClasses + """

            Add-Type -AssemblyName WindowsBase
            $TimeoutSeconds = 2
            function Assert-Running { }
            function Write-Host { }
            $viewport = [System.Windows.Rect]::new(100, 100, 400, 300)
            $script:row = [pscustomobject]@{
                Current = [pscustomobject]@{
                    IsOffscreen = $false
                    IsKeyboardFocusable = $false
                    BoundingRectangle = [System.Windows.Rect]::new(150, 150, 100, 40)
                }
            }
            $script:row | Add-Member -MemberType ScriptMethod -Name GetSupportedPatterns -Value { @() }
            $script:row | Add-Member -MemberType ScriptMethod -Name SetFocus -Value { }
            $script:scroll = [FakeScroll]::new()
            $script:viewer = [FakeViewer]::new()
            $script:looks = 0
            $script:lag = 2
            function By-Id([string] $Id) {
                if ($Id -ceq 'ContainerDetailsRuntimeImageCard') { return [pscustomobject]@{ Name = 'card' } }
                if ($Id -cne 'ContainerDetailsRuntimeImageValue_Created') { return $null }
                # The repeater holds the row only once the Overview is back at its top, and a few looks later.
                if ($script:scroll.Requests.Count -eq 0) { return $null }
                $script:looks++
                if ($script:looks -le $script:lag) { return $null }
                $script:row
            }
            function Get-ScrollViewport($Element) { $script:viewer }
            function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Description) {
                [pscustomobject]@{ Element = $Element; Rect = $viewport; Viewers = @() }
            }
            function Try-Case([string] $Name, [scriptblock] $Find) {
                $script:scroll = [FakeScroll]::new()
                $script:viewer.Scroll = $script:scroll
                $script:looks = 0
                try {
                    $found = Wait-InViewport $Find 'localized Created value'
                    "$Name=passed;requests=$($script:scroll.Requests -join ',');row=$($null -ne $found)"
                }
                catch { "$Name=failed: $($_.Exception.Message);requests=$($script:scroll.Requests -join ',')" }
            }

            Try-Case 'the-step-as-it-was' { By-Id 'ContainerDetailsRuntimeImageValue_Created' }
            Try-Case 'the-step-now' { Find-RuntimeImageRow 'ContainerDetailsRuntimeImageValue_Created' }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal(
            "failed: localized Created value must settle with positive, on-screen bounds wholly inside its viewport.;requests=",
            results["the-step-as-it-was"]);
        Assert.Contains("ViewportWaitFailed; State=element not found; no element; Target=localized Created value",
            run.Error, StringComparison.Ordinal);
        Assert.Equal("passed;requests=-1/0;row=True", results["the-step-now"]);
    }

    // The step asks for the row through the lookup and checks everything after it that it checked before: the text is localized,
    // the raw timestamp is exact, the row is wholly inside the window, and the alignment of the cards follows.
    [Fact]
    public void TheCreatedStepFindsTheRowThroughTheLookupAndStillChecksWhatItCheckedBefore()
    {
        var source = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var step = FunctionBody(source, "function Assert-ContainerDetails {");

        var lookup = step.IndexOf(
            "$created = Wait-InViewport {\n            Find-RuntimeImageRow 'ContainerDetailsRuntimeImageValue_Created'\n" +
            "        } 'localized Created value'", StringComparison.Ordinal);
        var localized = step.IndexOf(
            "if ((Read-ElementText $created).Contains('T00:00:00Z'))", lookup, StringComparison.Ordinal);
        var rawText = step.IndexOf("$rawCreated = $created.Current.HelpText", localized, StringComparison.Ordinal);
        var rawIso = step.IndexOf(
            "Assert-RawIso8601Timestamp $rawCreated '2026-01-01T00:00:00Z'", rawText, StringComparison.Ordinal);
        var bounds = step.IndexOf(
            "Assert-VisibleBounds $created $window.Current.BoundingRectangle 'structured overview'", rawIso,
            StringComparison.Ordinal);
        var alignment = step.IndexOf("Assert-ContainerOverviewAlignment", bounds, StringComparison.Ordinal);
        Assert.True(lookup >= 0 && localized > lookup && rawText > localized && rawIso > rawText && bounds > rawIso &&
            alignment > bounds, "the Created step must find the row through the lookup, then check it as it always did");
        // No other look for the row: a plain look cannot find a row that the card does not hold.
        Assert.DoesNotContain("By-Id 'ContainerDetailsRuntimeImageValue_Created'", step, StringComparison.Ordinal);

        var finder = FunctionBody(source, "function Find-RuntimeImageRow(");
        var held = finder.IndexOf("if ($row) { return $row }", StringComparison.Ordinal);
        var scrolled = finder.IndexOf(
            "$scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)", held, StringComparison.Ordinal);
        Assert.True(held >= 0 && scrolled > held, "the Overview moves only for a row that the card does not hold");
        Assert.Contains("Get-ScrollViewport $card", finder, StringComparison.Ordinal);
        Assert.Contains("Test-UiElementUnavailable $_.Exception", finder, StringComparison.Ordinal);
    }
}
