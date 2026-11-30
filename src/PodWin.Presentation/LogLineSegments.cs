namespace PodWin.Presentation;

public enum LogLineSegmentKind
{
    StandardOutput,
    StandardError,
    Text,
    Match
}

public sealed record LogLineSegment(LogLineSegmentKind Kind, string Text);

public static class LogLineSegments
{
    public static IReadOnlyList<LogLineSegment> Create(
        PresentedLogLine line,
        string stdoutLabel,
        string stderrLabel)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(stdoutLabel);
        ArgumentNullException.ThrowIfNull(stderrLabel);

        var segments = new List<LogLineSegment>(line.Matches.Count * 2 + 2);
        var streamKind = line.Line.Stream == PodWin.Core.LogOutput.StandardOutput
            ? LogLineSegmentKind.StandardOutput
            : LogLineSegmentKind.StandardError;
        segments.Add(new(streamKind, $"[{(streamKind == LogLineSegmentKind.StandardOutput
            ? stdoutLabel : stderrLabel)}] "));

        if (line.Matches.Count == 0)
        {
            AddText(segments, line.Line.Text);
            return segments;
        }

        var ranges = line.Matches
            .OrderBy(match => match.Start)
            .ThenBy(match => match.Length)
            .ToArray();
        var position = 0;
        var rangeIndex = 0;
        while (rangeIndex < ranges.Length)
        {
            var start = ranges[rangeIndex].Start;
            var end = start + ranges[rangeIndex].Length;
            if (start < 0 || ranges[rangeIndex].Length <= 0 || end > line.Line.Text.Length || end < start)
                throw new ArgumentOutOfRangeException(nameof(line), "Log match is outside the line text.");

            rangeIndex++;
            while (rangeIndex < ranges.Length && ranges[rangeIndex].Start <= end)
            {
                var next = ranges[rangeIndex];
                var nextEnd = next.Start + next.Length;
                if (next.Start < 0 || next.Length <= 0 || nextEnd > line.Line.Text.Length || nextEnd < next.Start)
                    throw new ArgumentOutOfRangeException(nameof(line), "Log match is outside the line text.");
                end = Math.Max(end, nextEnd);
                rangeIndex++;
            }

            if (start > position)
                segments.Add(new(LogLineSegmentKind.Text, line.Line.Text[position..start]));
            segments.Add(new(LogLineSegmentKind.Match, line.Line.Text[start..end]));
            position = end;
        }

        if (position < line.Line.Text.Length)
            segments.Add(new(LogLineSegmentKind.Text, line.Line.Text[position..]));
        return segments;
    }

    private static void AddText(List<LogLineSegment> segments, string text)
    {
        if (text.Length > 0)
            segments.Add(new(LogLineSegmentKind.Text, text));
    }
}
