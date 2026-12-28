namespace PodWin.Core.Tests;

// The calculation itself is checked by tools\Test-PerformanceMeasurement.ps1, which CI runs on x64.
public sealed class PerformanceMeasurementContractTests
{
    [Fact]
    public void AReleaseMeasuresBothArchitecturesAndKeepsTheResultsWithoutHoldingBackTheDraft()
    {
        var release = WorkflowText.Load("release.yml");
        var draft = release[release.IndexOf("\n  draft:\n", StringComparison.Ordinal)..];
        Assert.Contains("uses: ./.github/workflows/performance.yml", release, StringComparison.Ordinal);
        Assert.DoesNotContain("performance", draft, StringComparison.Ordinal);

        var workflow = WorkflowText.Load("performance.yml");
        Assert.Contains("  workflow_call:\n", workflow, StringComparison.Ordinal);
        Assert.Contains("architecture: x64\n", workflow, StringComparison.Ordinal);
        Assert.Contains("architecture: arm64\n", workflow, StringComparison.Ordinal);
        Assert.Contains("name: performance-${{ matrix.architecture }}\n", workflow, StringComparison.Ordinal);
        Assert.Contains("if-no-files-found: error\n", workflow, StringComparison.Ordinal);
        Assert.Contains("    continue-on-error: ${{ github.event_name == 'push' }}\n", workflow, StringComparison.Ordinal);
        Assert.Contains(@".\tools\Test-PerformanceMeasurement.ps1", WorkflowText.Load("build-and-test.yml"), StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheSmokeBuildCanTimeItself()
    {
        var project = SourceTree.Read("src/PodWin.App/PodWin.App.csproj");
        Assert.Contains("<Compile Remove=\"NativeSmokeMeasurement.cs\" />", project, StringComparison.Ordinal);
        Assert.Contains("'NativeSmokeMeasurement'", SourceTree.Read("tools/Test-UiSmokePayload.ps1"), StringComparison.Ordinal);

        var window = SourceTree.Read("src/PodWin.App/MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var call = window.IndexOf("NativeSmokeMeasurement.Start(", StringComparison.Ordinal);
        Assert.True(call > 0);
        Assert.True(
            window.LastIndexOf("#if PODWIN_UI_SMOKE", call, StringComparison.Ordinal) >
            window.LastIndexOf("#endif", call, StringComparison.Ordinal),
            "The call must be inside the smoke region.");
    }

    // The name of each time is written by the app and read by the script.
    [Fact]
    public void TheAppAndTheScriptUseTheSameNames()
    {
        var app = SourceTree.Read("src/PodWin.App/NativeSmokeMeasurement.cs");
        var script = SourceTree.Read("tools/PerformanceMeasurement.ps1");
        foreach (var name in new[] { "startMilliseconds", "pageChangeMilliseconds", "refreshMilliseconds" })
        {
            Assert.Contains($"[\"{name}\"]", app, StringComparison.Ordinal);
            Assert.Contains($"{name} = '", script, StringComparison.Ordinal);
        }
        Assert.Contains("\"PODWIN_SMOKE_MEASUREMENT\"", app, StringComparison.Ordinal);
        Assert.Contains("'PODWIN_SMOKE_MEASUREMENT'", SourceTree.Read("tools/Measure-Performance.ps1"), StringComparison.Ordinal);
    }
}
