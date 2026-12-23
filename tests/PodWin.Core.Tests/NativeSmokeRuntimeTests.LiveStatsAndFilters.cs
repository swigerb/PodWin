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
    public async Task LiveUsageScriptGivesRunOneBusyTurnsAndRunTwoOneFailedReadingThenBackToSnapshots()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        await using var service = new OwnedSessionService(fake, fake, new WslcClient(fake));
        await service.CreateAsync(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedRequest, default);
        var target = new RuntimeSession(70, "PodWin");

        // Before a run starts, a read is the snapshot of the earlier journey.
        Assert.Equal(["smoke-web", "smoke-zero"], (await fake.ReadResourceUsageAsync(target, default)).Select(row => row.Name));

        fake.NoteLiveUsageStarting();
        for (var reading = 1; reading <= 8; reading++)
        {
            if (reading is >= 5 and <= 7)
            {
                Assert.Throws<SessionOperationBusyException>(() => { _ = fake.ReadResourceUsageAsync(target, default); });
                continue;
            }
            var rows = await fake.ReadResourceUsageAsync(target, default);
            Assert.Equal(["smoke-live-web", "smoke-live-db"], rows.Select(row => row.Name));
            Assert.Equal($"{10 + reading}.00%", rows[0].CPUPerc);
            Assert.Equal($"{20 + reading}MiB / 1GiB", rows[0].MemUsage);
        }

        // Run 2 reads once, and its second reading fails. That ends the run in the app, so the script needs no more.
        fake.NoteLiveUsageStarting();
        Assert.Equal("11.00%", (await fake.ReadResourceUsageAsync(target, default))[0].CPUPerc);
        Assert.Throws<IOException>(() => { _ = fake.ReadResourceUsageAsync(target, default); });

        // Run 3 starts from its own first reading.
        fake.NoteLiveUsageStarting();
        Assert.Equal("11.00%", (await fake.ReadResourceUsageAsync(target, default))[0].CPUPerc);

        fake.NoteLiveUsageEnded();
        Assert.Equal(["smoke-web", "smoke-zero"], (await fake.ReadResourceUsageAsync(target, default)).Select(row => row.Name));
        Assert.Equal(1 + 8 + 2 + 1 + 1, fake.ResourceUsageReads);
    }

    [Fact]
    public void OwnedSessionHarnessProvesLiveUsageIsOffByDefaultAndEveryWayItEnds()
    {
        var script = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        var wrapper = FunctionBody(script, "function Assert-LiveUsageJourney(");
        var journey = wrapper + FunctionBody(script, "function Assert-LiveUsageRuns(");
        var owned = FunctionBody(script, "function Assert-OwnedSessionJourney {");
        var english = LocalizationTests.English;

        // The texts come from the resources, so the harness follows a change of wording.
        foreach (var key in new[]
                 {
                     "ResourceUsageLiveStarted", "ResourceUsageLivePaused", "ResourceUsageLiveResumed",
                     "ResourceUsageLiveStoppedPerson", "ResourceUsageLiveStoppedFailed",
                     "ResourceUsageLiveStoppedMinimized", "ResourceUsageLiveConsentTitle", "ResourceUsageChartCpuLabel",
                     "ResourceUsageChartMemoryLabel", "ResourceUsageChartText", "ResourceUsageLiveLockNote",
                     "ResourceUsageLiveBusyNote", "ResourceUsageRead"
                 })
            Assert.Contains($"Get-ResourceValue '{key}'", journey, StringComparison.Ordinal);
        Assert.Equal("Resume", english.GetString("ResourceUsageLiveResume"));
        // Off first, declined without a read, then each way a run ends, in the order the fake's script needs.
        var order = new[]
        {
            "Live usage was on before anyone confirmed it.",
            "Declining the confirmation turned live usage on.",
            "$run1Mark = Get-LiveRegionMark",
            "Confirm-LiveUsageStart $consentTitle 'run 1'",
            "A skipped turn was shown as a failed reading.",
            "Assert-NoLiveUsageReads 'while paused'",
            "Assert-LiveUsageSaid @($started, $paused, $resumed, $off)",
            "$run2Mark = Get-LiveRegionMark",
            "Confirm-LiveUsageStart $consentTitle 'run 2'",
            "a failed reading ends live usage and the text says how to go on",
            "Live usage stayed on after a failed reading.",
            "Assert-NoLiveUsageReads 'after a failed reading'",
            "Assert-LiveUsageSaid @($started, $failed)",
            "Confirm-LiveUsageStart $consentTitle 'run 3'",
            "Assert-NoLiveUsageReads 'after the window was minimized'",
            "Confirm-LiveUsageStart $consentTitle 'run 4'",
            "Assert-NoLiveUsageReads 'after the dialog was closed'",
            "Live usage added calls other than stats readings"
        };
        var position = -1;
        foreach (var step in order)
        {
            var next = journey.IndexOf(step, position + 1, StringComparison.Ordinal);
            Assert.True(next > position, $"'{step}' is missing or out of order in the live usage journey.");
            position = next;
        }
        // One listener serves the runs and is stopped in a finally, whatever the runs do.
        Assert.Matches(
            @"Start-LiveRegionListener\n\s*try \{\n\s*return Assert-LiveUsageRuns \$BaseTrace\n\s*\}\n\s*finally \{\n\s*Stop-LiveRegionListener\n\s*\}",
            wrapper);
        // The retry and the pause after three failures are gone, and so are their texts.
        foreach (var retired in new[] { "ResourceUsageLiveFailing", "ResourceUsageLivePausedFailures", "ResourceUsageLiveRecovered" })
        {
            Assert.DoesNotContain(retired, journey, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => english.GetString(retired));
        }
        // The way forward that the harness waits for is the one that the text gives.
        var failed = english.GetString("ResourceUsageLiveStoppedFailed");
        Assert.Contains("check the session", failed, StringComparison.Ordinal);
        Assert.Contains("Read resource usage", failed, StringComparison.Ordinal);
        Assert.Contains("[System.Windows.Automation.TogglePattern]::Pattern", journey + FunctionBody(script, "function Set-LiveUsageToggle("),
            StringComparison.Ordinal);
        Assert.Contains("Assert-Calls 0 $BaseTrace", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'resource-usage-live-light'", journey, StringComparison.Ordinal);
        Assert.Contains("Save-DetailsScreenshot 'resource-usage-live-failed'", journey, StringComparison.Ordinal);
        // The journey runs inside the owned session journey, after the two snapshot reads, and closes through them.
        Assert.Matches(
            @"\$statsTrace = ""\$statsTrace,owned:stats""\s+Assert-Calls 0 \$statsTrace\s+\$statsTrace = Assert-LiveUsageJourney \$statsTrace\s+Assert-Calls 0 \$statsTrace\s+Invoke-Button 'ContainerResourceUsageClose'",
            owned);
    }

    // The check runs only in the VM. Here the listener is a list, and the check is the one that the harness uses.
    [Fact]
    public async Task TheLiveUsageAnnouncementCheckNeedsEveryChangeOfTheRunOnceInOrderAndNothingMoreFromTheLine()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LiveRegionListener", "Get-LiveRegionMark", "Get-LiveRegionEvents", "Format-LiveRegionEvents",
                "Throw-LiveRegionFailure", "Assert-LiveUsageSaid"],
            """
            $script:waited = 0
            function Wait-LiveRegionQuiet([int] $Milliseconds) { $script:waited += $Milliseconds }
            function Start-Fake {
                $script:liveRegionListener = [pscustomobject]@{ Events = [System.Collections.ArrayList]::new() }
                $script:liveRegionListener | Add-Member -MemberType ScriptProperty -Name Count -Value { $this.Events.Count }
                $script:liveRegionListener | Add-Member -MemberType ScriptMethod -Name Since -Value {
                    param([int] $index)
                    @($this.Events | Select-Object -Skip $index)
                }
            }
            function Hear([string] $Id, [string] $Name) {
                [void] $script:liveRegionListener.Events.Add(
                    [pscustomobject]@{ Utc = [DateTime]::UtcNow; AutomationId = $Id; Name = $Name })
            }
            function Try-Case([string] $Name, [scriptblock] $Body) {
                Start-Fake
                try { & $Body *> $null; "$Name=passed" }
                catch { "$Name=failed: $($_.Exception.Message)" }
            }
            $line = 'ContainerResourceUsageStatus'
            $texts = @('on', 'paused', 'resumed', 'off')

            Try-Case 'exact' {
                foreach ($text in $texts) { Hear $line $text }
                Assert-LiveUsageSaid $texts 'case' 0
            }
            Try-Case 'other-lines-and-earlier-events-are-not-the-line' {
                Hear $line 'before the mark'
                $mark = Get-LiveRegionMark
                Hear 'SnapshotText' 'Containers read'
                foreach ($text in $texts) { Hear $line $text; Hear 'NetworksStatus' 'something else' }
                Assert-LiveUsageSaid $texts 'case' $mark
            }
            Try-Case 'a-reading-said-something' {
                Hear $line 'on'; Hear $line 'reading 2'; Hear $line 'paused'; Hear $line 'resumed'; Hear $line 'off'
                Assert-LiveUsageSaid $texts 'case' 0
            }
            Try-Case 'the-same-text-twice' {
                Hear $line 'on'; Hear $line 'on'; Hear $line 'paused'; Hear $line 'resumed'; Hear $line 'off'
                Assert-LiveUsageSaid $texts 'case' 0
            }
            Try-Case 'a-change-is-missing' {
                Hear $line 'on'; Hear $line 'resumed'; Hear $line 'off'
                Assert-LiveUsageSaid $texts 'case' 0
            }
            Try-Case 'in-the-wrong-order' {
                Hear $line 'on'; Hear $line 'resumed'; Hear $line 'paused'; Hear $line 'off'
                Assert-LiveUsageSaid $texts 'case' 0
            }
            Try-Case 'a-listener-that-heard-nothing' { Assert-LiveUsageSaid $texts 'case' 0 }
            "waited=$script:waited"
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal("passed", results["exact"]);
        Assert.Equal("passed", results["other-lines-and-earlier-events-are-not-the-line"]);
        foreach (var name in new[]
                 {
                     "a-reading-said-something", "the-same-text-twice", "a-change-is-missing", "in-the-wrong-order",
                     "a-listener-that-heard-nothing"
                 })
            Assert.StartsWith("failed: case : ContainerResourceUsageStatus said [", results[name], StringComparison.Ordinal);
        // The check waits for an announcement that is still to come before it counts, once per call.
        Assert.Equal((1500 * 7).ToString(CultureInfo.InvariantCulture), results["waited"]);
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
