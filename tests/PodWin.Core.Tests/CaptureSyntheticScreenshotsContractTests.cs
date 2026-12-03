namespace PodWin.Core.Tests;

public sealed class CaptureSyntheticScreenshotsContractTests
{
    private static string Script => SourceTree.Read(@"tools\Capture-SyntheticScreenshots.ps1")
        .ReplaceLineEndings("\n");

    [Fact]
    public void DocumentationModeKeepsItsCaptureDefaults()
    {
        var script = Script;

        Assert.Contains("[int] $WindowWidth = 1280", script);
        Assert.Contains("[int] $WindowHeight = 800", script);
        Assert.Contains("[int] $MaxWidth = 1280", script);
        Assert.Contains("[int] $MaxBytes = 300000", script);
        Assert.Contains("[ValidateRange(50000, 50000000)]", script);
        Assert.Contains("else {\n        Join-Path $PSScriptRoot '..\\docs\\images\\synthetic'", script);
        Assert.Contains(
            "$scale = if ($MaxWidth -gt 0) { [math]::Min(1.0, $MaxWidth / [double]$w) } else { 1.0 }",
            script);
        Assert.Contains("[math]::Round($WindowWidth * $dpi / 96)", script);
        Assert.Contains("[math]::Round($WindowHeight * $dpi / 96)", script);
        Assert.Contains("Save-Shot \"container-logs-", script);
        Assert.Contains("Wait-ForUi { $e = By-Id 'ContainerLogsFollowPrompt'", script);
        Assert.DoesNotContain(
            "Wait-ForUi { $e = By-Id 'ContainerLogsFollow'; if ($e -and -not $e.Current.IsOffscreen)",
            script);
        Assert.Contains("Save-Shot \"session-flyout-", script);
    }

    [Fact]
    public void StoreModeUsesAnArtifactDirectoryAndRejectsUndersizedPngs()
    {
        var script = Script;

        Assert.Contains("[switch] $Store", script);
        Assert.Contains("Join-Path $PSScriptRoot '..\\artifacts\\store-screenshots'", script);
        Assert.Contains("Store screenshot capture cannot write under docs\\images.", script);
        Assert.Contains("if ($Store) {", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('WindowWidth')) { $WindowWidth = 1366 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('WindowHeight')) { $WindowHeight = 768 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('MaxWidth')) { $MaxWidth = 0 }", script);
        Assert.Contains("if (-not $PSBoundParameters.ContainsKey('MaxBytes')) { $MaxBytes = 50000000 }", script);
        Assert.Contains("if ($Store -and ($outWidth -lt 1366 -or $outHeight -lt 768))", script);
        Assert.Contains("Store screenshots must be at least 1366x768", script);
        Assert.True(script.IndexOf("Store screenshots must be at least 1366x768", StringComparison.Ordinal) <
                    script.IndexOf("$out.Save($path", StringComparison.Ordinal),
            "The Store dimensions must be checked before the final PNG is saved.");
    }
}
