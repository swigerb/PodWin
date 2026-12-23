using System.Globalization;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Fakes and harness steps that #342 adds for live resource usage, pausable session events and log filters.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task StdoutOnlyLogSourceSendsOneStdoutLineAndNoStderr()
    {
        var fake = new NativeSmokeRuntime();
        var source = fake.CreateLogSource(new ContainerLogOptions(Since: NativeSmokeRuntime.StdoutOnlyLogSince));
        using var cancellation = new CancellationTokenSource();
        await using var chunks = source.ReadAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);

        Assert.True(await chunks.MoveNextAsync());
        Assert.Equal(LogOutput.StandardOutput, chunks.Current.Stream);
        Assert.Equal(NativeSmokeRuntime.SmokeLogStdout,
            System.Text.Encoding.UTF8.GetString(chunks.Current.Bytes.Span).TrimEnd());
        // A stderr line would arrive at once. The next step is the wait before the stream ends.
        var next = chunks.MoveNextAsync().AsTask();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
    }

    [Fact]
    public void ContainerDetailsHarnessFiltersLogStreamsAndProvesTheTerminalStyleHint()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var details = FunctionBody(source, "function Assert-ContainerDetails {");
        var filters = FunctionBody(source, "function Assert-LogStreamFilters(");
        var toggle = FunctionBody(source, "function Switch-LogToggle(");
        var english = LocalizationTests.English;
        string ToggleName(string label) => string.Format(
            CultureInfo.InvariantCulture, english.GetString("ContainerLogsStreamToggleName"), label);

        // Assistive technology toggles through the pattern, which raises no Click.
        Assert.Contains("[System.Windows.Automation.TogglePattern]::Pattern", toggle, StringComparison.Ordinal);
        Assert.DoesNotContain("InvokePattern", toggle, StringComparison.Ordinal);
        // The names and counts that the harness expects are the ones the resources give.
        foreach (var expected in new[]
                 {
                     ToggleName(english.GetString("ContainerLogsStdoutLabel")),
                     ToggleName(english.GetString("ContainerLogsStderrLabel")),
                     english.GetString("ContainerLogsCopyFilteredName"),
                     english.GetString("ContainerLogsSaveFilteredName"),
                     english.GetString("ContainerLogsCopyFilteredText"),
                     english.GetString("ContainerLogsSaveFilteredText"),
                     english.GetString("ContainerLogsMatchCountOne"),
                     "2 matches"
                 })
            Assert.Contains($"'{expected}'", filters + details, StringComparison.Ordinal);
        Assert.Contains("the last stream toggle staying on", filters, StringComparison.Ordinal);
        Assert.Contains($"'{english.GetString("ContainerLogsFilterEmptyStderr")}'", details, StringComparison.Ordinal);
        // The filters run after the search count, and nothing reaches the fake runtime before or after them.
        Assert.Matches(@"Assert-Calls 2 \$trace\s+Assert-LogStreamFilters \$opening\s+Assert-Calls 2 \$trace", details);
        // The terminal-style stream is a second Follow, so the expected trace grows by one read.
        string since = NativeSmokeRuntime.StdoutOnlyLogSince.ToString(
            "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        Assert.Contains($"SetValue('{since}')", details, StringComparison.Ordinal);
        Assert.Matches(
            @"SetValue\('" + since + @"'\)[\s\S]*?\$trace \+= ',gate:Logs,info,logs:follow'\s+Assert-Calls 2 \$trace",
            details);
    }

    [Fact]
    public async Task EventsScenarioSendsTheHeldBurstsOnlyAfterEachPauseOfTheSecondWatch()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.EventsArgument]);
        await foreach (var _ in fake.CreateEventSource().SubscribeAsync(default))
        {
        }
        using var cancellation = new CancellationTokenSource();
        await using var second = fake.CreateEventSource().SubscribeAsync(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);
        for (var index = 0; index <= SessionEventsViewModel.EventCapacity; index++)
            Assert.True(await second.MoveNextAsync());

        // Nothing arrives until the person pauses, and a Resume releases nothing.
        var pending = second.MoveNextAsync().AsTask();
        fake.NoteEventsPauseChanged(false);
        await Task.Yield();
        Assert.False(pending.IsCompleted);

        fake.NoteEventsPauseChanged(true);
        Assert.True(await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        var first = new List<string> { second.Current.Actor.ID };
        for (var count = 1; count < 12; count++)
        {
            Assert.True(await second.MoveNextAsync());
            first.Add(second.Current.Actor.ID);
        }
        Assert.Equal(Enumerable.Range(1, 12).Select(number => $"native-smoke-held-{number}"), first);

        pending = second.MoveNextAsync().AsTask();
        await Task.Yield();
        Assert.False(pending.IsCompleted);
        fake.NoteEventsPauseChanged(true);
        Assert.True(await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        var overflow = new List<string> { second.Current.Actor.ID };
        for (var count = 1; count < 130; count++)
        {
            Assert.True(await second.MoveNextAsync());
            overflow.Add(second.Current.Actor.ID);
        }
        Assert.Equal(Enumerable.Range(13, 130).Select(number => $"native-smoke-held-{number}"), overflow);
        Assert.All(new[] { first, overflow }, ids => Assert.Equal(ids.Count, ids.Distinct().Count()));

        pending = second.MoveNextAsync().AsTask();
        fake.NoteEventsPauseChanged(true);
        await Task.Yield();
        Assert.False(pending.IsCompleted);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public void EventsHarnessPausesTwiceCountsTheHeldEventsAndLetsStopEndThePause()
    {
        var source = File.ReadAllText(HarnessSource.ExpandedOutputPath()).ReplaceLineEndings("\n");
        var pauseJourney = FunctionBody(source, "function Assert-EventsPauseJourney {");
        var journey = FunctionBody(source, "function Assert-EventsJourney {");
        const int burst = SessionEventsViewModel.EventCapacity + 1;
        const int firstHeld = 12;
        const int secondHeld = 130;

        // Texts come from the resources, so the harness follows a change of wording.
        foreach (var key in new[]
                 {
                     "SessionEventsPause", "SessionEventsResume", "SessionEventsPausedStatus",
                     "SessionEventsWatchingStatus", "SessionEventsResumeNew", "SessionEventsPausedDropped"
                 })
            Assert.Contains($"Get-ResourceValue '{key}'", pauseJourney, StringComparison.Ordinal);
        // The numbers follow from the fake's bursts and the buffer limit, not from a copy of them.
        Assert.Contains($"$resumeNew -f {firstHeld}", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"$resumeNew -f {secondHeld}", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"$droppedNote -f {secondHeld - SessionEventsViewModel.EventCapacity}, {SessionEventsViewModel.EventCapacity}",
            pauseJourney, StringComparison.Ordinal);
        var oldestShown = burst - SessionEventsViewModel.EventCapacity + 1;
        Assert.Contains($"'*native-smoke-event-{oldestShown}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'*native-smoke-event-{oldestShown + firstHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'native-smoke-held-{firstHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'native-smoke-held-{firstHeld + secondHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains(
            $"'*native-smoke-held-{firstHeld + secondHeld - SessionEventsViewModel.EventCapacity + 1}'",
            pauseJourney, StringComparison.Ordinal);
        // The list must not change while paused, and the status line must not speak again for held events.
        Assert.Contains("Events were shown while paused.", pauseJourney, StringComparison.Ordinal);
        Assert.Contains("The status line changed when events arrived while paused.", pauseJourney, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'session-events-paused'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'session-events-paused-dropped'", pauseJourney, StringComparison.Ordinal);
        // The journey ends paused and runs inside the second watch, so Stop must end the pause.
        Assert.Matches(
            @"'A fresh watch did not Start explicitly\.' \}\s+Assert-EventsPauseJourney\s+Invoke-Button 'PrimaryButton'",
            journey);
        Assert.Contains("-not (By-Id 'SessionEventsPause')", journey, StringComparison.Ordinal);
    }
}
