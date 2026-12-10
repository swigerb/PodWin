using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AboutLayoutTests
{
    [Theory]
    [InlineData(959.9, 1.0, false)]
    [InlineData(960, 1.0, true)]
    [InlineData(1200, 1.49, true)]
    [InlineData(1200, 1.5, false)]
    [InlineData(1200, 2.0, false)]
    [InlineData(double.NaN, 1.0, false)]
    [InlineData(0, 1.0, false)]
    [InlineData(-1, 1.0, false)]
    public void LinkGroupsUseThreeColumnsAtThreshold(
        double width,
        double textScale,
        bool expected)
    {
        Assert.Equal(expected, AboutLinkGroupLayout.UseThreeColumns(width, textScale));
    }

    [Fact]
    public void ExpansionBoundsUseFullVisibleAreaWhenItFits()
    {
        var attribution = new AboutExpansionBounds(10, 90, 210, 98);
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var lowest = new AboutExpansionBounds(200, 180, 300, 200);
        var store = new AboutExpansionBounds(400, 140, 500, 160);

        var result = AboutExpansionBounds.Resolve(
            attribution, setup, lowest, store, 110);

        Assert.Equal(new AboutExpansionBounds(10, 90, 300, 200), result);
    }

    [Fact]
    public void ExpansionBoundsUseStoreLinkWhenFullVisibleAreaIsTooTall()
    {
        var attribution = new AboutExpansionBounds(10, 0, 210, 20);
        var setup = new AboutExpansionBounds(10, 40, 110, 92);
        var store = new AboutExpansionBounds(10, 284, 410, 336);
        var lowest = new AboutExpansionBounds(10, 508, 410, 560);

        var result = AboutExpansionBounds.Resolve(
            attribution, setup, lowest, store, 405);

        Assert.Equal(new AboutExpansionBounds(10, 0, 410, 336), result);
    }

    [Fact]
    public void ExpansionBoundsKeepAttributionVisibleForNarrowMeasuredGeometry()
    {
        var attribution = new AboutExpansionBounds(10, 475, 360, 495);
        var setup = new AboutExpansionBounds(10, 523, 410, 539);
        var store = new AboutExpansionBounds(10, 740, 410, 792);
        var lowest = new AboutExpansionBounds(10, 940, 410, 992);

        var result = AboutExpansionBounds.Resolve(
            attribution, setup, lowest, store, 413);

        Assert.Equal(new AboutExpansionBounds(10, 475, 410, 792), result);
        Assert.True(result.Top <= attribution.Top);
        Assert.True(result.Bottom >= attribution.Bottom);
        Assert.True(result.Top <= setup.Top);
        Assert.True(result.Bottom >= setup.Bottom);
    }

    [Fact]
    public void ExpansionBoundsFallBackToSetupWhenAttributionCannotFit()
    {
        var attribution = new AboutExpansionBounds(10, 0, 210, 20);
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var store = new AboutExpansionBounds(200, 180, 300, 220);
        var lowest = new AboutExpansionBounds(400, 240, 500, 260);

        Assert.Equal(
            setup,
            AboutExpansionBounds.Resolve(
                attribution, setup, lowest, store, 100));
    }

    [Fact]
    public void ExpansionBoundsUseAttributionThroughSetupWhenNoStoreLinkIsVisible()
    {
        var attribution = new AboutExpansionBounds(10, 80, 210, 95);
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var lowest = new AboutExpansionBounds(200, 180, 300, 260);

        Assert.Equal(
            new AboutExpansionBounds(10, 80, 210, 120),
            AboutExpansionBounds.Resolve(
                attribution, setup, lowest, null, 100));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ExpansionBoundsUseSetupForBadViewport(double viewportHeight)
    {
        var attribution = new AboutExpansionBounds(10, 0, 210, 10);
        var setup = new AboutExpansionBounds(10, 0, 110, 20);
        var store = new AboutExpansionBounds(10, 20, 210, 40);
        var lowest = new AboutExpansionBounds(10, 40, 310, 60);

        Assert.Equal(
            setup,
            AboutExpansionBounds.Resolve(
                attribution, setup, lowest, store, viewportHeight));
    }
}
