using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// Resizing the window with a row selected keeps the row selected, the keyboard focus on its actions button and the row in
// view, also where the list changes between columns and stacked rows (the Volumes journey). The step runs in a live
// window in the QA VM and in hosted runs. These tests run the real step against a fake page that has the layout rule of
// the app, and break that page in the ways that the app could break, so that each one fails the step.
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] InventoryResizeFunctions =>
    [
        "Assert-InventoryRowSurvivesResize", "Assert-InventoryRowKept", "Get-InventoryRowReading",
        "Get-InventoryRowProblems", "Wait-InventoryLayoutSettled", "Get-InventoryResizeWidths",
        "New-InventoryResizeTarget", "Test-StackedRowsExpected", "Get-LastWholeInventoryRow",
        "Assert-InventoryColumnsLineUp"
    ];

    // A page of 40 volumes in a list of 400 DIP, in a window that has a navigation pane. The pane opens at 900 DIP and takes
    // 220 DIP and more at 100% text, 400 DIP at the most. The list is 923 DIP wide in a window of 1,200 DIP at 100% text and
    // 738 DIP at 200% text (the VM measured both), and rows stack below 760 DIP of list for each 100% of text. Rows are
    // 52 DIP high in columns and 76 DIP stacked, and the page brings the selected and focused row back to the top when a
    // layout change moves it out of view. UI Automation reports only the part of an element that shows: a list that ends in
    // the middle of a row reports that row with the height of its visible part, and an element below the list is off
    // screen. A Fault is a way for the page to break.
    private const string inventoryResizeFakes = """
        Add-Type -AssemblyName WindowsBase
        [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::InvariantCulture
        $script:log = [System.Collections.Generic.List[string]]::new()
        $script:resizes = [System.Collections.Generic.List[string]]::new()
        $script:aligned = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        function Test-UiElementUnavailable($Exception) { $false }
        $Maximize = $false
        $process = [pscustomobject]@{ MainWindowHandle = 1 }
        $window = New-Object psobject
        $window | Add-Member -MemberType ScriptProperty -Name Current -Value {
            [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(360, 116, $script:app.WidthPx, $script:app.HeightPx) } }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            for ($attempt = 0; $attempt -lt 3; $attempt++) { $result = & $Condition; if ($result) { return $result } }
            throw "Timed out waiting for $Description."
        }
        function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
            for ($attempt = 0; $attempt -lt 3; $attempt++) { $result = & $Condition; if ($result) { return $result } }
            $null
        }
        function Get-NativeScale { [pscustomobject]@{ Text = $script:app.Text; Rasterization = $script:app.Raster } }

        function Get-ListDip {
            $app = $script:app
            $widthDip = $app.WidthPx / $app.Raster
            $border = if ($app.Raster -ge 2) { 13 } else { 8 }
            $pane = if (($widthDip - $border) -ge $app.PaneOpensAt) { [Math]::Min(400, 220 * $app.Text) } else { 48 }
            $widthDip - $border - $pane - 49
        }
        function Get-RowHeightDip { if ($script:app.Stacked) { 76 } else { 52 } }
        function Get-RowTopDip([int] $Index) { $Index * (Get-RowHeightDip) - $script:app.Offset }
        function Get-AnchorIndex {
            foreach ($id in $script:app.Focus, $script:app.Selected) { if ($id -match '(\d+)$') { return [int] $Matches[1] } }
            -1
        }
        function Update-AppLayout {
            $app = $script:app
            $limit = 760 * [Math]::Max(1, $app.Text) + $(if ($app.Stacked) { 8 } else { 0 })
            $next = (Get-ListDip) -lt $limit
            if ($next -eq $app.Stacked) { return }
            $anchor = Get-AnchorIndex
            $app.Stacked = $next
            if ($app.Fault -eq 'LosesSelection') { $app.Selected = '' }
            if ($app.Fault -eq 'LosesFocus') { $app.Focus = 'VolumeInventory' }
            if ($app.Fault -ne 'ForgetsPlace' -and $anchor -ge 0) {
                $top = Get-RowTopDip $anchor
                if ($top -lt 0 -or $top + (Get-RowHeightDip) -gt $app.ListHeight) { $app.Offset = [double] ($anchor * (Get-RowHeightDip)) }
            }
        }
        function New-App([double] $Text = 1.0, [double] $Raster = 1.0, [double] $WidthDip = 1200, [double] $HeightDip = 800,
                [string] $Fault = '', [double] $PaneOpensAt = 900, [double] $ListHeightDip = 400) {
            $script:app = @{
                Text = $Text; Raster = $Raster; WidthPx = $WidthDip * $Raster; HeightPx = $HeightDip * $Raster
                Fault = ''; PaneOpensAt = $PaneOpensAt; Stacked = $false; Offset = 0.0; Selected = ''; Focus = ''
                ListHeight = $ListHeightDip
            }
            Update-AppLayout
            $script:app.Fault = $Fault
            $script:log.Clear()
            $script:resizes.Clear()
            $script:aligned.Clear()
        }

        function New-FakeElement([string] $Id, [double] $LeftDip, [double] $TopDip, [double] $WidthDip, [double] $HeightDip) {
            $r = $script:app.Raster
            [pscustomobject]@{ Current = [pscustomobject]@{
                AutomationId = $Id; IsOffscreen = $false
                BoundingRectangle = [System.Windows.Rect]::new($LeftDip * $r, $TopDip * $r, $WidthDip * $r, $HeightDip * $r) } }
        }
        # What UI Automation reports of an element in the list: the part of it that shows, and off screen when none of it does.
        function New-ShownElement([string] $Id, [double] $LeftDip, [double] $TopDip, [double] $WidthDip, [double] $HeightDip) {
            $shownTop = [Math]::Max($TopDip, 0)
            $shownBottom = [Math]::Min($TopDip + $HeightDip, $script:app.ListHeight)
            $element = New-FakeElement $Id $LeftDip $shownTop $WidthDip ([Math]::Max($shownBottom - $shownTop, 0))
            $element.Current.IsOffscreen = $shownBottom -le $shownTop
            $element
        }
        # Closures keep only what the function that makes them holds, so the patterns come from functions of their own.
        function New-ScrollPattern($App) {
            $pattern = [pscustomobject]@{}
            $pattern | Add-Member -MemberType ScriptMethod -Name SetScrollPercent -Value ({
                param($Horizontal, $Vertical) $App.Offset = 10.0 * $Vertical }.GetNewClosure())
            $pattern
        }
        function New-SelectionPattern($App, [string] $Id) {
            $pattern = [pscustomobject]@{ Current = [pscustomobject]@{ IsSelected = ($App.Selected -eq $Id) } }
            $pattern | Add-Member -MemberType ScriptMethod -Name Select -Value ({ $App.Selected = $Id }.GetNewClosure())
            $pattern
        }
        function New-ListElement {
            $app = $script:app
            $list = New-FakeElement 'VolumeInventory' 0 0 (Get-ListDip) $app.ListHeight
            $list | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value ({
                param($Pattern) New-ScrollPattern $app }.GetNewClosure())
            $list
        }
        # A row is among the rows that UI Automation can see while it is near the list, and off screen while it is not in it.
        function Get-RowElement([int] $Index) {
            $app = $script:app
            $height = Get-RowHeightDip
            $top = Get-RowTopDip $Index
            if ($Index -lt 0 -or $Index -ge 40 -or $top + $height -lt -200 -or $top -gt 600) { return $null }
            $id = 'VolumesRow_r{0:D2}' -f $Index
            $row = New-ShownElement $id 0 $top (Get-ListDip) $height
            $row | Add-Member -MemberType ScriptMethod -Name GetCurrentPattern -Value ({
                param($Pattern) New-SelectionPattern $app $id }.GetNewClosure())
            $row
        }
        function By-Id([string] $Id) {
            if ($Id -eq 'VolumeInventory') { return New-ListElement }
            if ($Id -eq 'VolumeInventoryHeader') {
                if ($script:app.Stacked) { return $null }
                return New-FakeElement $Id 0 -30 (Get-ListDip) 19
            }
            if ($Id -match '^VolumesRow_r(\d+)$') { return Get-RowElement ([int] $Matches[1]) }
            $null
        }
        function Get-ListItems($List) {
            @(0..39 | ForEach-Object { Get-RowElement $_ } | Where-Object { $_ -and -not $_.Current.IsOffscreen })
        }
        function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
            $index = [int] $Root.Current.AutomationId.Substring('VolumesRow_r'.Length)
            $button = New-ShownElement ('VolumesRowActions_r{0:D2}' -f $index) ((Get-ListDip) - 60) ((Get-RowTopDip $index) + 8) 44 33
            if ($button.Current.IsOffscreen -and -not $IncludeOffscreen) { return $null }
            $button
        }
        function Test-VisibleBounds($Element, $ViewportRect, [switch] $UseRoundingTolerance) {
            if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
            $bounds = $Element.Current.BoundingRectangle
            $bounds.Width -gt 0 -and $bounds.Height -gt 0 -and $bounds.Left -ge $ViewportRect.Left -and
                $bounds.Top -ge $ViewportRect.Top -and $bounds.Right -le $ViewportRect.Right -and
                $bounds.Bottom -le $ViewportRect.Bottom
        }
        function Get-FocusedAutomationId { [string] $script:app.Focus }
        # Reaching an element scrolls to it and gives it the keyboard focus, as the harness does.
        function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
            $element = & $Find
            if (-not $element) { throw "Timed out waiting for $Description." }
            if (-not $PreserveFocus) { $script:app.Focus = $element.Current.AutomationId }
            $element
        }
        function Wait-ForStableOffset([string] $ListId) { 0 }
        # The real check compares each header cell with the cell of the row under it. The fake notes what it was asked and in
        # which layout, and a page with the MisalignedHeader fault answers as the real check does when the edges differ.
        function Assert-InventoryHeaderColumnsAligned($HeaderId, $List, $Row) {
            $layout = if ($script:app.Stacked) { 'stacked' } else { 'columns' }
            $script:aligned.Add("$HeaderId|$($List.Current.AutomationId)|$($Row.Current.AutomationId)|$layout|$([int] $script:app.WidthPx)")
            if ($script:app.Fault -eq 'MisalignedHeader') { throw 'Name header and row differ by leading=40 and trailing=12 DIP.' }
        }
        function Get-WindowMonitorWorkRectangle($WindowHandle) {
            [pscustomobject]@{ Left = 0; Top = 0; Right = 1920 * $script:app.Raster; Bottom = 1080 * $script:app.Raster }
        }
        # The window takes the size at once, and the page lays itself out for it.
        function Resize-DialogGeometryWindow([string] $State, $Original, $ResizeTarget) {
            $script:resizes.Add("$State|$([int] $ResizeTarget.Width)x$([int] $ResizeTarget.Height)")
            $size = if ($State -eq 'Minimum') { $Original } else { $ResizeTarget }
            $script:app.WidthPx = $size.Width
            $script:app.HeightPx = $size.Height
            Update-AppLayout
        }
        function Run-Step([string] $Name, [hashtable] $Options) {
            New-App @Options
            $outcome = try {
                Assert-InventoryRowSurvivesResize 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory' 'VolumesRowActions_'
                'passed'
            } catch { $_.Exception.Message }
            [pscustomobject]@{
                Name = $Name; Outcome = $outcome; Log = @($script:log); Resizes = @($script:resizes)
                Aligned = @($script:aligned)
                WidthPx = $script:app.WidthPx; Selected = $script:app.Selected; Focus = $script:app.Focus
            }
        }
        """;

    private static async Task<(Dictionary<string, JsonElement> Results, string Error)> RunInventoryResizeScenariosAsync(
        string scenarios)
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            InventoryResizeFunctions, inventoryResizeFakes + "\n" + scenarios);
        Assert.True(run.ExitCode == 0, $"The inventory resize run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var results = document.RootElement.EnumerateArray().ToDictionary(
            element => element.GetProperty("Name").GetString()!, element => element.Clone());
        return (results, run.Error.ReplaceLineEndings("\n"));
    }

    private static string[] Strings(JsonElement array) =>
        [.. array.EnumerateArray().Select(element => element.GetString()!)];

    private static void AssertPassed(JsonElement scenario) =>
        Assert.True(
            scenario.GetProperty("Outcome").GetString() == "passed",
            $"{scenario.GetProperty("Name").GetString()}: {scenario.GetProperty("Outcome").GetString()}\n" +
            string.Join('\n', Strings(scenario.GetProperty("Log"))));

    [Fact]
    public async Task TheStepFollowsTheRowFromColumnsToStackedRowsAndBackAtOneHundredPercentText()
    {
        var (results, _) = await RunInventoryResizeScenariosAsync(
            """
            @(
                Run-Step 'default' @{}
                Run-Step 'smallest' @{ WidthDip = 900; HeightDip = 640 }
            ) | ConvertTo-Json -Compress -Depth 4
            """);

        // The window is 1,200 DIP wide and has columns, the list is 923 DIP. At 960 DIP the pane is open and the list is
        // 683 DIP, which stacks the rows. The row near the bottom moves out of view, and the page brings it back.
        var standard = results["default"];
        AssertPassed(standard);
        Assert.Equal(["Target|960x800", "Minimum|960x800"], Strings(standard.GetProperty("Resizes")));
        Assert.Equal(1200, standard.GetProperty("WidthPx").GetDouble());
        Assert.Equal("VolumesRow_r06", standard.GetProperty("Selected").GetString());
        Assert.Equal("VolumesRowActions_r06", standard.GetProperty("Focus").GetString());
        var log = Strings(standard.GetProperty("Log"));
        Assert.Equal(3, log.Count(line => line.StartsWith("PASS: Volumes ", StringComparison.Ordinal) &&
            line.Contains("the row is still selected, the keyboard focus is on its actions button and the row is wholly in view (", StringComparison.Ordinal)));
        Assert.Contains("(columns).", log.First(line => line.Contains("before the window resize", StringComparison.Ordinal)));
        Assert.Contains("(stacked rows).", log.First(line => line.Contains("resized to 960 DIP wide", StringComparison.Ordinal)));
        Assert.Contains("(columns).", log.First(line => line.Contains("after the window came back", StringComparison.Ordinal)));
        // The header has to line up with the columns of the row where the rows are columns again: once, after the window came
        // back, and not in the window where they were stacked.
        Assert.Equal(["VolumeInventoryHeader|VolumeInventory|VolumesRow_r06|columns|1200"], Strings(standard.GetProperty("Aligned")));
        Assert.Contains("PASS: Volumes after the window came back, the column header lines up with the columns of the row.", log);
        Assert.Contains(
            "PASS: Volumes row kept through a window resize: columns (list 923 DIP), then stacked rows in a window 960 DIP wide (list 683 DIP), then columns again. After each change the same row was selected, the keyboard focus was on its actions button and the row was in view.",
            log);

        // The smallest window has a compact pane and still has columns at 100% text (the list is 795 DIP). A window of 960 DIP
        // opens the pane and stacks the rows, and the smallest window comes back.
        var smallest = results["smallest"];
        AssertPassed(smallest);
        Assert.Equal(["Target|960x640", "Minimum|960x640"], Strings(smallest.GetProperty("Resizes")));
        Assert.Equal(900, smallest.GetProperty("WidthPx").GetDouble());
        Assert.EndsWith("|columns|900", Assert.Single(Strings(smallest.GetProperty("Aligned"))), StringComparison.Ordinal);
        Assert.Contains(
            "columns (list 795 DIP), then stacked rows in a window 960 DIP wide (list 683 DIP), then columns again.",
            Strings(smallest.GetProperty("Log")).Last());
    }

    // From 200% text on, the list never gets as wide as its columns need in any window that the work area holds (it is
    // 1,458 DIP in the widest window of a 4K display, and the columns need 1,520). The step then checks the resize within the
    // stacked rows and says so. Where the layout does change, from stacked rows to columns, it follows that too.
    [Fact]
    public async Task WhereNoWindowChangesTheLayoutTheStepChecksTheResizeWithinTheRowsAndSaysSoAndOtherwiseFollowsTheChangeBothWays()
    {
        var (results, _) = await RunInventoryResizeScenariosAsync(
            """
            @(
                Run-Step 'text200' @{ Text = 2.0; Raster = 2.0 }
                Run-Step 'text150' @{ Text = 1.5; Raster = 1.0 }
            ) | ConvertTo-Json -Compress -Depth 4
            """);

        var large = results["text200"];
        AssertPassed(large);
        Assert.Equal(["Target|3840x1600", "Minimum|3840x1600"], Strings(large.GetProperty("Resizes")));
        Assert.Equal(2400, large.GetProperty("WidthPx").GetDouble());
        var largeLog = Strings(large.GetProperty("Log"));
        Assert.Contains(
            "NOTE: Volumes row resize: no window up to the work area changes the layout at 2.00 text (the list never gets as wide as the columns need), so the rows stayed stacked rows and the resize was checked within them.",
            largeLog);
        Assert.DoesNotContain(largeLog, line => line.StartsWith("PASS: Volumes row kept through a window resize", StringComparison.Ordinal));
        Assert.Equal(3, largeLog.Count(line => line.Contains("the row is wholly in view (stacked rows)", StringComparison.Ordinal)));
        // Rows that never leave the stacked layout have no columns for the header to line up with.
        Assert.Empty(Strings(large.GetProperty("Aligned")));

        var between = results["text150"];
        AssertPassed(between);
        Assert.Equal(["Target|1920x800", "Minimum|1920x800"], Strings(between.GetProperty("Resizes")));
        // The wide window reaches columns, and there the header has to line up with them. The window that came back stacks.
        var alignedBetween = Assert.Single(Strings(between.GetProperty("Aligned")));
        Assert.StartsWith("VolumeInventoryHeader|VolumeInventory|VolumesRow_r", alignedBetween, StringComparison.Ordinal);
        Assert.EndsWith("|columns|1920", alignedBetween, StringComparison.Ordinal);
        Assert.Contains(
            "stacked rows (list 813 DIP), then columns in a window 1920 DIP wide (list 1533 DIP), then stacked rows again.",
            Strings(between.GetProperty("Log")).Last());
    }

    // The list ends where it ends: the rows are 52 DIP high, so 364 DIP show seven whole rows and nothing of the eighth, 369
    // DIP show five pixels of it, and 390 DIP show half of it with half of its actions button. UI Automation reports only the
    // part of a row that shows, so the eighth row passes for a whole one in the last two, and in the second it has no actions
    // button in view. The step takes the last row that is whole.
    [Fact]
    public async Task TheStepTakesTheLastWholeRowWhereTheListEndsInTheNextRowAndNeverWaitsForTheCutOffRow()
    {
        var (results, _) = await RunInventoryResizeScenariosAsync(
            """
            @(
                Run-Step 'whole' @{ ListHeightDip = 364 }
                Run-Step 'sliver' @{ ListHeightDip = 369 }
                Run-Step 'half' @{ ListHeightDip = 390 }
            ) | ConvertTo-Json -Compress -Depth 4
            """);

        foreach (var name in new[] { "whole", "sliver", "half" })
        {
            AssertPassed(results[name]);
            Assert.Equal("VolumesRow_r06", results[name].GetProperty("Selected").GetString());
            Assert.Equal("VolumesRowActions_r06", results[name].GetProperty("Focus").GetString());
        }
    }

    [Fact]
    public async Task AHeaderThatDoesNotLineUpWithTheColumnsFailsTheStepWhereTheRowsReachThem()
    {
        var (results, _) = await RunInventoryResizeScenariosAsync(
            """
            @(
                Run-Step 'back' @{ Fault = 'MisalignedHeader' }
                Run-Step 'wide' @{ Text = 1.5; Raster = 1.0; Fault = 'MisalignedHeader' }
                Run-Step 'stacked200' @{ Text = 2.0; Raster = 2.0; Fault = 'MisalignedHeader' }
            ) | ConvertTo-Json -Compress -Depth 4
            """);

        const string misaligned = "Name header and row differ by leading=40 and trailing=12 DIP.";
        // At 100% text the rows are columns when the window comes back, and the header is asked there, after the window was
        // put back.
        Assert.Equal(misaligned, results["back"].GetProperty("Outcome").GetString());
        Assert.Equal(["Target|960x800", "Minimum|960x800"], Strings(results["back"].GetProperty("Resizes")));
        // At 150% text the rows reach columns in the wide window, and the step stops there with the window as it is.
        Assert.Equal(misaligned, results["wide"].GetProperty("Outcome").GetString());
        Assert.Equal(["Target|1920x800"], Strings(results["wide"].GetProperty("Resizes")));
        // Where the rows never leave the stacked layout there are no columns, so the header is not asked.
        AssertPassed(results["stacked200"]);
        Assert.Empty(Strings(results["stacked200"].GetProperty("Aligned")));
    }

    [Fact]
    public async Task APageThatLosesTheSelectionTheFocusOrThePlaceOfTheRowFailsTheStepWhereItHappens()
    {
        var (results, error) = await RunInventoryResizeScenariosAsync(
            """
            @(
                Run-Step 'selection' @{ Fault = 'LosesSelection' }
                Run-Step 'focus' @{ Fault = 'LosesFocus' }
                Run-Step 'place' @{ Fault = 'ForgetsPlace' }
                Run-Step 'selection200' @{ Text = 2.0; Raster = 2.0; Fault = 'LosesSelection' }
            ) | ConvertTo-Json -Compress -Depth 4
            """);

        const string prefix = "Volumes after the window was resized to 960 DIP wide did not keep the selected row, " +
            "the keyboard focus on its actions button and the row in view: ";
        Assert.Equal(prefix + "the row is no longer selected.", results["selection"].GetProperty("Outcome").GetString());
        Assert.Equal(prefix + "the keyboard focus is on 'VolumeInventory', not on the row's actions button.",
            results["focus"].GetProperty("Outcome").GetString());
        Assert.Equal(prefix + "the row is not wholly in view.", results["place"].GetProperty("Outcome").GetString());
        // The run ends where it failed: the window stays as it was left and nothing comes back.
        Assert.Equal(["Target|960x800"], Strings(results["place"].GetProperty("Resizes")));
        // A page that keeps its layout at 200% text is not asked to change it, so no fault of a change shows there.
        AssertPassed(results["selection200"]);

        // What the failure prints names the label, the problems and what the last look saw.
        Assert.Contains(
            "InventoryRowNotKept; Label=Volumes after the window was resized to 960 DIP wide; Problems=the row is no longer selected; " +
            "Layout=Stacked; RowFound=True; Selected=False; Whole=True; FocusedId=VolumesRowActions_r06;", error, StringComparison.Ordinal);
        Assert.Contains("Problems=the row is not wholly in view; Layout=Stacked; RowFound=True; Selected=True; Whole=False;", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStepThatNeverReachesTheOtherLayoutFailsAtOneHundredPercentTextAfterThePageIsBackAsItWas()
    {
        var (results, error) = await RunInventoryResizeScenariosAsync(
            """
            $Maximize = $false
            $first = Run-Step 'nochange' @{ PaneOpensAt = 1100 }
            $Maximize = $true
            $second = Run-Step 'maximized' @{}
            $Maximize = $false
            @($first, $second) | ConvertTo-Json -Compress -Depth 4
            """);

        // The pane does not open before 1,100 DIP here, so neither window that is tried (960 and 1,000 DIP) stacks the rows.
        var none = results["nochange"];
        Assert.Equal(
            "Volumes did not change between columns and stacked rows in any window that was tried at 1 text, so the resize was not checked across the change.",
            none.GetProperty("Outcome").GetString());
        Assert.Equal(["Target|960x800", "Target|1000x800", "Minimum|1000x800"], Strings(none.GetProperty("Resizes")));
        Assert.Equal(1200, none.GetProperty("WidthPx").GetDouble());
        Assert.Contains("InventoryResizeNoLayoutChange; Label=Volumes; TextScale=1; Start=columns;", error, StringComparison.Ordinal);

        // A maximized window cannot be resized: the step says so and leaves it.
        var maximized = results["maximized"];
        AssertPassed(maximized);
        Assert.Empty(Strings(maximized.GetProperty("Resizes")));
        Assert.Equal(
            ["SKIPPED (maximized): Volumes row kept through a window resize; a maximized window cannot be resized."],
            Strings(maximized.GetProperty("Log")));
    }

    [Fact]
    public async Task TheCheckWaitsForThePageToBringTheRowBackAndNamesWhatABrokenPageLost()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-InventoryRowKept", "Get-InventoryRowProblems"],
            """
            $script:log = [System.Collections.Generic.List[string]]::new()
            function Write-Host { $script:log.Add(($args -join ' ')) }
            function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
                for ($attempt = 0; $attempt -lt 6; $attempt++) { $result = & $Condition; if ($result) { return $result } }
                $null
            }
            $script:queue = $null
            $script:looks = 0
            function Get-InventoryRowReading([string] $HeaderId, [string] $ListId, [string] $RowId) {
                $script:looks++
                $item = if ($script:queue.Count -gt 1) { $script:queue.Dequeue() } else { $script:queue.Peek() }
                if ($item -is [string]) { $null } else { $item }
            }
            function Reading([hashtable] $Overrides = @{}) {
                $reading = @{
                    ListFound = $true; RowFound = $true; Selected = $true; Whole = $true; FocusedId = 'VolumesRowActions_a'
                    Stacked = $true; RowBounds = [string] 'row'; ListBounds = [string] 'list'
                }
                foreach ($key in $Overrides.Keys) { $reading[$key] = $Overrides[$key] }
                [pscustomobject]$reading
            }
            function Try-Keep([object[]] $Readings) {
                $script:queue = [System.Collections.Generic.Queue[object]]::new([System.Collections.Generic.IEnumerable[object]] $Readings)
                $script:looks = 0
                $outcome = try {
                    $kept = Assert-InventoryRowKept 'Volumes after the resize' 'H' 'L' 'R' 'VolumesRowActions_a'
                    "passed|$($kept.Selected)"
                } catch { $_.Exception.Message }
                [pscustomobject]@{ Outcome = $outcome; Looks = $script:looks }
            }
            [pscustomobject]@{
                Late = Try-Keep @((Reading @{ Whole = $false }), (Reading @{ Whole = $false }), (Reading))
                Lost = Try-Keep @((Reading @{ Selected = $false }))
                FocusElsewhere = Try-Keep @((Reading @{ FocusedId = 'VolumeInventory' }))
                OutOfView = Try-Keep @((Reading @{ Whole = $false }))
                Unreadable = Try-Keep @('none')
                Log = @($script:log)
            } | ConvertTo-Json -Compress -Depth 4
            """);

        Assert.True(run.ExitCode == 0, $"The inventory row check failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        const string prefix = "Volumes after the resize did not keep the selected row, the keyboard focus on its actions button and the row in view: ";

        // A row that the page has not brought back yet is looked at again, and the check passes when it is there.
        Assert.Equal("passed|True", result.GetProperty("Late").GetProperty("Outcome").GetString());
        Assert.Equal(3, result.GetProperty("Late").GetProperty("Looks").GetInt32());
        Assert.Equal(prefix + "the row is no longer selected.", result.GetProperty("Lost").GetProperty("Outcome").GetString());
        Assert.Equal(prefix + "the keyboard focus is on 'VolumeInventory', not on the row's actions button.",
            result.GetProperty("FocusElsewhere").GetProperty("Outcome").GetString());
        Assert.Equal(prefix + "the row is not wholly in view.", result.GetProperty("OutOfView").GetProperty("Outcome").GetString());
        Assert.Equal(prefix + "the row could not be read.", result.GetProperty("Unreadable").GetProperty("Outcome").GetString());
        // A page that never brings it back is looked at for as long as the wait lasts, and not longer.
        Assert.Equal(6, result.GetProperty("Lost").GetProperty("Looks").GetInt32());
        var error = run.Error.ReplaceLineEndings("\n");
        Assert.Contains("InventoryRowNotKept; Label=Volumes after the resize; Problems=the row could not be read; Reading=none", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARowIsKeptOnlyWhenItIsSelectedWhollyInViewAndHoldsTheFocusOnItsActionsButton()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-InventoryRowProblems"],
            """
            function Reading([hashtable] $Overrides = @{}) {
                $reading = @{ ListFound = $true; RowFound = $true; Selected = $true; Whole = $true; FocusedId = 'VolumesRowActions_a' }
                foreach ($key in $Overrides.Keys) { $reading[$key] = $Overrides[$key] }
                [pscustomobject]$reading
            }
            function Problems($Reading) { ,@(Get-InventoryRowProblems $Reading 'VolumesRowActions_a') }
            [pscustomobject]@{
                Kept = Problems (Reading)
                NotSelected = Problems (Reading @{ Selected = $false })
                FocusOnAnotherRow = Problems (Reading @{ FocusedId = 'VolumesRowActions_b' })
                OutOfView = Problems (Reading @{ Whole = $false })
                NotRealized = Problems (Reading @{ RowFound = $false; Selected = $false; Whole = $false })
                NoList = Problems (Reading @{ ListFound = $false; RowFound = $false })
                Everything = Problems (Reading @{ Selected = $false; Whole = $false; FocusedId = '' })
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The inventory row problems run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Empty(Strings(result.GetProperty("Kept")));
        Assert.Equal(["the row is no longer selected"], Strings(result.GetProperty("NotSelected")));
        Assert.Equal(["the keyboard focus is on 'VolumesRowActions_b', not on the row's actions button"],
            Strings(result.GetProperty("FocusOnAnotherRow")));
        Assert.Equal(["the row is not wholly in view"], Strings(result.GetProperty("OutOfView")));
        // A row that is not among the rows on screen has no selection or bounds to report beyond that.
        Assert.Equal(
            ["the row is not among the rows on screen"], Strings(result.GetProperty("NotRealized")));
        Assert.Equal(["the list is not there"], Strings(result.GetProperty("NoList")));
        Assert.Equal(
            ["the row is no longer selected", "the row is not wholly in view",
                "the keyboard focus is on '', not on the row's actions button"],
            Strings(result.GetProperty("Everything")));
    }

    [Fact]
    public async Task TheWindowsToTryAreTheBandThatStacksTheRowsOrTheWidestWindowAndStayInsideTheWorkArea()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-InventoryResizeWidths", "New-InventoryResizeTarget"],
            """
            $original = [pscustomobject]@{ Width = 2400; Height = 1600 }
            $work = [pscustomobject]@{ Left = 0; Top = 40; Right = 3840; Bottom = 2120 }
            [pscustomobject]@{
                FromColumns = @(Get-InventoryResizeWidths $false 1920)
                FromStacked = @(Get-InventoryResizeWidths $true 1919.6)
                Target = New-InventoryResizeTarget $original $work 960 2
                Capped = New-InventoryResizeTarget $original $work 5000 2
                Odd = New-InventoryResizeTarget $original $work 1000.3 1.25
            } | ConvertTo-Json -Compress -Depth 4
            """);

        Assert.True(run.ExitCode == 0, $"The inventory resize widths run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        Assert.Equal([960, 1000], result.GetProperty("FromColumns").EnumerateArray().Select(width => width.GetInt32()));
        Assert.Equal([1919], result.GetProperty("FromStacked").EnumerateArray().Select(width => width.GetInt32()));
        var target = result.GetProperty("Target");
        // The window keeps its height and goes to the corner of the work area, in physical pixels.
        Assert.Equal((1920, 1600, 0, 40), (target.GetProperty("Width").GetInt32(), target.GetProperty("Height").GetInt32(),
            target.GetProperty("Left").GetInt32(), target.GetProperty("Top").GetInt32()));
        Assert.Equal((3840, 2120), (target.GetProperty("WorkRight").GetInt32(), target.GetProperty("WorkBottom").GetInt32()));
        Assert.Equal(3840, result.GetProperty("Capped").GetProperty("Width").GetInt32());
        Assert.Equal(1251, result.GetProperty("Odd").GetProperty("Width").GetInt32());
    }

    // The window is resized by the helper that checks the bounds, which now also sets an exact size, larger or smaller.
    [Fact]
    public void TheVolumesJourneyChecksTheSelectedRowAcrossAResizeWithTheBoundsCheckedHelperAndNoRuntimeCall()
    {
        var code = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var journey = FunctionBody(code, "function Assert-VolumesJourney {");
        var pinned = journey.IndexOf("Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'", StringComparison.Ordinal);
        var step = journey.IndexOf(
            "Assert-InventoryRowSurvivesResize 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory' 'VolumesRowActions_'",
            pinned, StringComparison.Ordinal);
        var calls = journey.IndexOf("Assert-Calls 3 $doubleClickTrace", step, StringComparison.Ordinal);
        var dark = journey.IndexOf("Set-DialogAppearance 'Dark'", step, StringComparison.Ordinal);
        // The rows are measured first, the resize comes next, and switching the layout made no runtime call.
        Assert.True(pinned >= 0 && step > pinned && calls > step && dark > calls,
            "the Volumes journey must resize the window with a selected row after its inventory checks and before the Dark pass");

        var step2 = FunctionBody(code, "function Assert-InventoryRowSurvivesResize(");
        // The row is the last whole one on screen, selected with UI Automation and given the focus on its actions button.
        Assert.Contains("Get-LastWholeInventoryRow $currentList $ActionsPrefix", step2, StringComparison.Ordinal);
        var lastWhole = FunctionBody(code, "function Get-LastWholeInventoryRow(");
        Assert.Contains("Sort-Object { $_.Current.BoundingRectangle.Top }", lastWhole, StringComparison.Ordinal);
        Assert.Contains("for ($index = $rows.Count - 1; $index -ge 0; $index--)", lastWhole, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.SelectionItemPattern]::Pattern).Select()", step2, StringComparison.Ordinal);
        Assert.Contains("Wait-InViewport {", step2, StringComparison.Ordinal);
        // The resize goes through the helper with its bounds check, to a width and back to the window that was there.
        Assert.Contains("Get-WindowMonitorWorkRectangle $process.MainWindowHandle", step2, StringComparison.Ordinal);
        Assert.Contains("Resize-DialogGeometryWindow 'Target' $original $target", step2, StringComparison.Ordinal);
        Assert.Contains("Resize-DialogGeometryWindow 'Minimum' $original $target", step2, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(step2, @"Resize-DialogGeometryWindow 'Minimum'"));
        // Selection, focus and view are checked before the resize, after each window that is tried and after it came back.
        Assert.Equal(3, Regex.Count(step2, @"= Assert-InventoryRowKept "));
        Assert.True(step2.IndexOf("Assert-InventoryRowKept \"$Label before the window resize\"", StringComparison.Ordinal) <
            step2.IndexOf("Resize-DialogGeometryWindow 'Target'", StringComparison.Ordinal));
        Assert.True(step2.IndexOf("Resize-DialogGeometryWindow 'Target'", StringComparison.Ordinal) <
            step2.IndexOf("Assert-InventoryRowKept \"$Label after the window was resized", StringComparison.Ordinal));
        Assert.True(step2.IndexOf("Resize-DialogGeometryWindow 'Minimum'", StringComparison.Ordinal) <
            step2.IndexOf("Assert-InventoryRowKept \"$Label after the window came back\"", StringComparison.Ordinal));
        // The layout that is on screen is waited for before each check, and nothing reads the runtime.
        Assert.Equal(2, Regex.Count(step2, @"= Wait-InventoryLayoutSettled "));
        Assert.DoesNotContain("Assert-Calls", step2, StringComparison.Ordinal);
        Assert.DoesNotContain("Invoke-Button", step2, StringComparison.Ordinal);
        // Where the rows are columns after a change, the header has to line up with them: in the window that was tried and in
        // the one that came back. The check asks the same function as the pinned header does.
        Assert.Matches(
            @"if \(-not \$stacked\) \{\s*Assert-InventoryColumnsLineUp ""\$Label after the window was resized to \$widthDip DIP wide"" \$HeaderId \$ListId \$chosen\.RowId\s*\}",
            step2);
        Assert.Matches(
            @"if \(-not \$backStacked\) \{\s*Assert-InventoryColumnsLineUp ""\$Label after the window came back"" \$HeaderId \$ListId \$chosen\.RowId\s*\}",
            step2);
        Assert.Contains(
            "Assert-InventoryHeaderColumnsAligned $HeaderId $list $row",
            FunctionBody(code, "function Assert-InventoryColumnsLineUp("), StringComparison.Ordinal);

        var resize = FunctionBody(code, "function Resize-DialogGeometryWindow(");
        Assert.Contains("if ($State -in 'Expanded', 'Target') {", resize, StringComparison.Ordinal);
        Assert.Contains(
            "[Math]::Abs($now.Width - $ResizeTarget.Width) -le 1 -and [Math]::Abs($now.Height - $ResizeTarget.Height) -le 1",
            resize, StringComparison.Ordinal);
        Assert.Contains("$now.Width -gt $Original.Width -and $now.Height -gt $Original.Height", resize, StringComparison.Ordinal);
    }
}
