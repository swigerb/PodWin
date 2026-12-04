using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerInspectorLayoutTests
{
    [Theory]
    [InlineData(0.75, 20)]
    [InlineData(1, 20)]
    [InlineData(1.5, 96)]
    [InlineData(2, 96)]
    public void NarrowInspectorMinimumHeightProtectsLargeText(
        double textScaleFactor,
        double expectedMinimumHeight)
    {
        Assert.Equal(
            expectedMinimumHeight,
            ContainerInspectorLayout.MinimumNarrowViewportHeight(textScaleFactor));
    }

    [Theory]
    [InlineData(200, -20, 2, 96)]
    [InlineData(200, 40, 2, 96)]
    [InlineData(500, 80, 2, 96)]
    [InlineData(500, 250, 2, 200)]
    [InlineData(200, -20, 1, 20)]
    public void NarrowInspectorViewportUsesTheUsableLargeTextFloor(
        double hostHeight,
        double availableHeight,
        double textScaleFactor,
        double expected)
    {
        Assert.Equal(
            expected,
            ContainerInspectorLayout.NarrowViewportHeight(
                hostHeight,
                availableHeight,
                textScaleFactor));
    }
}
