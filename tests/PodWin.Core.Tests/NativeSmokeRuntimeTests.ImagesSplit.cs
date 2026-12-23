using System.Text.Json;

namespace PodWin.Core.Tests;

// How the harness reads the split of the Images page, which the smoke build reports on the page (ImagesPage.PublishSplit).
public sealed partial class NativeSmokeRuntimeTests
{
    private static string[] ImagesSplitFunctions =>
        ["Get-ImagesSplit", "Assert-ImagesSplitGivesTheResultRoom", "Assert-ImagesSplitReturns"];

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
        function Status([double] $Cap, [double] $Usual, [string] $Result, [double] $PageHeight = 465) {
            "NativeSmokeImagesSplit;Cap=$Cap;Usual=$Usual;Host=$PageHeight;Result=$Result"
        }
        function Try-Run([string[]] $Statuses, [scriptblock] $Body) {
            $script:queue.Clear()
            foreach ($status in $Statuses) { $script:queue.Enqueue($status) }
            $script:log.Clear()
            $failure = ''
            try { & $Body } catch { $failure = $_.Exception.Message }
            [pscustomobject]@{ Failure = $failure; Log = @($script:log) }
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
            $script:queue.Clear(); $script:queue.Enqueue('NativeSmokeImagesSplit;Cap=Infinity;Usual=279;Host=465;Result=closed')
            $unset = Get-ImagesSplit
            $script:queue.Clear(); $script:queue.Enqueue('NativeSmoke;Reads=2;Trace=x;Theme=Light')
            $other = Get-ImagesSplit
            $script:queue.Clear()
            $none = Get-ImagesSplit

            [pscustomobject]@{
                Open = "$($open.Cap)|$($open.Usual)|$($open.Host)|$($open.ResultOpen)"
                Unset = "$($unset.Cap)|$($unset.ResultOpen)"
                Other = ($null -eq $other); None = ($null -eq $none)

                # The failed pull takes more than the usual split while it is open.
                Room = Try-Run @((Status 279 279 'closed'), (Status 320.5 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
                NoMoreThanUsual = Try-Run @((Status 279 279 'open')) { Assert-ImagesSplitGivesTheResultRoom 'failed pull' }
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

        Assert.Equal("320.5|279|465|True", result.GetProperty("Open").GetString());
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
        Assert.Contains("needed no more than the usual 279 DIP for the controls", Failure("NoMoreThanUsual"), StringComparison.Ordinal);
        Assert.Equal("Timed out waiting for the Images page to give the failed pull result its room.", Failure("NeverOpen"));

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

    [Fact]
    public void ThePullJourneyReadsTheSplitWhileTheFailedPullIsOpenAndAfterItClosed()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var pull = FunctionBody(source, "function Assert-ImagePullJourney {");
        var failure = pull.IndexOf("$script:phase = 'owned image pull failure'", StringComparison.Ordinal);
        var open = pull.IndexOf("Assert-ImagesSplitGivesTheResultRoom 'failed pull'", failure, StringComparison.Ordinal);
        var cancellation = pull.IndexOf("$script:phase = 'owned image pull cancellation'", open, StringComparison.Ordinal);
        var closed = pull.IndexOf("} 'the declined new pull draft leaves no stale outcome'\n    Assert-ImagesSplitReturns 'failed pull'", cancellation, StringComparison.Ordinal);
        var pullStarts = pull.IndexOf("'pull consent title (cancel)'", closed, StringComparison.Ordinal);
        Assert.True(failure > 0 && open > failure && cancellation > open && closed > cancellation && pullStarts > closed,
            "the failed pull's room is read while it is open, and the usual split after the new draft closed it");
        Assert.True(pull.IndexOf("'failed pull' -OffersRefresh -Framing $failedPullFraming", failure, StringComparison.Ordinal) < open);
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
            "DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ResultChanged?.Invoke(this, EventArgs.Empty));",
            bar, StringComparison.Ordinal);

        Assert.Contains(
            "ImagesOutcomeBar.ResultChanged += (_, _) =>\n        {\n            ImagesOutcomeBar.UpdateLayout();\n            UpdateImagesControlsCap();\n        };",
            page, StringComparison.Ordinal);
        Assert.Contains("ImagesOutcomeBar.SizeChanged += (_, _) => UpdateImagesControlsCap();", page, StringComparison.Ordinal);

        // The split is reported after every update, inside the smoke build and nowhere else.
        var update = page[page.IndexOf("    private void UpdateImagesControlsCap()", StringComparison.Ordinal)..];
        update = update[..update.IndexOf("\n    public static string EmptyStateActionAutomationId", StringComparison.Ordinal)];
        Assert.Contains("#if PODWIN_UI_SMOKE\n        PublishSplit();\n#endif", update, StringComparison.Ordinal);
        Assert.Contains("#if PODWIN_UI_SMOKE\n    // For the smoke harness:", update, StringComparison.Ordinal);
        Assert.Contains(
            "$\"NativeSmokeImagesSplit;Cap={ImagesControlsViewport.MaxHeight};Usual={usual};Host={ImagesLayout.ActualHeight};Result={result}\"",
            update, StringComparison.Ordinal);
        Assert.Contains("var usual = ImagesVerticalBudget.ControlCap(ImagesLayout.ActualHeight, uiSettings.TextScaleFactor, rows.IsStacked);", update, StringComparison.Ordinal);
        Assert.Contains("var result = ImagesOutcomeBar.Visibility == Visibility.Visible ? \"open\" : \"closed\";", update, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(page, "#if PODWIN_UI_SMOKE"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(page, "#endif"));
        Assert.Contains("NativeSmokeImagesSplit;", page, StringComparison.Ordinal);
        Assert.True(page.IndexOf("NativeSmokeImagesSplit;", StringComparison.Ordinal) > page.IndexOf("#if PODWIN_UI_SMOKE\n    // For the smoke harness", StringComparison.Ordinal));
    }
}
