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
        // The search box is in view before it is typed in, and the count is waited for on screen, not looked at once.
        Assert.Matches(
            @"Wait-InViewport \{ By-Id 'ContainerLogsSearch' \}[^\n]*\n\s+\$search\.GetCurrentPattern\(\[System\.Windows\.Automation\.ValuePattern\]::Pattern\)\.SetValue\('needle'\)\n\s+\$null = Wait-LogMatchCountOnScreen '2 matches'",
            details);
        // The end of the terminal-style stream is read from the state line by the id that the app gives it. The name that the
        // line once had is gone, and the line need not be on screen: the note above the output scrolls the dialog.
        Assert.DoesNotContain("Log stream status", details, StringComparison.Ordinal);
        Assert.Matches(
            @"\$status = By-Id 'ContainerLogsState'\n\s+if \(\$status -and \(Read-ElementText \$status\)\.Trim\(\) -ceq 'Log stream ended'\) \{ \$status \}\n\s+\} ""completed status after the terminal-style stream",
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
                     "ResourceUsageLiveLimits", "ResourceUsageLiveStoppedFailedDetails", "ContainerResourceUsageLiveOldDetails.Text",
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
            "Wait-LiveUsageHeard $started",
            "A skipped turn was shown as a failed reading.",
            "Wait-LiveUsageHeard $paused",
            "Assert-NoLiveUsageReads 'while paused'",
            "'Details of live usage that is on'",
            // The next step turns live usage off, which would replace the resume text before the line was still for 400 ms.
            "Wait-LiveUsageHeard $resumed",
            "Set-LiveUsageToggle $false",
            "Assert-LiveUsageSaid @($started, $paused, $resumed, $off)",
            "$run2Mark = Get-LiveRegionMark",
            "Confirm-LiveUsageStart $consentTitle 'run 2'",
            "a failed reading ends live usage and the text says how to go on",
            "Live usage stayed on after a failed reading.",
            "Assert-NoLiveUsageReads 'after a failed reading'",
            "'Details of live usage that a failed reading ended'",
            "Assert-WholeRowAtMinimumWindow 'ContainerResourceUsageLiveTable' 'smoke-live-web'",
            "Assert-FirstRowWithoutScrolling 'ContainerResourceUsageScroll' 'ContainerResourceUsageLiveTable'",
            // The keyboard, the explanations and the smaller window must not make the line speak again.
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
        Assert.Contains("Check the session", failed, StringComparison.Ordinal);
        Assert.Contains("Read resource usage", english.GetString("ResourceUsageLiveStoppedFailedDetails"), StringComparison.Ordinal);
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

    // The status line is read once it has been still for 400 ms, so a text that the next change follows sooner is never read
    // (hosted run of 54acb2ea: the resume text was replaced by the stop text). The journey waits for the listener to hear a
    // text before it changes the line again. The check runs only in the VM; here the listener is a list.
    [Fact]
    public async Task TheLiveUsageJourneyWaitsUntilTheListenerHeardATextAndFailsWhenItNeverDoes()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LiveRegionListener", "Get-LiveRegionMark", "Get-LiveRegionEvents", "Format-LiveRegionEvents",
                "Throw-LiveRegionFailure", "Wait-LiveUsageHeard"],
            """
            $TimeoutSeconds = 1
            $script:sleeps = 0
            $script:onSleep = $null
            function Assert-Running { }
            function Start-Sleep {
                param([int] $Milliseconds)
                $script:sleeps++
                if ($script:onSleep) { & $script:onSleep }
                [System.Threading.Thread]::Sleep($Milliseconds)
            }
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
                $script:sleeps = 0
                $script:onSleep = $null
                try { & $Body *> $null; "$Name=passed;sleeps=$script:sleeps" }
                catch { "$Name=failed: $($_.Exception.Message);sleeps=$script:sleeps" }
            }
            $line = 'ContainerResourceUsageStatus'

            Try-Case 'already-heard' { Hear $line 'resumed'; Wait-LiveUsageHeard 'resumed' 'case' 0 }
            Try-Case 'heard-while-waiting' {
                $script:onSleep = { if ($script:sleeps -eq 3) { Hear $line 'resumed' } }
                Wait-LiveUsageHeard 'resumed' 'case' 0
            }
            Try-Case 'another-text' { Hear $line 'paused'; Wait-LiveUsageHeard 'resumed' 'case' 0 }
            Try-Case 'another-line' { Hear 'NetworksStatus' 'resumed'; Wait-LiveUsageHeard 'resumed' 'case' 0 }
            Try-Case 'before-the-mark' {
                Hear $line 'resumed'
                $mark = Get-LiveRegionMark
                Wait-LiveUsageHeard 'resumed' 'case' $mark
            }
            Try-Case 'nothing-heard' { Wait-LiveUsageHeard 'resumed' 'case' 0 }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal("passed;sleeps=0", results["already-heard"]);
        var waited = results["heard-while-waiting"];
        Assert.StartsWith("passed;sleeps=", waited, StringComparison.Ordinal);
        Assert.True(int.Parse(waited["passed;sleeps=".Length..], CultureInfo.InvariantCulture) >= 3, waited);
        // A text that another text, another line or an earlier mark stands for is not the text that was waited for.
        foreach (var name in new[] { "another-text", "another-line", "before-the-mark", "nothing-heard" })
            Assert.True(
                results[name].StartsWith("failed: case : ContainerResourceUsageStatus never said [resumed].", StringComparison.Ordinal),
                $"{name}: {results[name]}");
    }

    // After typing in the search box the dialog scrolls to it if it was out of view, and the count beside the box is on screen
    // once that has settled (hosted run of 54acb2ea at 200% text with High Contrast: one look found the count offscreen).
    [Fact]
    public async Task TheLogMatchCountCheckWaitsForTheCountToBeOnScreenAndNeedsItsText()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-LogMatchCountOnScreen"],
            """
            $script:polls = 0
            $script:offscreen = @()
            $script:text = ''
            $script:present = $true
            function Read-ElementText($Element) { $Element.Text }
            function By-Name([string] $Name) {
                $script:polls++
                if ($Name -cne 'Log search match count' -or -not $script:present) { return $null }
                $index = [Math]::Min($script:polls, $script:offscreen.Count) - 1
                [pscustomobject]@{ Text = $script:text; Current = [pscustomobject]@{ IsOffscreen = $script:offscreen[$index] } }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($look = 1; $look -le 6; $look++) {
                    $found = & $Condition
                    if ($found) { return $found }
                }
                throw "Timed out waiting for $Description"
            }
            function Try-Case([string] $Name, [bool[]] $Offscreen, [string] $Text, [bool] $Present) {
                $script:polls = 0
                $script:offscreen = $Offscreen
                $script:text = $Text
                $script:present = $Present
                try {
                    $found = Wait-LogMatchCountOnScreen '2 matches' 'the count'
                    "$Name=passed;polls=$script:polls;offscreen=$($found.Current.IsOffscreen)"
                }
                catch { "$Name=failed: $($_.Exception.Message);polls=$script:polls" }
            }

            Try-Case 'on-screen-at-once' @($false) '2 matches' $true
            Try-Case 'offscreen-while-the-dialog-scrolls' @($true, $true, $false) '2 matches' $true
            Try-Case 'never-on-screen' @($true) '2 matches' $true
            Try-Case 'another-count-on-screen' @($false) '1 match' $true
            Try-Case 'no-count' @($false) '2 matches' $false
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        Assert.Equal("passed;polls=1;offscreen=False", results["on-screen-at-once"]);
        // Two looks found it offscreen while the dialog scrolled. The third found it on screen, and that is the one that counts.
        Assert.Equal("passed;polls=3;offscreen=False", results["offscreen-while-the-dialog-scrolls"]);
        foreach (var name in new[] { "never-on-screen", "another-count-on-screen", "no-count" })
            Assert.True(results[name] == "failed: Timed out waiting for the count;polls=6", $"{name}: {results[name]}");
    }

    // What is on screen depends on the layout, and the paused status line and the count on Resume change it by a whole row at
    // 200% text (hosted run of 54acb2ea: the rows on screen differed while the list did not). The list is compared at its ends,
    // with the rows that it holds, so the number of rows that fit does not matter.
    [Fact]
    public async Task TheEventsListIsComparedAtItsTwoEndsWhateverNumberOfRowsIsOnScreen()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Wait-EventRows", "Assert-EventsListKept"],
            """
            $TimeoutSeconds = 0.3
            function Assert-Running { }
            function Start-Sleep { param([int] $Milliseconds) }
            $script:position = 0
            $script:items = @()
            $script:realized = 5
            function Move-EventsList([string] $To) { $script:position = if ($To -eq 'End') { 100 } else { 0 } }
            function Get-RealizedEventRowNames {
                $items = @($script:items)
                if ($items.Count -eq 0) { return @() }
                $count = [Math]::Min($script:realized, $items.Count)
                if ($script:position -eq 0) { $items[0..($count - 1)] } else { $items[($items.Count - $count)..($items.Count - 1)] }
            }
            function Rows([int] $From, [int] $To, [string] $Prefix = 'native-smoke-event-') {
                $From..$To | ForEach-Object { "00:00:0$_ container start $Prefix$_" }
            }
            function Try-Case([string] $Name, [string[]] $Items, [int] $Realized) {
                $script:items = $Items
                $script:realized = $Realized
                $script:position = 0
                try {
                    Assert-EventsListKept 'native-smoke-event-2' 'native-smoke-event-101'
                    "$Name=passed;end=$script:position"
                }
                catch { "$Name=failed: $($_.Exception.Message);end=$script:position" }
            }
            $kept = @(Rows 2 101)

            Try-Case 'five-rows-held' $kept 5
            Try-Case 'one-row-held' $kept 1
            Try-Case 'two-rows-held' $kept 2
            Try-Case 'held-events-after-the-newest' ($kept + @(Rows 1 12 'native-smoke-held-')) 3
            Try-Case 'the-oldest-event-is-gone' @(Rows 3 101) 3
            Try-Case 'the-newest-event-is-not-last' @(Rows 2 100) 3
            Try-Case 'a-held-event-in-sight' @('a native-smoke-event-2', 'b native-smoke-held-1', 'c native-smoke-event-101') 3
            Try-Case 'no-row-held' @() 5
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        // The same list passes however many of its rows the list holds, and the list goes back to its start.
        foreach (var name in new[] { "five-rows-held", "one-row-held", "two-rows-held" })
            Assert.True(results[name] == "passed;end=0", $"{name}: {results[name]}");
        foreach (var name in new[]
                 {
                     "held-events-after-the-newest", "the-oldest-event-is-gone", "the-newest-event-is-not-last",
                     "a-held-event-in-sight", "no-row-held"
                 })
            Assert.True(results[name] == "failed: Events were shown while paused.;end=0", $"{name}: {results[name]}");
        // The failure says what the list held at the two ends.
        Assert.Contains("EventsListChanged; Oldest=native-smoke-event-2; Newest=native-smoke-event-101; AtStart=",
            run.Error, StringComparison.Ordinal);
    }

    // The key in the same instant as the focus left the focus at the last event and the view at the first one (hosted ARM64 run
    // 51757901961). The list gets the focus only when it lacks it, and then a moment to settle.
    [Fact]
    public async Task TheEventsListHasTheFocusForAMomentBeforeTheKeyThatMovesIt()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Move-EventsList"],
            """
            $script:steps = [System.Collections.Generic.List[string]]::new()
            $script:inside = $false
            function Initialize-KeyboardInput { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) { & $Condition }
            function By-Id([string] $Id) {
                $list = [pscustomobject]@{ Id = $Id }
                $list | Add-Member ScriptMethod SetFocus { $script:steps.Add("focus $($this.Id)"); $script:inside = $true } -PassThru
            }
            function Test-ContainerRunFocusWithin([string] $Id) { $script:inside }
            function Assert-FocusWithin([string] $HostId, [string] $Description) { $script:steps.Add("check $HostId") }
            function Start-Sleep([int] $Milliseconds) { $script:steps.Add("wait $Milliseconds") }
            function Send-Chord([uint16[]] $Modifiers, [uint16] $Key) { $script:steps.Add("key $Key") }

            Move-EventsList End
            "outside=$($script:steps -join ',')"
            $script:steps.Clear()
            Move-EventsList Start
            "inside=$($script:steps -join ',')"
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        Assert.Equal(
            ["outside=focus SessionEventsList,check SessionEventsList,wait 500,key 35", "inside=key 36"],
            run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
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
                     "SessionEventsWatchingStatus", "SessionEventsResumeNew", "SessionEventsPausedDropped",
                     "SessionEventsPausedDroppedShort", "SessionEventsPauseHelp", "SessionEventsCapNote"
                 })
            Assert.Contains($"Get-ResourceValue '{key}'", pauseJourney, StringComparison.Ordinal);
        // The numbers follow from the fake's bursts and the buffer limit, not from a copy of them.
        Assert.Contains($"$resumeNew -f {firstHeld}", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"$resumeNew -f {secondHeld}", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"$droppedNote -f {secondHeld - SessionEventsViewModel.EventCapacity}, {SessionEventsViewModel.EventCapacity}",
            pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"$droppedShort -f {secondHeld - SessionEventsViewModel.EventCapacity}", pauseJourney, StringComparison.Ordinal);
        // Every explanation is found behind Details, and the list keeps a whole row at the smallest window, also before any scrolling.
        Assert.Contains("Assert-FirstRowWithoutScrolling 'SessionEventsScroll' 'SessionEventsList'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains("Assert-DetailsByKeyboard 'SessionEventsDetails'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"Assert-WholeRowAtMinimumWindow 'SessionEventsList' 'native-smoke-held-{firstHeld}'",
            pauseJourney, StringComparison.Ordinal);
        var oldestShown = burst - SessionEventsViewModel.EventCapacity + 1;
        Assert.Contains($"'*native-smoke-event-{oldestShown}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'*native-smoke-event-{oldestShown + firstHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'native-smoke-held-{firstHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains($"'native-smoke-held-{firstHeld + secondHeld}'", pauseJourney, StringComparison.Ordinal);
        Assert.Contains(
            $"'*native-smoke-held-{firstHeld + secondHeld - SessionEventsViewModel.EventCapacity + 1}'",
            pauseJourney, StringComparison.Ordinal);
        // The list must not change while paused, and the status line must not speak again for held events. What is on screen
        // depends on the layout, so the list is compared at its two ends: the oldest event that fits and the newest of the burst.
        Assert.Contains($"Assert-EventsListKept 'native-smoke-event-{oldestShown}' 'native-smoke-event-{burst}'",
            pauseJourney, StringComparison.Ordinal);
        Assert.Contains("Events were shown while paused.", FunctionBody(source, "function Assert-EventsListKept("),
            StringComparison.Ordinal);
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
