using System.Text.Json;

namespace PodWin.Core.Tests;

// How the harness reads the split of the Images page, which the smoke build reports on the page (ImagesPage.PublishSplit).
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] ImagesSplitFunctions =>
    [
        "Get-ImagesSplit", "Assert-ImagesSplitGivesTheResultRoom", "Assert-ImagesListKeepsItsRow", "Assert-ImagesSplitReturns"
    ];

    private const string imagesSplitFakes = """
        $script:log = [System.Collections.Generic.List[string]]::new()
        function Write-Host { $script:log.Add(($args -join ' ')) }
        function Test-UiElementUnavailable($Exception) { $false }
        $script:queue = [System.Collections.Generic.Queue[string]]::new()
        # The last reading stays, as the page's status does until it is set again.
        function By-Id([string] $Id) {
            if ($Id -ne 'ImagesPageReady' -or $script:queue.Count -eq 0) { return }
            $status = if ($script:queue.Count -gt 1) { $script:queue.Dequeue() } else { $script:queue.Peek() }
            [pscustomobject]@{ Current = [pscustomobject]@{ ItemStatus = $status } }
        }
        function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
            for ($attempt = 0; $attempt -lt 6; $attempt++) {
                $result = & $Condition
                if ($result) { return $result }
            }
            throw "Timed out waiting for $Description."
        }
        # A whole stacked row with its gap is 100 DIP at 200% text, and half of it 56.
        function Status([double] $Cap, [double] $Usual, [string] $Result, [double] $PageHeight = 465) {
            "NativeSmokeImagesSplit;Cap=$Cap;Usual=$Usual;Host=$PageHeight;Room=100;Floor=56;Result=$Result"
        }
        function Try-Run([string[]] $Statuses, [scriptblock] $Body) {
            $script:queue.Clear()
            foreach ($status in $Statuses) { $script:queue.Enqueue($status) }
            $script:log.Clear()
            $failure = ''
            $value = $null
            try { $value = & $Body } catch { $failure = $_.Exception.Message }
            [pscustomobject]@{ Failure = $failure; Log = @($script:log); Value = $value }
        }
        """;

    [Fact]
    public async Task TheImagesSplitIsReadFromThePageAndAResultThatClosedMustLeaveTheUsualOne()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagesSplitFunctions,
            imagesSplitFakes + """

            $script:queue.Enqueue((Status 320.5 279 'open'))
            $open = Get-ImagesSplit
            $script:queue.Clear(); $script:queue.Enqueue('NativeSmokeImagesSplit;Cap=Infinity;Usual=279;Host=465;Room=100;Floor=56;Result=closed')
            $unset = Get-ImagesSplit
            $script:queue.Clear(); $script:queue.Enqueue('NativeSmoke;Reads=2;Trace=x;Theme=Light')
            $other = Get-ImagesSplit
            $script:queue.Clear()
            $none = Get-ImagesSplit

            [pscustomobject]@{
                Open = "$($open.Cap)|$($open.Usual)|$($open.Host)|$($open.Room)|$($open.Floor)|$($open.ResultOpen)"
                Unset = "$($unset.Cap)|$($unset.ResultOpen)"
                Other = ($null -eq $other); None = ($null -eq $none)

                # The failed pull takes more than the usual split while it is open.
                Room = Try-Run @((Status 279 279 'closed'), (Status 320.5 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                # At 100% text the usual split is taller than the result needs, so the page keeps it: the split has to be the
                # usual one, and the two checks that only a larger split can show are skipped. A reading that differs by less
                # than the 0.6 DIP of tolerance is the usual split too.
                NoMoreThanUsual = Try-Run @((Status 279 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                WithinTolerance = Try-Run @((Status 279.5 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                JustMore = Try-Run @((Status 279.7 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                # Less than the usual split is never right.
                LessThanUsual = Try-Run @((Status 250 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                NeverOpen = Try-Run @((Status 279 279 'closed')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }

                # Once it closed, the controls have the usual split again.
                Returned = Try-Run @((Status 320.5 279 'open'), (Status 279 279 'closed')) { Assert-ImagesSplitReturns 'failed pull' }
                StillOpen = Try-Run @((Status 320.5 279 'open')) { Assert-ImagesSplitReturns 'failed pull' }
                ClosedButLarger = Try-Run @((Status 320.5 279 'closed')) { Assert-ImagesSplitReturns 'failed pull' }
                NoReading = Try-Run @() { Assert-ImagesSplitReturns 'failed pull' }
            } | ConvertTo-Json -Depth 5 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"Images split run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        string[] Log(string name) => result.GetProperty(name).GetProperty("Log").EnumerateArray().Select(e => e.GetString()!).ToArray();
        bool Value(string name) => result.GetProperty(name).GetProperty("Value").GetBoolean();

        Assert.Equal("320.5|279|465|100|56|True", result.GetProperty("Open").GetString());
        // A page that has applied no cap yet has an unlimited one, and a status of another kind is no reading.
        Assert.Equal("Infinity|False", result.GetProperty("Unset").GetString());
        Assert.True(result.GetProperty("Other").GetBoolean());
        Assert.True(result.GetProperty("None").GetBoolean());

        Assert.Equal("", Failure("Room"));
        // 320.5, 41.5 and 279.0 as the culture of the run writes them: the sentence is what is pinned.
        var measured = Assert.Single(Log("Room"));
        Assert.StartsWith("MEASURED: the failed pull result has 320", measured, StringComparison.Ordinal);
        Assert.Contains(" DIP for the controls, which is 41", measured, StringComparison.Ordinal);
        Assert.Contains(" more than the usual 279", measured, StringComparison.Ordinal);
        Assert.EndsWith(" DIP high.", measured, StringComparison.Ordinal);
        Assert.True(Value("Room"));

        // A result that needs no more than the usual split is no failure: it gets a note, the caller is told to skip what only
        // a larger split can show, and the split must equal the usual one.
        foreach (var name in new[] { "NoMoreThanUsual", "WithinTolerance" })
        {
            Assert.Equal("", Failure(name));
            Assert.False(Value(name), name);
            var note = Assert.Single(Log(name));
            Assert.StartsWith("NOTE: the failed pull result needs no more than the usual 279", note, StringComparison.Ordinal);
            Assert.Contains("so the split stays the usual one (279", note, StringComparison.Ordinal);
            Assert.Contains("are skipped.", note, StringComparison.Ordinal);
        }
        Assert.Equal("", Failure("JustMore"));
        Assert.True(Value("JustMore"));
        Assert.StartsWith("MEASURED:", Assert.Single(Log("JustMore")), StringComparison.Ordinal);
        const string notGiven = "Timed out waiting for the Images page to give the failed pull result its room.";
        Assert.Equal(notGiven, Failure("LessThanUsual"));
        Assert.Equal(notGiven, Failure("NeverOpen"));

        Assert.Equal("", Failure("Returned"));
        Assert.Equal("PASS: the Images page took the usual split back after the failed pull result closed.", Assert.Single(Log("Returned")));
        // A page that never learned that the result closed, and one that learned and kept the larger cap, both fail.
        const string notReturned = "Timed out waiting for the Images page to take the usual split back after the failed pull result closed.";
        Assert.Equal(notReturned, Failure("StillOpen"));
        Assert.Equal(notReturned, Failure("ClosedButLarger"));
        Assert.Equal(notReturned, Failure("NoReading"));
        // The failure names what the page reported last, so that the run says why.
        Assert.Contains("ImagesSplitNotReturned; Label=failed pull; Last=Cap=320.5; Usual=279; Host=465; ResultOpen=True", run.Error, StringComparison.Ordinal);
        Assert.Contains("ImagesSplitNotReturned; Label=failed pull; Last=Cap=320.5; Usual=279; Host=465; ResultOpen=False", run.Error, StringComparison.Ordinal);
        Assert.Contains("ImagesSplitNotReturned; Label=failed pull; Last=no reading", run.Error, StringComparison.Ordinal);
    }

    // A failed run says whether the viewer of the controls is laid out taller than what shows: the page reports the viewer's
    // own height and scroll state and what clips it, the harness reads them with the split, and the failure prints them.
    // A page that reports no viewer (an older build) is still read, and another page prints nothing.
    [Fact]
    public async Task TheViewerOfTheControlsIsReadWithTheSplitAndPrintedForAFailedRun()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            [.. ImagesSplitFunctions, "Format-OutcomePageSplit"],
            imagesSplitFakes + """

            $script:queue.Enqueue('NativeSmokeImagesSplit;Cap=335;Usual=281;Host=469;Room=100;Floor=56;Result=open;Viewer=413;Port=335;Extent=448;Offset=35;Clips=Grid:469:none:-56|ImagesPage:469:none:-56')
            $withViewer = Get-ImagesSplit
            $printed = Format-OutcomePageSplit 'ImagesOutcome'
            $script:queue.Clear(); $script:queue.Enqueue((Status 335 281 'open'))
            $withoutViewer = Get-ImagesSplit
            $printedWithout = Format-OutcomePageSplit 'ImagesOutcome'
            $printedOther = Format-OutcomePageSplit 'VolumesOutcome'
            # A reading that is cut off or has a viewer without its parts is no reading.
            $script:queue.Clear(); $script:queue.Enqueue('NativeSmokeImagesSplit;Cap=335;Usual=281;Host=469;Room=100;Floor=56;Result=open;Viewer=413;Port=335')
            $partial = Get-ImagesSplit

            [pscustomobject]@{
                WithViewer = "$($withViewer.Viewer.Actual)|$($withViewer.Viewer.Port)|$($withViewer.Viewer.Extent)|$($withViewer.Viewer.Offset)|$($withViewer.Viewer.Clips)"
                Printed = $printed
                WithoutViewer = ($null -eq $withoutViewer.Viewer) -and ($withoutViewer.Cap -eq 335)
                PrintedWithout = $printedWithout
                PrintedOther = $printedOther
                Partial = ($null -eq $partial)
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The viewer reading run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;

        Assert.Equal("413|335|448|35|Grid:469:none:-56|ImagesPage:469:none:-56", result.GetProperty("WithViewer").GetString());
        Assert.Equal(
            "; Split=[Cap=335; Usual=281; Host=469; ResultOpen=True; Viewer=[Actual=413; Port=335; Extent=448; Offset=35; Clips=Grid:469:none:-56|ImagesPage:469:none:-56]]",
            result.GetProperty("Printed").GetString());
        Assert.True(result.GetProperty("WithoutViewer").GetBoolean());
        Assert.Equal("; Split=[Cap=335; Usual=281; Host=465; ResultOpen=True]", result.GetProperty("PrintedWithout").GetString());
        Assert.Equal("", result.GetProperty("PrintedOther").GetString());
        Assert.True(result.GetProperty("Partial").GetBoolean());

        // Both failures of the framing print it, the timeout and the result that did not stay in view.
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        Assert.Contains("OutcomeFramingTimedOut; Label=$Label; Mode=$Mode; $detail$(Format-OutcomePageSplit $Id)", source, StringComparison.Ordinal);
        Assert.Contains("OutcomeFramingFailed; Label=$Label; Mode=$Mode; $detail$(Format-OutcomePageSplit $Id)", source, StringComparison.Ordinal);
    }

    // The rule on ImagesVerticalBudget, read from what the page reports: the list keeps one whole stacked row wherever the
    // open result leaves the room for it, and half a row at the least. A page of 465 or 312 DIP, 100 for a whole row.
    [Fact]
    public async Task TheListKeepsAWholeRowWhereTheResultLeavesTheRoomAndHalfARowAtTheLeast()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ImagesSplitFunctions,
            imagesSplitFakes + """

            [pscustomobject]@{
                # 1200 x 800: the completed pull and its buttons leave the list far more than a row.
                Default = Try-Run @((Status 279 279 'open' 465)) { Assert-ImagesListKeepsItsRow 'completed pull' 162.5 }
                # 900 x 640: a result of 162.4 takes that much, and the list keeps 149.6, a whole row.
                SmallShort = Try-Run @((Status 162.4 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'completed pull' 162.4 }
                # A result of 228.8 is taller than 312 - 100, so the whole result wins and the list keeps 83.2.
                SmallTall = Try-Run @((Status 228.8 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'canceled pull' 228.8 }
                # Cut off: the list keeps half a row, and no height is known.
                SmallCutOff = Try-Run @((Status 256 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'failed pull' ([double]::NaN) }
                # The page gave the controls more than the result needed, and the list lost its row.
                LostItsRow = Try-Run @((Status 250 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'completed pull' 162.4 }
                # The edge: the result's padding may be cut by 6 DIP, so a result of 207 is still held to a whole row.
                Edge = Try-Run @((Status 250 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'completed pull' 205 }
                JustTooTall = Try-Run @((Status 250 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'completed pull' 207 }
                Emptied = Try-Run @((Status 270 152 'open' 312)) { Assert-ImagesListKeepsItsRow 'failed pull' ([double]::NaN) }
                NotOpen = Try-Run @((Status 152 152 'closed' 312)) { Assert-ImagesListKeepsItsRow 'completed pull' 162.4 }
            } | ConvertTo-Json -Depth 5 -Compress
            """);

        Assert.True(run.ExitCode == 0, $"List room run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        string Line(string name) => Assert.Single(result.GetProperty(name).GetProperty("Log").EnumerateArray()).GetString()!;

        Assert.Equal("", Failure("Default"));
        Assert.Contains("the list keeps a whole row: it has 186", Line("Default"), StringComparison.Ordinal);
        Assert.Equal("", Failure("SmallShort"));
        Assert.Contains("the list keeps a whole row: it has 149", Line("SmallShort"), StringComparison.Ordinal);
        Assert.Equal("", Failure("SmallTall"));
        Assert.Contains("the list keeps at least half a row: it has 83", Line("SmallTall"), StringComparison.Ordinal);
        Assert.Equal("", Failure("SmallCutOff"));
        Assert.Contains("the list keeps at least half a row: it has 56", Line("SmallCutOff"), StringComparison.Ordinal);

        Assert.Contains("is 162.4 DIP and leaves the room for a whole row, but the list has 62", Failure("LostItsRow"), StringComparison.Ordinal);
        Assert.Contains("is 205 DIP and leaves the room for a whole row", Failure("Edge"), StringComparison.Ordinal);
        Assert.Equal("", Failure("JustTooTall"));
        Assert.Contains("left the list less than half a row: the list has 42", Failure("Emptied"), StringComparison.Ordinal);
        Assert.Equal("Timed out waiting for the Images page to report its split while the completed pull result is open.", Failure("NotOpen"));
        Assert.Contains("ImagesListLostItsRow; Label=completed pull; ResultDip=162.4;", run.Error, StringComparison.Ordinal);
        Assert.Contains("ImagesListEmptied; Label=failed pull;", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePullJourneyReadsTheSplitWhileTheFailedPullIsOpenAndAfterItClosed()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        var failure = pull.IndexOf("$script:phase = 'owned image pull failure'", StringComparison.Ordinal);
        var open = pull.IndexOf("$failedPullNeededRoom = Assert-ImagesSplitGivesTheResultRoom 'failed pull'", failure, StringComparison.Ordinal);
        var cancellation = pull.IndexOf("$script:phase = 'owned image pull cancellation'", open, StringComparison.Ordinal);
        var closed = pull.IndexOf("} 'the declined new pull draft leaves no stale outcome'\n    if ($failedPullNeededRoom) { Assert-ImagesSplitReturns 'failed pull' }", cancellation, StringComparison.Ordinal);
        var pullStarts = pull.IndexOf("'pull consent title (cancel)'", closed, StringComparison.Ordinal);
        Assert.True(failure > 0 && open > failure && cancellation > open && closed > cancellation && pullStarts > closed,
            "the failed pull's room is read while it is open, and the usual split after the new draft closed it");
        Assert.True(pull.IndexOf("'failed pull' -OffersRefresh -Framing $failedPullFraming", failure, StringComparison.Ordinal) < open);
    }

    // A page that comes back lays itself out before its result bar has loaded, so the failed pull that was open when the
    // person left Images has to be framed as before when Images is shown again, with the same split.
    [Fact]
    public void ThePullJourneyChecksTheOpenFailedPullAgainWhenImagesIsShownAgainAfterSettings()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        var cancellation = pull.IndexOf("$script:phase = 'owned image pull cancellation'", StringComparison.Ordinal);
        var settings = pull.IndexOf("Set-DialogAppearance 'Dark'", cancellation, StringComparison.Ordinal);
        var back = pull.IndexOf("Select-Navigation 'NavigateImages' 'Images navigation for Dark pull consent'", settings, StringComparison.Ordinal);
        var mode = pull.IndexOf("$framingBack = Get-OutcomeFramingNow $failedPullFraming", back, StringComparison.Ordinal);
        var framing = pull.IndexOf(
            "Assert-OutcomeFraming $framingBack 'ImagesOutcome' $operationFailedTitle $failedNotice $afterTheTrip $failedPullFraming $true",
            mode, StringComparison.Ordinal);
        var edge = pull.IndexOf("Assert-OutcomeBottomEdgeOnScreen 'ImagesOutcome' $afterTheTrip $failedNotice", framing, StringComparison.Ordinal);
        var split = pull.IndexOf(
            "if ($failedPullNeededRoom -and -not (Assert-ImagesSplitGivesTheResultRoom $afterTheTrip))", edge, StringComparison.Ordinal);
        var dialog = pull.IndexOf("Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'", split, StringComparison.Ordinal);

        Assert.True(cancellation > 0 && settings > cancellation && back > settings && mode > back && framing > mode &&
            edge > framing && split > edge && dialog > split,
            "the failed pull is framed again, and gets its split again, right after Images is shown again and before anything else");
        Assert.Contains("$afterTheTrip = 'failed pull (after Settings)'", pull, StringComparison.Ordinal);
        // Where the harness asks for no framing, the result is checked as it was the first time.
        Assert.Contains("if ($framingBack -ne 'Legacy') {", pull, StringComparison.Ordinal);
        Assert.Contains("elseif (-not $PseudoLocale) {", pull, StringComparison.Ordinal);
    }

    // The page reports its split to the smoke build only, and the bar tells the page when a result opens, closes or changes.
    [Fact]
    public void ThePageRecomputesItsSplitWhenAResultOpensClosesOrChangesAndOnlyTheSmokeBuildReportsIt()
    {
        var page = SourceTree.Read(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs")).ReplaceLineEndings("\n");
        var bar = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");

        // A collapsed element is not laid out and raises no SizeChanged, so the bar says so itself.
        Assert.Contains("public event EventHandler? ResultChanged;", bar, StringComparison.Ordinal);
        var apply = bar[bar.IndexOf("    private void Apply()", StringComparison.Ordinal)..];
        apply = apply[..apply.IndexOf("\n    private void ApplyRefreshState()", StringComparison.Ordinal)];
        Assert.Contains("if (wasShown)\n                RaiseResultChanged();", apply, StringComparison.Ordinal);
        Assert.Contains("StartReveal();\n                RaiseResultChanged();", apply, StringComparison.Ordinal);
        Assert.Contains("Bar.IsOpen = true;\n        StartReveal();\n        RaiseResultChanged();", apply, StringComparison.Ordinal);
        Assert.Contains(
            "DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>\n            AppShutdown.Run(this, () => ResultChanged?.Invoke(this, EventArgs.Empty)));",
            bar, StringComparison.Ordinal);

        Assert.Contains(
            "ImagesOutcomeBar.ResultChanged += (_, _) =>\n        {\n            ImagesOutcomeBar.UpdateLayout();\n            UpdateImagesControlsCap();\n        };",
            page, StringComparison.Ordinal);
        Assert.Contains("ImagesControlsStack.SizeChanged += (_, _) =>", page, StringComparison.Ordinal);

        // The split is reported after every update, inside the smoke build and nowhere else.
        var update = page[page.IndexOf("    private void UpdateImagesControlsCap()", StringComparison.Ordinal)..];
        update = update[..update.IndexOf("\n    public static string EmptyStateActionAutomationId", StringComparison.Ordinal)];
        Assert.Contains("#if PODWIN_UI_SMOKE\n        PublishSplit();\n#endif", update, StringComparison.Ordinal);
        Assert.Contains("#if PODWIN_UI_SMOKE\n    // For the smoke harness:", update, StringComparison.Ordinal);
        Assert.Contains(
            "$\"NativeSmokeImagesSplit;Cap={ImagesControlsViewport.MaxHeight};Usual={usual};Host={ImagesLayout.ActualHeight};Room={room};Floor={floor};Result={result};" +
            "Viewer={ImagesControlsViewport.ActualHeight};Port={ImagesControlsViewport.ViewportHeight};Extent={ImagesControlsViewport.ExtentHeight};" +
            "Offset={ImagesControlsViewport.VerticalOffset};Clips={ViewerClips()}\"",
            update, StringComparison.Ordinal);
        // The viewer's own numbers follow the viewer: the page publishes again when it changes size or scrolls, from inside the
        // smoke build, so that a run that fails reads them as they are then and not as they were at the last cap.
        Assert.Contains("ImagesControlsViewport.SizeChanged += (_, _) => PublishSplit();", update, StringComparison.Ordinal);
        Assert.Contains("if (!args.IsIntermediate)\n                    PublishSplit();", update, StringComparison.Ordinal);
        Assert.Contains("var usual = ImagesVerticalBudget.ControlCap(ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked);", update, StringComparison.Ordinal);
        Assert.Contains("var room = ImagesVerticalBudget.ListRoom(uiSettings.TextScaleFactor, rows.IsStacked);", update, StringComparison.Ordinal);
        Assert.Contains("var floor = ImagesVerticalBudget.ListRoomAtFloor(uiSettings.TextScaleFactor, rows.IsStacked);", update, StringComparison.Ordinal);
        Assert.Contains("var result = ImagesOutcomeBar.Visibility == Visibility.Visible ? \"open\" : \"closed\";", update, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(page, "#if PODWIN_UI_SMOKE"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(page, "#endif"));
        Assert.Contains("NativeSmokeImagesSplit;", page, StringComparison.Ordinal);
        Assert.True(page.IndexOf("NativeSmokeImagesSplit;", StringComparison.Ordinal) > page.IndexOf("#if PODWIN_UI_SMOKE\n    // For the smoke harness", StringComparison.Ordinal));
    }

    // A page that comes back lays itself out before its result bar has loaded, and a bar that has not loaded can't be
    // measured. The page then measured no result and took back the room that it had given it, until the next resize. So the
    // bar that loads with a result tells its page, in the same late work that resumes its reveal and before it.
    [Fact]
    public void TheBarTellsItsPageToMeasureItAgainWhenItLoadsWithAResult()
    {
        var bar = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        string Method(string signature)
        {
            var body = bar[bar.IndexOf(signature, StringComparison.Ordinal)..];
            return body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
        }

        Assert.Contains("Loaded += (_, _) => AppShutdown.Run(this, Resume);", bar, StringComparison.Ordinal);
        Assert.Contains(
            "if (shown is not null)\n            RaiseResultChanged();\n        ResumeReveal();",
            Method("    private void Resume()"), StringComparison.Ordinal);
        // The reason: the bar answers no measure until it has loaded.
        Assert.StartsWith(
            "    public ResultSpace? MeasureSpace()\n    {\n        if (!IsLoaded ||",
            Method("    public ResultSpace? MeasureSpace()"), StringComparison.Ordinal);
    }
}
