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
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var lowest = new AboutExpansionBounds(200, 180, 300, 200);
        var store = new AboutExpansionBounds(400, 140, 500, 160);

        var result = AboutExpansionBounds.Resolve(setup, lowest, store, 100);

        Assert.Equal(new AboutExpansionBounds(10, 100, 300, 200), result);
    }

    [Fact]
    public void ExpansionBoundsUseStoreLinkWhenFullVisibleAreaIsTooTall()
    {
        var setup = new AboutExpansionBounds(10, 0, 110, 52);
        var store = new AboutExpansionBounds(10, 284, 410, 336);
        var lowest = new AboutExpansionBounds(10, 508, 410, 560);

        var result = AboutExpansionBounds.Resolve(setup, lowest, store, 405);

        Assert.Equal(new AboutExpansionBounds(10, 0, 410, 336), result);
    }

    [Fact]
    public void ExpansionBoundsFallBackToSetupWhenStoreUnionIsTooTall()
    {
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var store = new AboutExpansionBounds(200, 180, 300, 220);
        var lowest = new AboutExpansionBounds(400, 240, 500, 260);

        Assert.Equal(
            setup,
            AboutExpansionBounds.Resolve(setup, lowest, store, 100));
    }

    [Fact]
    public void ExpansionBoundsSkipStoreTierWhenNoStoreLinkIsVisible()
    {
        var setup = new AboutExpansionBounds(10, 100, 110, 120);
        var lowest = new AboutExpansionBounds(200, 180, 300, 260);

        Assert.Equal(
            setup,
            AboutExpansionBounds.Resolve(setup, lowest, null, 100));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ExpansionBoundsUseSetupForBadViewport(double viewportHeight)
    {
        var setup = new AboutExpansionBounds(10, 0, 110, 20);
        var store = new AboutExpansionBounds(10, 20, 210, 40);
        var lowest = new AboutExpansionBounds(10, 40, 310, 60);

        Assert.Equal(
            setup,
            AboutExpansionBounds.Resolve(setup, lowest, store, viewportHeight));
    }
}
