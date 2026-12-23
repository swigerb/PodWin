namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Fact]
    public async Task MeasuringAnOffScreenElementExplainsItselfInsteadOfOverflowing()
    {
        var run = await RunExtractedHarnessFunctionsAsync(
            ["Assert-MeasurableBounds", "Measure-DialogBackground"],
            """
            Add-Type -AssemblyName WindowsBase
            function Initialize-DialogCapture { }
            function Get-NativeScale { [pscustomobject]@{ Rasterization = 1 } }
            $window = [pscustomobject]@{
                Current = [pscustomobject]@{ BoundingRectangle = [System.Windows.Rect]::new(0, 0, 900, 640) }
            }
            Assert-MeasurableBounds ([System.Windows.Rect]::new(10, 10, 5, 5)) 'visible'
            foreach ($measure in
                { Measure-DialogBackground ([System.Windows.Rect]::Empty) 'Light' 'View logs' },
                { Assert-MeasurableBounds ([System.Windows.Rect]::new(0, 0, 0, 20)) 'A zero-width button' }) {
                try { & $measure; [Console]::Out.WriteLine('measured') }
                catch { [Console]::Out.WriteLine($_.Exception.Message) }
            }
            """);

        Assert.True(run.ExitCode == 0, $"Measurable bounds probe failed: {run.Output}\n{run.Error}");
        Assert.Equal(
            [
                "View logs [Light] content is off screen, so there is nothing to measure.",
                "A zero-width button is off screen, so there is nothing to measure."
            ],
            run.Output.Trim().Split('\n', StringSplitOptions.TrimEntries));
        Assert.Contains("MeasurableBoundsFailed; Label=View logs [Light] content; Bounds=Empty", run.Error,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Measure-DialogBackground")]
    [InlineData("Measure-DialogButtonFill")]
    [InlineData("Measure-TitleContrast")]
    [InlineData("Assert-CaptionGlyph")]
    [InlineData("Assert-UserGuideHighContrastForeground")]
    public void EveryPixelMeasurementChecksItsBoundsFirst(string function)
    {
        var body = FunctionBody(File.ReadAllText(HarnessSource.ExpandedOutputPath()), $"function {function}(");
        var check = body.IndexOf("Assert-MeasurableBounds ", StringComparison.Ordinal);
        var cast = body.IndexOf("$left = [int]", StringComparison.Ordinal);

        Assert.True(check >= 0 && check < cast, $"{function} converts bounds to pixels before checking them.");
    }
}
