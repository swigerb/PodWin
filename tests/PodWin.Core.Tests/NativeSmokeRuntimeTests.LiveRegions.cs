using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task LiveRegionListenerCompilesInWindowsPowerShell()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Initialize-LiveRegionListener"],
            """
            Initialize-LiveRegionListener
            Initialize-LiveRegionListener
            $listener = [PodWinSmoke.LiveRegionListener]
            ($listener.GetMembers() | Where-Object { $_.DeclaringType -eq $listener } |
                ForEach-Object Name | Sort-Object -Unique) -join ','
            [System.Windows.Automation.AutomationElementIdentifiers]::LiveRegionChangedEvent.ProgrammaticName
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var lines = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(".ctor,Count,Dispose,get_Count,Since", lines[0]);
        Assert.Contains("LiveRegionChanged", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveRegionChecksCountWhatTheListenerRecorded()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LiveRegionListener", "Get-LiveRegionMark", "Get-LiveRegionEvents", "Format-LiveRegionEvents",
                "Throw-LiveRegionFailure", "Wait-LiveRegionQuiet", "Assert-LiveRegionAnnouncedOnce",
                "Assert-LiveRegionSilent", "Assert-LiveRegionNeverSaid", "Assert-VolumesResultSpeaksAlone"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { }
            function Get-ExpectedUiText([string] $Text) { $Text }
            function Get-ResourceValue([string] $Key) {
                switch ($Key) {
                    'VolumesReadStale' { 'Stale text' }
                    'VolumesReadFailed' { 'Failed text' }
                    default { throw "Unexpected resource $Key." }
                }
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
                try { & $Body *> $null; "$Name=passed" }
                catch { "$Name=failed: $($_.Exception.Message)" }
            }
            # A check that is silent has waited for the announcement that it refuses. Without the wait, a line that is
            # about to speak is missed by a check that is quicker than its pause.
            function Time-Case([string] $Name, [scriptblock] $Body) {
                Start-Fake
                $clock = [System.Diagnostics.Stopwatch]::StartNew()
                try { & $Body *> $null; "$Name=$($clock.ElapsedMilliseconds)" }
                catch { "$Name=failed: $($_.Exception.Message)" }
            }

            Try-Case 'once' { Hear 'Copy' 'Copied'; Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 }
            Try-Case 'twice' {
                Hear 'Copy' 'Copied'; Hear 'Copy' 'Copied'
                Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50
            }
            Try-Case 'never' { Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 }
            Try-Case 'other-line' { Hear 'Read' 'Copied'; Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 }
            Try-Case 'other-text' { Hear 'Copy' 'Failed'; Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 }
            Try-Case 'earlier-text' {
                Hear 'Copy' 'Loading'; Hear 'Copy' 'Copied'
                Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 -Final
            }
            Try-Case 'later-text' {
                Hear 'Copy' 'Copied'; Hear 'Copy' 'Loading'
                Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50 -Final
            }
            Try-Case 'later-text-allowed' {
                Hear 'Copy' 'Copied'; Hear 'Copy' 'Loading'
                Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 50
            }
            Try-Case 'since' {
                Hear 'Copy' 'Copied'
                $mark = Get-LiveRegionMark
                Hear 'Copy' 'Copied'
                Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -Since $mark -QuietMilliseconds 50
            }
            Try-Case 'silent' { Hear 'Other' 'Copied'; Assert-LiveRegionSilent @('Copy', 'Read') 'case' -QuietMilliseconds 50 }
            Try-Case 'silent-but-heard' { Hear 'Read' 'Copied'; Assert-LiveRegionSilent @('Copy', 'Read') 'case' -QuietMilliseconds 50 }
            Try-Case 'silent-since' {
                Hear 'Copy' 'Copied'
                $mark = Get-LiveRegionMark
                Assert-LiveRegionSilent @('Copy') 'case' -Since $mark -QuietMilliseconds 50
            }
            Try-Case 'never-said' { Hear 'Copy' 'Stale'; Assert-LiveRegionNeverSaid 'Copy' @('Snapshot', '') 'case' }
            Try-Case 'never-said-but-said' { Hear 'Copy' ''; Assert-LiveRegionNeverSaid 'Copy' @('Snapshot', '') 'case' }
            Try-Case 'volumes-quiet' { Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 50 }
            Try-Case 'volumes-loading-allowed' {
                Hear 'VolumesInventoryStatus' 'Refreshing'
                Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 50
            }
            Try-Case 'volumes-before-the-mark' {
                Hear 'VolumesInventoryCount' 'Snapshot'
                $mark = Get-LiveRegionMark
                Assert-VolumesResultSpeaksAlone 'case' -Since $mark -QuietMilliseconds 50
            }
            Try-Case 'volumes-stale-heard' {
                Hear 'VolumesInventoryStatus' 'Stale text'
                Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 50
            }
            Try-Case 'volumes-failed-heard' {
                Hear 'VolumesInventoryStatus' 'Failed text'
                Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 50
            }
            Try-Case 'volumes-count-heard' {
                Hear 'VolumesInventoryCount' 'Snapshot'
                Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 50
            }
            Time-Case 'silent-waits' { Assert-LiveRegionSilent @('Copy') 'case' -QuietMilliseconds 600 }
            Time-Case 'once-waits' { Hear 'Copy' 'Copied'; Assert-LiveRegionAnnouncedOnce 'Copy' 'Copied' 'case' -QuietMilliseconds 600 }
            Time-Case 'volumes-waits' { Assert-VolumesResultSpeaksAlone 'case' -QuietMilliseconds 600 }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        foreach (var name in new[]
        {
            "once", "earlier-text", "later-text-allowed", "since", "silent", "silent-since", "never-said",
            "volumes-quiet", "volumes-loading-allowed", "volumes-before-the-mark"
        })
            Assert.Equal("passed", results[name]);
        Assert.Contains("2 times instead of once", results["twice"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["never"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["other-line"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["other-text"], StringComparison.Ordinal);
        Assert.Contains("said something else", results["later-text"], StringComparison.Ordinal);
        Assert.Contains("should have been silent", results["silent-but-heard"], StringComparison.Ordinal);
        Assert.Contains("should never announce", results["never-said-but-said"], StringComparison.Ordinal);
        Assert.Contains("should never announce", results["volumes-stale-heard"], StringComparison.Ordinal);
        Assert.Contains("should never announce", results["volumes-failed-heard"], StringComparison.Ordinal);
        Assert.Contains("should have been silent", results["volumes-count-heard"], StringComparison.Ordinal);

        // Each check that expects silence or the end of an announcement waits for the quiet time that it was given.
        foreach (var name in new[] { "silent-waits", "once-waits", "volumes-waits" })
            Assert.True(int.Parse(results[name], System.Globalization.CultureInfo.InvariantCulture) >= 590,
                $"{name} returned after {results[name]} ms instead of waiting 600 ms.");
    }

    // The listener of a journey is shared by its checks, so that the silent ones are made by a listener that the
    // journey's own announcement has proven to hear.
    [Fact]
    public void StartingTheListenerAgainKeepsTheOneThatRuns()
    {
        var harness = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var start = FunctionBody(harness, "function Start-LiveRegionListener {");

        Assert.Contains("if ($running) { return }", start, StringComparison.Ordinal);
        Assert.True(start.IndexOf("if ($running) { return }", StringComparison.Ordinal) <
            start.IndexOf("[PodWinSmoke.LiveRegionListener]::new($window)", StringComparison.Ordinal));
        Assert.DoesNotContain("Stop-LiveRegionListener", start, StringComparison.Ordinal);
    }

    // The filter check types the filter as a person does, waits for the count to change, and needs the listener to have
    // heard that exact text once. A listener that hears nothing, or hears it twice, or hears another text fails it, and
    // a filter that changes nothing never lets it pass. It always clears the filter again, which changes the count once
    // more, so it marks the status line as changed first: a scenario that ends with it is closed while that line waits.
    [Fact]
    public async Task TheFilterCountCheckNeedsTheChangedCountToBeHeardOnceAndClearsTheFilter()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-LiveRegionListener", "Get-LiveRegionMark", "Get-LiveRegionEvents", "Format-LiveRegionEvents",
                "Throw-LiveRegionFailure", "Wait-LiveRegionQuiet", "Assert-LiveRegionAnnouncedOnce",
                "Assert-FilterCountAnnouncedOnce", "Set-StatusLineChanged"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { }
            function Wait-LiveRegionQuiet([int] $Milliseconds) { }
            function Hear([string] $Id, [string] $Name) {
                [void] $script:liveRegionListener.Events.Add(
                    [pscustomobject]@{ Utc = [DateTime]::UtcNow; AutomationId = $Id; Name = $Name })
            }
            function By-Id([string] $Id) { [pscustomobject]@{ Current = [pscustomobject]@{ Name = $script:shown } } }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $deadline = [DateTime]::UtcNow.AddMilliseconds(300)
                while ([DateTime]::UtcNow -lt $deadline) {
                    $found = & $Condition
                    if ($found) { return $found }
                    Start-Sleep -Milliseconds 20
                }
                throw "Timed out waiting for $Description."
            }
            # The filter changes the count, and the app says what the case says that it says. Whether the status line was
            # marked as changed is noted at each call, because the mark has to come before the filter is cleared.
            function Set-UiValue([string] $Id, [string] $Value, [string] $Description) {
                [void] $script:calls.Add("$Id=$Value")
                $mark = Get-Variable -Name StatusLineChangedAt -Scope Script -ErrorAction SilentlyContinue
                [void] $script:marks.Add([bool] ($mark -and $mark.Value -is [System.Diagnostics.Stopwatch] -and $mark.Value.IsRunning))
                if ($Value.Length -eq 0) { $script:shown = 'Snapshot 2 of 2'; return }
                if ($script:changes) { $script:shown = 'Snapshot 0 of 2' }
                foreach ($text in $script:said) { Hear 'Count' $text }
            }
            function Try-Case([string] $Name, [bool] $Changes, [string[]] $Said) {
                $script:liveRegionListener = [pscustomobject]@{ Events = [System.Collections.ArrayList]::new() }
                $script:liveRegionListener | Add-Member -MemberType ScriptProperty -Name Count -Value { $this.Events.Count }
                $script:liveRegionListener | Add-Member -MemberType ScriptMethod -Name Since -Value {
                    param([int] $index)
                    @($this.Events | Select-Object -Skip $index)
                }
                $script:shown = 'Snapshot 2 of 2'
                $script:calls = [System.Collections.ArrayList]::new()
                $script:marks = [System.Collections.ArrayList]::new()
                $script:StatusLineChangedAt = $null
                $script:changes = $Changes
                $script:said = $Said
                try {
                    Assert-FilterCountAnnouncedOnce 'Search' 'no-such' 'Count' 'case' *> $null
                    "$Name=passed;$($script:calls -join ',');marked=$($script:marks -join ',')"
                }
                catch { "$Name=failed: $($_.Exception.Message);$($script:calls -join ',');marked=$($script:marks -join ',')" }
            }

            Try-Case 'once' $true @('Snapshot 0 of 2')
            Try-Case 'never' $true @()
            Try-Case 'twice' $true @('Snapshot 0 of 2', 'Snapshot 0 of 2')
            Try-Case 'other-text' $true @('Snapshot 2 of 2')
            Try-Case 'unchanged' $false @('Snapshot 2 of 2')
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        // The filter is typed before the mark and cleared after it.
        Assert.Equal("passed;Search=no-such,Search=;marked=False,True", results["once"]);
        // A check that fails marks nothing: the filter was never cleared by it.
        Assert.EndsWith(";marked=False", results["never"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["never"], StringComparison.Ordinal);
        Assert.Contains("2 times instead of once", results["twice"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["other-text"], StringComparison.Ordinal);
        Assert.Contains("Timed out waiting for", results["unchanged"], StringComparison.Ordinal);
    }

    // The result has to be open when the filter is typed, so each journey types it after the recovery that leaves the
    // result open, with a listener that is started after that recovery.
    [Fact]
    public void TheFilterCountIsCheckedWhileTheResultIsOpenInTheNetworksAndVolumesJourneys()
    {
        var harness = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");

        var session = FunctionBody(harness, "function Assert-OwnedSessionJourney {");
        var recovered = session.IndexOf("Assert-FailedRefreshRecovery 'NetworksOutcome'", StringComparison.Ordinal);
        var checkedFilter = session.IndexOf(
            "Assert-FilterCountAnnouncedOnce 'NetworksSearch' 'no-such-network' 'NetworksStatus'", recovered,
            StringComparison.Ordinal);
        Assert.True(recovered > 0 && checkedFilter > recovered);
        Assert.True(session.LastIndexOf("Start-LiveRegionListener", checkedFilter, StringComparison.Ordinal) > recovered);

        var volumes = FunctionBody(harness, "function Assert-VolumesJourney {");
        var refreshed = volumes.IndexOf(
            "Assert-VolumesResultSpeaksAlone 'the Volumes lines after the result refreshed the list'",
            StringComparison.Ordinal);
        var volumesFilter = volumes.IndexOf(
            "Assert-FilterCountAnnouncedOnce 'VolumesSearch' 'no-such-volume' 'VolumesInventoryCount'", refreshed,
            StringComparison.Ordinal);
        Assert.True(refreshed > 0 && volumesFilter > refreshed);
        Assert.True(volumes.LastIndexOf("Start-LiveRegionListener", volumesFilter, StringComparison.Ordinal) > 0);
        Assert.True(volumesFilter < volumes.IndexOf("Stop-LiveRegionListener", volumesFilter, StringComparison.Ordinal));
    }

    // Without -Final a check passes when the right text is followed by another one, such as "Loading" after "Ready", and
    // the person is left with the wrong one. Every call of the check passes it, so removing it from one is caught.
    [Fact]
    public void EveryCheckThatATextWasAnnouncedOnceRequiresItToBeTheLastThingTheLineSaid()
    {
        var harness = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n").Replace("`\n", " ");
        var calls = Regex.Matches(harness, @"(?<!function )\bAssert-LiveRegionAnnouncedOnce\b(?<rest>[^\n]*)")
            .Select(match => match.Groups["rest"].Value)
            .ToArray();

        Assert.True(calls.Length >= 5, $"Only {calls.Length} calls of the check were found.");
        Assert.All(calls, call => Assert.Matches(@"\s-Final\b", call));
    }

    // A listener that never heard anything proves nothing about the silence that it recorded, and one that is left
    // running lets the next journey's checks count this journey's events. Each start is in a try, its stop is in the
    // finally, and the announcement that proves it alive is checked between them.
    [Theory]
    [InlineData("function Assert-VolumesJourney {", "Assert-VolumesSnapshotAnnouncedOnce")]
    [InlineData("function Assert-OwnedSessionJourney {", "Assert-OwnedNetworkEndpoints|Assert-FilterCountAnnouncedOnce")]
    [InlineData("function Assert-OwnedNetworkEndpoints(", "Assert-LiveRegionAnnouncedOnce 'NetworksCopyStatus'")]
    [InlineData("function Assert-DialogGeometryJourney {", "Assert-ImageDetailsStatusAnnounced")]
    [InlineData("function Assert-SandboxDestinationsJourney {", "Assert-LiveRegionAnnouncedOnce 'SettingsSandboxDestinationInputError'")]
    public void EveryLiveRegionListenerIsProvenAliveAndStoppedInAFinally(string signature, string proof)
    {
        var harness = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        var body = FunctionBody(harness, signature);

        var starts = Regex.Matches(body, @"Start-LiveRegionListener\b");
        var guarded = Regex.Matches(body, @"Start-LiveRegionListener\n\s*try \{");
        Assert.NotEmpty(starts);
        Assert.Equal(starts.Count, guarded.Count);
        foreach (Match start in guarded)
        {
            var stopped = Regex.Match(body[start.Index..], @"\}\n\s*finally \{\n\s*Stop-LiveRegionListener\n\s*\}");
            Assert.True(stopped.Success, $"{signature}: a listener is not stopped in a finally.");
            var block = body.Substring(start.Index, stopped.Index);
            Assert.True(
                proof.Split('|').Any(candidate => block.Contains(candidate, StringComparison.Ordinal)),
                $"{signature}: no check in a listener's block proves that it hears.");
        }
    }

    [Fact]
    public void EveryWaitInTheLiveRegionPartHasADeadline()
    {
        var name = Assert.Single(HarnessSource.IncludedParts(HarnessSource.OutputEntry),
            part => part.Contains("LiveRegions", StringComparison.Ordinal));
        var part = HarnessSource.StripComments(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", name)));
        var loops = System.Text.RegularExpressions.Regex.Matches(part, @"(?m)^\s*(?:while|do|for|foreach)\b.*$")
            .Select(match => match.Value.Trim())
            .Where(line => !line.StartsWith("foreach", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(loops);
        Assert.All(loops, loop => Assert.Contains("[DateTime]::UtcNow -lt $", loop, StringComparison.Ordinal));
    }

    // The tests of this part look at the harness without its comments. What the stripper blanks has to be what PowerShell
    // itself reads as comments, in the whole harness: all of it, and nothing else.
    [Fact]
    public async Task TheCommentStripperBlanksExactlyWhatPowerShellReadsAsComments()
    {
        var raw = HarnessSource.ReadOutput();
        var code = HarnessSource.StripComments(raw);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Get-ImagesSplit"],
            """
            foreach ($token in $tokens) {
                if ($token.Kind -eq [System.Management.Automation.Language.TokenKind]::Comment) {
                    '{0},{1}' -f $token.Extent.StartOffset, $token.Extent.EndOffset
                }
            }
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var isComment = new bool[raw.Length];
        var comments = 0;
        foreach (var line in run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var range = line.Split(',');
            for (var index = int.Parse(range[0], System.Globalization.CultureInfo.InvariantCulture);
                 index < int.Parse(range[1], System.Globalization.CultureInfo.InvariantCulture); index++)
                isComment[index] = true;
            comments++;
        }
        Assert.True(comments > 100, $"PowerShell found only {comments} comments in the harness.");
        Assert.Equal(raw.Length, code.Length);
        for (var index = 0; index < raw.Length; index++)
        {
            var expected = raw[index] is '\r' or '\n' || !isComment[index] ? raw[index] : ' ';
            if (code[index] != expected)
                Assert.Fail($"Line {raw.AsSpan(0, index).Count('\n') + 1}: '{raw[index]}' became '{code[index]}', " +
                    $"which is {(isComment[index] ? "part of a comment that was not blanked" : "code that was blanked")}.");
        }
    }

    [Fact]
    public void LiveRegionChecksRunInTheJourneysThatTheIssueNames()
    {
        var harness = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");

        var session = FunctionBody(harness, "function Assert-OwnedSessionJourney {");
        var reopened = session.IndexOf("Assert-NetworksReopenedSilently $endpointTheme", StringComparison.Ordinal);
        Assert.True(reopened > session.LastIndexOf("Start-LiveRegionListener", reopened, StringComparison.Ordinal) &&
            session.LastIndexOf("Start-LiveRegionListener", reopened, StringComparison.Ordinal) >
            session.LastIndexOf("'NavigateContainers'", reopened, StringComparison.Ordinal));
        Assert.True(reopened < session.IndexOf("Assert-OwnedNetworkEndpoints", reopened, StringComparison.Ordinal));

        var endpoints = FunctionBody(harness, "function Assert-OwnedNetworkEndpoints(");
        var copy = endpoints.LastIndexOf("Send-Chord ([uint16[]] @()) ([uint16] 0x0D)", StringComparison.Ordinal);
        Assert.True(endpoints.LastIndexOf("Start-LiveRegionListener", StringComparison.Ordinal) is var started &&
            started > endpoints.LastIndexOf("$resolvableCopy.SetFocus()", StringComparison.Ordinal) && started < copy);
        var heard = endpoints.IndexOf("Assert-LiveRegionAnnouncedOnce 'NetworksCopyStatus'", copy, StringComparison.Ordinal);
        Assert.True(heard > copy);
        Assert.True(endpoints.IndexOf("Stop-LiveRegionListener", heard, StringComparison.Ordinal) > heard);

        var volumes = FunctionBody(harness, "function Assert-VolumesJourney {");
        var volumesStarted = volumes.LastIndexOf("Start-LiveRegionListener", StringComparison.Ordinal);
        var firstRead = volumes.IndexOf("Invoke-Button 'VolumesReadInventory'", volumesStarted, StringComparison.Ordinal);
        var proof = volumes.IndexOf("Assert-VolumesSnapshotAnnouncedOnce", firstRead, StringComparison.Ordinal);
        var confirm = volumes.IndexOf("Invoke-Button 'PrimaryButton'", proof, StringComparison.Ordinal);
        var recovered = volumes.IndexOf("Assert-FailedRefreshRecovery 'VolumesOutcome'", confirm, StringComparison.Ordinal);
        var beforeRefresh = volumes.IndexOf("-BeforeRefresh", recovered, StringComparison.Ordinal);
        var silentBefore = volumes.IndexOf("Assert-VolumesResultSpeaksAlone", beforeRefresh, StringComparison.Ordinal);
        var silentAfter = volumes.IndexOf("Assert-VolumesResultSpeaksAlone", silentBefore + 1, StringComparison.Ordinal);
        Assert.True(volumesStarted > 0 && firstRead > volumesStarted && proof > firstRead && confirm > proof &&
            recovered > confirm && beforeRefresh > recovered && silentBefore > beforeRefresh && silentAfter > silentBefore,
            "The Volumes listener must hear the first read, then watch the failed refresh and the refresh from the result.");

        var geometry = FunctionBody(harness, "function Assert-DialogGeometryJourney {");
        var details = geometry.IndexOf("Invoke-Button 'ImageDetailsAction_' -Prefix -Popup", StringComparison.Ordinal);
        var announced = geometry.IndexOf("Assert-ImageDetailsStatusAnnounced $theme", StringComparison.Ordinal);
        var otherTab = geometry.IndexOf("Select-DialogTab 'ImageDetailsConfigurationTab'", StringComparison.Ordinal);
        Assert.True(geometry.LastIndexOf("Start-LiveRegionListener", details, StringComparison.Ordinal) > 0);
        Assert.True(details < announced && announced < otherTab);
        Assert.True(geometry.IndexOf("Assert-LiveRegionSilent", otherTab, StringComparison.Ordinal) > otherTab);

        var destinations = FunctionBody(harness, "function Assert-SandboxDestinationsJourney {");
        var rejected = destinations.LastIndexOf(
            "Assert-SandboxDestinationRejected 'https://pypi.org/simple'", StringComparison.Ordinal);
        Assert.True(destinations.LastIndexOf("Start-LiveRegionListener", rejected, StringComparison.Ordinal) > 0);
        Assert.True(destinations.IndexOf(
            "Assert-LiveRegionAnnouncedOnce 'SettingsSandboxDestinationInputError'", rejected,
            StringComparison.Ordinal) > rejected);
    }
}
