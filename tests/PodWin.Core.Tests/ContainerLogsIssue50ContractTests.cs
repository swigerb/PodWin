using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerLogsIssue50ContractTests
{
    [Theory]
    [InlineData(LogOutput.StandardOutput, LogLineSegmentKind.StandardOutput, "[out] ")]
    [InlineData(LogOutput.StandardError, LogLineSegmentKind.StandardError, "[err] ")]
    public void StreamPrefixUsesThePassedLabel(
        LogOutput stream,
        LogLineSegmentKind expectedKind,
        string expectedText)
    {
        var line = Presented(stream, "ready", []);

        var segments = LogLineSegments.Create(line, "out", "err");

        Assert.Equal(
            [
                new LogLineSegment(expectedKind, expectedText),
                new(LogLineSegmentKind.Text, "ready")
            ],
            segments);
    }

    [Fact]
    public void AdjacentRangesMergeIntoOneMatch()
    {
        var line = Presented(
            LogOutput.StandardOutput,
            "Aa needle bb",
            [new(3, 3), new(6, 3)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new(LogLineSegmentKind.StandardOutput, "[stdout] "),
                new(LogLineSegmentKind.Text, "Aa "),
                new(LogLineSegmentKind.Match, "needle"),
                new(LogLineSegmentKind.Text, " bb")
            ],
            segments);
    }

    [Theory]
    [InlineData("xx needle yy", 3, 6, 4, 2)]
    [InlineData("xx needle yy", 3, 4, 5, 4)]
    public void OverlappingRangesMergeToTheirOuterExtent(
        string text,
        int firstStart,
        int firstLength,
        int secondStart,
        int secondLength)
    {
        var line = Presented(
            LogOutput.StandardOutput,
            text,
            [new(firstStart, firstLength), new(secondStart, secondLength)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new(LogLineSegmentKind.StandardOutput, "[stdout] "),
                new(LogLineSegmentKind.Text, "xx "),
                new(LogLineSegmentKind.Match, "needle"),
                new(LogLineSegmentKind.Text, " yy")
            ],
            segments);
    }

    [Theory]
    [InlineData("needle tail", 0, 6, "", " tail")]
    [InlineData("tail needle", 5, 6, "tail ", "")]
    [InlineData("one needle two", 4, 6, "one ", " two")]
    public void MatchAtLineBoundaryOrMiddleKeepsOnlyUnmatchedText(
        string text,
        int start,
        int length,
        string leadingText,
        string trailingText)
    {
        var line = Presented(
            LogOutput.StandardOutput,
            text,
            [new(start, length)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");
        var expected = new List<LogLineSegment>
        {
            new(LogLineSegmentKind.StandardOutput, "[stdout] ")
        };
        if (leadingText.Length > 0)
            expected.Add(new(LogLineSegmentKind.Text, leadingText));
        expected.Add(new(LogLineSegmentKind.Match, "needle"));
        if (trailingText.Length > 0)
            expected.Add(new(LogLineSegmentKind.Text, trailingText));

        Assert.Equal(expected, segments);
    }

    [Fact]
    public void UnsortedAdjacentRangesStillMerge()
    {
        var line = Presented(
            LogOutput.StandardOutput,
            "Aa needle bb",
            [new(6, 3), new(3, 3)]);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new(LogLineSegmentKind.StandardOutput, "[stdout] "),
                new(LogLineSegmentKind.Text, "Aa "),
                new(LogLineSegmentKind.Match, "needle"),
                new(LogLineSegmentKind.Text, " bb")
            ],
            segments);
    }

    [Fact]
    public void NoMatchesProduceOneTextSegmentAfterThePrefix()
    {
        var line = Presented(LogOutput.StandardOutput, "plain output", []);

        var segments = LogLineSegments.Create(line, "stdout", "stderr");

        Assert.Equal(
            [
                new(LogLineSegmentKind.StandardOutput, "[stdout] "),
                new(LogLineSegmentKind.Text, "plain output")
            ],
            segments);
    }

    [Fact]
    public void MatchOutsideTheLineThrows()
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
