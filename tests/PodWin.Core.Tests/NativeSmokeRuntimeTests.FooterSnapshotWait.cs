using System.Text.Json;

namespace PodWin.Core.Tests;

// The footer of the window says the list of the session that was connected a moment ago only once that list has been read, so
// a read of the footer right after the connection can still see the last snapshot (the hosted run of 27e5c478, -OwnedSession at
// 200% text in High Contrast: "FooterSnapshotFailed; Scenario=Owned", while the screenshot of the failure shows the right text).
// The check waits for the text like any other, and a text that never comes is still the failure that it was.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheFooterSnapshotIsWaitedForAndAStaleTextIsNoFailureUntilTheTimeIsUp()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-FooterSnapshotText"],
            """
            $script:log = [System.Collections.Generic.List[string]]::new()
            [System.Threading.Thread]::CurrentThread.CurrentCulture = [System.Globalization.CultureInfo]::InvariantCulture
            $TimeoutSeconds = 1
            $dot = [string][char]0x00B7
            function Start-Sleep { param([int] $Milliseconds) }
            function Write-Host { $script:log.Add(($args -join ' ')) }
            function Get-UiDiagnosticValue([scriptblock] $Read, [string] $Placeholder = '<unavailable>') {
                $value = & $Read
                if ($null -ne $value -and -not [string]::IsNullOrWhiteSpace([string] $value)) { [string] $value } else { $Placeholder }
            }
            function By-Id([string] $Id) {
                if ($Id -cne 'SnapshotText') { throw "Unexpected id $Id." }
                $script:reads++
                if ($script:texts.Count -eq 0) { return $null }
                $text = if ($script:reads -le $script:texts.Count) { $script:texts[$script:reads - 1] } else { $script:texts[-1] }
                [pscustomobject]@{ Current = [pscustomobject]@{ Name = $text } }
            }
            function Try-Footer([string[]] $Texts) {
                $script:texts = $Texts
                $script:reads = 0
                $script:log.Clear()
                $failure = ''
                try { Assert-FooterSnapshotText 'Owned' } catch { $failure = $_.Exception.Message }
                [pscustomobject]@{ Reads = $script:reads; Failure = $failure; Passed = @($script:log | Where-Object { $_.StartsWith('PASS: footer snapshot; Scenario=Owned') }).Count }
            }
            $stale = "1 container $dot 1 image $dot Read 12/24/2026 2:41 AM"
            $owned = "8 containers $dot 0 images $dot Read 12/24/2026 2:42 AM"
            [pscustomobject]@{
                Settled = Try-Footer @($owned)
                StaleFirst = Try-Footer @($stale, $stale, $owned)
                NeverSettles = Try-Footer @($stale)
                Missing = Try-Footer @()
            } | ConvertTo-Json -Compress
            """);

        Assert.True(run.ExitCode == 0, $"The footer run failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;
        int Reads(string name) => result.GetProperty(name).GetProperty("Reads").GetInt32();
        string Failure(string name) => result.GetProperty(name).GetProperty("Failure").GetString()!;
        int Passed(string name) => result.GetProperty(name).GetProperty("Passed").GetInt32();

        // The text that is there at once is read once, as before.
        Assert.Equal("", Failure("Settled"));
        Assert.Equal(1, Reads("Settled"));
        Assert.Equal(1, Passed("Settled"));

        // A text of the last snapshot is read again until the footer has the one that is expected.
        Assert.Equal("", Failure("StaleFirst"));
        Assert.Equal(3, Reads("StaleFirst"));
        Assert.Equal(1, Passed("StaleFirst"));

        // A footer that never says it, or that is not there, fails as it did, after the time that the run allows.
        Assert.Equal("FooterSnapshotFailed; Scenario=Owned", Failure("NeverSettles"));
        Assert.True(Reads("NeverSettles") > 1, "the check reads again before it gives up");
        Assert.Equal(0, Passed("NeverSettles"));
        Assert.Equal("FooterSnapshotFailed; Scenario=Owned", Failure("Missing"));
        Assert.Equal(0, Passed("Missing"));
    }
}
