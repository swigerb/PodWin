using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class TitleBarLayoutTests
{
    [Theory]
    [InlineData(18, 207, 1.0, false, 18, 207)]
    [InlineData(18, 207, 1.5, false, 12, 138)]
    [InlineData(18, 207, 2.0, false, 9, 103.5)]
    [InlineData(18, 207, 1.0, true, 207, 18)]
    [InlineData(18, 207, 1.5, true, 138, 12)]
    [InlineData(18, 207, 2.0, true, 103.5, 9)]
    public void CorrectedInsetsUseDipScaleAndMirrorForRightToLeft(
        double leftPixels,
        double rightPixels,
        double scale,
        bool rightToLeft,
        double expectedLeft,
        double expectedRight)
    {
        var actual = TitleBarLayout.CorrectedInsets(leftPixels, rightPixels, scale, rightToLeft);

        Assert.Equal(expectedLeft, actual.Left, 6);
        Assert.Equal(expectedRight, actual.Right, 6);
    }

    [Theory]
    [InlineData(899.9, false)]
    [InlineData(1139.9, false)]
    [InlineData(1140, true)]
    [InlineData(3840, true)]
    public void SearchLabelUsesTheElevenFortyDipResponsiveThreshold(double widthDip, bool expected) =>
        Assert.Equal(expected, TitleBarLayout.ShowsSearchLabel(widthDip));

    [Theory]
    [InlineData(603, 240, 1184, false, 603)]
    [InlineData(988, 180, 1184, false, 988)]
    [InlineData(603, 240, 1184, true, 341)]
    [InlineData(988, 180, 1184, true, 16)]
    public void PassthroughRegionLeftMirrorsForRightToLeft(
        int left,
        int width,
        int contentWidth,
        bool rightToLeft,
        int expected) =>
        Assert.Equal(expected, TitleBarLayout.MirrorRegionLeft(
            left,
            width,
            contentWidth,
            rightToLeft));

    [Fact]
    public void SearchWidthsMatchTheSharedDesignTokens()
    {
        Assert.Equal(240, TitleBarLayout.SearchExpandedMinimumWidth);
        Assert.Equal(360, TitleBarLayout.SearchExpandedMaximumWidth);
        Assert.Equal(40, TitleBarLayout.SearchCompactWidth);
    }
}
