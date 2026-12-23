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
                "Assert-LiveRegionSilent", "Assert-LiveRegionNeverSaid"],
            """
            $TimeoutSeconds = 1
            function Assert-Running { }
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
            """);

        Assert.True(run.ExitCode == 0, run.Error);
        var results = run.Output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..]);
        foreach (var name in new[] { "once", "earlier-text", "later-text-allowed", "since", "silent", "silent-since", "never-said" })
            Assert.Equal("passed", results[name]);
        Assert.Contains("2 times instead of once", results["twice"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["never"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["other-line"], StringComparison.Ordinal);
        Assert.Contains("was never announced", results["other-text"], StringComparison.Ordinal);
        Assert.Contains("said something else", results["later-text"], StringComparison.Ordinal);
        Assert.Contains("should have been silent", results["silent-but-heard"], StringComparison.Ordinal);
        Assert.Contains("should never announce", results["never-said-but-said"], StringComparison.Ordinal);
    }

    [Fact]
    public void EveryWaitInTheLiveRegionPartHasADeadline()
    {
        var name = Assert.Single(HarnessSource.IncludedParts(HarnessSource.OutputEntry),
            part => part.Contains("LiveRegions", StringComparison.Ordinal));
        var part = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupDiagnostics", name));
        var loops = System.Text.RegularExpressions.Regex.Matches(part, @"(?m)^\s*(?:while|do|for|foreach)\b.*$")
            .Select(match => match.Value.Trim())
            .Where(line => !line.StartsWith("foreach", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(loops);
        Assert.All(loops, loop => Assert.Contains("[DateTime]::UtcNow -lt $", loop, StringComparison.Ordinal));
    }

    [Fact]
    public void LiveRegionChecksRunInTheJourneysThatTheIssueNames()
    {
        var harness = HarnessSource.ReadOutput().ReplaceLineEndings("\n");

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
        var confirm = volumes.LastIndexOf("Invoke-Button 'PrimaryButton'", StringComparison.Ordinal);
        Assert.True(volumes.LastIndexOf("Start-LiveRegionListener", StringComparison.Ordinal) is var volumesStarted &&
            volumesStarted > 0 && volumesStarted < confirm);
        var recovered = volumes.IndexOf("Assert-FailedRefreshRecovery 'VolumesOutcome'", confirm, StringComparison.Ordinal);
        Assert.True(recovered > confirm);
        Assert.True(volumes.IndexOf("Assert-VolumesStatusAnnouncedOnce", recovered, StringComparison.Ordinal) > recovered);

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
