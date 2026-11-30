using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class LogLineSegmentsTests
{
    [Theory]
    [InlineData(LogOutput.StandardOutput, LogLineSegmentKind.StandardOutput, "[stdout] ")]
    [InlineData(LogOutput.StandardError, LogLineSegmentKind.StandardError, "[stderr] ")]
    public void PrefixCarriesTheStreamKind(
        LogOutput stream,
        LogLineSegmentKind expectedKind,
        string expectedText)
    {
        var line = Presented(stream, "ready", []);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new LogLineSegment(expectedKind, expectedText),
                new(LogLineSegmentKind.Text, "ready")
            ],
            segments);
    }

    [Fact]
    public void MatchesAtTheStartMiddleAndEndKeepEveryCharacter()
    {
        var line = Presented(
            LogOutput.StandardOutput,
            "match middle match",
            [new(0, 5), new(6, 6), new(13, 5)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new LogLineSegment(LogLineSegmentKind.StandardOutput, "[stdout] "),
                new(LogLineSegmentKind.Match, "match"),
                new(LogLineSegmentKind.Text, " "),
                new(LogLineSegmentKind.Match, "middle"),
                new(LogLineSegmentKind.Text, " "),
                new(LogLineSegmentKind.Match, "match"),
            ],
            segments);
    }

    [Fact]
    public void OverlappingMatchesFormOneContinuousHighlight()
    {
        var line = Presented(
            LogOutput.StandardError,
            "AaAa tail",
            [new(0, 2), new(1, 2), new(2, 2)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new LogLineSegment(LogLineSegmentKind.StandardError, "[stderr] "),
                new(LogLineSegmentKind.Match, "AaAa"),
                new(LogLineSegmentKind.Text, " tail")
            ],
            segments);
    }

    [Fact]
    public void MatchRangesMustStayWithinTheLine()
    {
        var line = Presented(LogOutput.StandardOutput, "short", [new(4, 2)]);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => LogLineSegments.Create(line, "stdout", "stderr"));
    }

    private static PresentedLogLine Presented(
        LogOutput stream,
        string text,
        IReadOnlyList<LogMatch> matches) =>
        new(new LogLine(1, stream, text, false), matches);
}
