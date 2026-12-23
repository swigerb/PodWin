using System.Text.Json;

namespace PodWin.Core.Tests;

// The About attribution is looked for after the setup link, on the clock that began when About opened. A hosted runner
// took 1,007 ms of the 1,000 that the step had, while the same step took 635 ms in the run before. It has the 2,000 ms
// that the step with Release notes open has, and says what it measured next to that limit.
public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task TheAboutAttributionStepHasTwoSecondsAndSaysWhatItMeasuredNextToThatLimit()
    {
        var resources = RepoFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw").Replace("'", "''", StringComparison.Ordinal);
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-AboutPublisherAttributionVisible"],
            $$"""
            Add-Type -AssemblyName WindowsBase
            $script:log = [System.Collections.Generic.List[string]]::new()
            $script:bounds = @()
            $script:textScale = 1.0
            function Write-Host { $script:log.Add(($args -join ' ')) }
            function Join-Path { '{{resources}}' }
            function Get-NativeScale { [pscustomobject]@{ Text = $script:textScale } }
            $xml = [xml](Get-Content -LiteralPath '{{resources}}' -Raw)
            $script:attributionText = $xml.SelectSingleNode("/root/data[@name='AboutPublisherAttribution.Text']/value").InnerText
            function New-Attribution {
                [pscustomobject]@{ Current = [pscustomobject]@{
                    Name = $script:attributionText; AutomationId = 'AboutPublisherAttribution'; IsOffscreen = $false
                    BoundingRectangle = [System.Windows.Rect]::new(10, 10, 100, 20) } }
            }
            function Wait-ForAboutRevealElement([string] $Id, $ExpandedObserved, [string] $Description, [int] $MaximumMilliseconds = 1000) {
                $script:bounds += $MaximumMilliseconds
                Start-Sleep -Milliseconds 40
                New-Attribution
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) { New-Attribution }
            function Get-ViewportChain($Element) { [pscustomobject]@{ Rect = [System.Windows.Rect]::new(0, 0, 500, 500) } }
            function Assert-VisibleBounds($Element, $ViewportRect, [string] $Description) { }

            $stopwatch = [Diagnostics.Stopwatch]::StartNew()
            Assert-AboutPublisherAttributionVisible $stopwatch
            $default = @($script:log)
            $script:log.Clear()
            Assert-AboutPublisherAttributionVisible $stopwatch 3000
            $given = @($script:log)
            $script:log.Clear()
            $script:textScale = 2.0
            Assert-AboutPublisherAttributionVisible $stopwatch
            [pscustomobject]@{ Bounds = @($script:bounds); Default = $default; Given = $given; Large = @($script:log) } |
                ConvertTo-Json -Compress -Depth 4
            """);

        Assert.True(run.ExitCode == 0, $"The About attribution step failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var result = document.RootElement;

        // Without a limit of its own the step waits as long as the step with Release notes open, and it can be given another.
        Assert.Equal([2000, 3000], result.GetProperty("Bounds").EnumerateArray().Select(bound => bound.GetInt32()));
        // The measured time stands next to the limit that it was measured against.
        Assert.Matches(
            @"^PASS: AboutPublisherAttribution is visible within the Settings viewport: '.+' \(measured \d+ ms after Expanded observed; limit 2000 ms\)\.$",
            Assert.Single(result.GetProperty("Default").EnumerateArray()).GetString()!);
        Assert.EndsWith(
            "ms after Expanded observed; limit 3000 ms).",
            Assert.Single(result.GetProperty("Given").EnumerateArray()).GetString()!, StringComparison.Ordinal);
        // At larger text it is scrolled to and has no time limit, which the line says instead of a limit that wasn't used.
        Assert.EndsWith(
            "ms after Expanded observed; scrolled to, no time limit).",
            Assert.Single(result.GetProperty("Large").EnumerateArray()).GetString()!, StringComparison.Ordinal);
    }

    // The setup link keeps its own limits: the first look at About has one second, and the step with Release notes open
    // has two. Only the attribution that comes after the link on the same clock needed more.
    [Fact]
    public void OnlyTheAttributionThatFollowsTheSetupLinkOnTheSameClockGotMoreTime()
    {
        var source = HarnessSource.ReadOutputCode().ReplaceLineEndings("\n");
        Assert.Contains("[int] $MaximumMilliseconds = 1000", FunctionBody(source, "function Wait-ForAboutRevealElement("), StringComparison.Ordinal);
        Assert.Contains("[int] $MaximumMilliseconds = 1000", FunctionBody(source, "function Assert-AboutSetupVisibleWithoutScroll("), StringComparison.Ordinal);
        Assert.Contains("[int] $MaximumMilliseconds = 2000", FunctionBody(source, "function Assert-AboutPublisherAttributionVisible("), StringComparison.Ordinal);
        Assert.Contains(
            "Assert-AboutSetupVisibleWithoutScroll 'S4 Release notes open' $expandedObserved 2000",
            FunctionBody(source, "function Assert-AboutSetupVisibleWithReleaseNotesOpen {"), StringComparison.Ordinal);
    }
}
