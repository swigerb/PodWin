namespace PodWin.Core.Tests;

public sealed class ContainerLogsExportLayoutTests
{
    [Theory]
    [InlineData(1052, 1.0, true)]
    [InlineData(1052, 2.0, false)]
    [InlineData(679, 1.0, false)]
    [InlineData(680, 1.0, true)]
    [InlineData(-1, 1.0, false)]
    [InlineData(1000, double.NaN, true)]
    public void UseWideActionsFollowsWidthAndTextScale(
        double width,
        double scale,
        bool expected)
    {
        Assert.Equal(expected, PodWin.Presentation.ContainerLogsExportLayout.UseWideActions(
            width,
            scale,
            680));
    }
}
