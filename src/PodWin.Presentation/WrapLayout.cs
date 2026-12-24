namespace PodWin.Presentation;

/// <summary>Decides which line each toolbar item goes on. An item moves down only when it doesn't fit.</summary>
public static class WrapLayout
{
    public static int[] Lines(IReadOnlyList<double> widths, double available, double spacing)
    {
        ArgumentNullException.ThrowIfNull(widths);
        var lines = new int[widths.Count];
        var line = 0;
        var used = 0.0;
        for (var index = 0; index < widths.Count; index++)
        {
            var isFirst = index == 0 || lines[index - 1] != line;
            var end = isFirst ? widths[index] : used + spacing + widths[index];
            if (!isFirst && end > available)
            {
                line++;
                end = widths[index];
            }
            lines[index] = line;
            used = end;
        }
        return lines;
    }

    /// <summary>
    /// Where each item of one line starts. Items follow each other with the spacing between them. The last item of a line
    /// that other items share can ask for the end of the line and then sits against it, so that the button of a header stays
    /// at the end of the header. Alone on its line it starts the line, so that a button that moved down stands under what it
    /// belongs to, and it never overlaps the item before it.
    /// </summary>
    /// <param name="widths">The width of each item of the line, in order.</param>
    /// <param name="available">The width of the row.</param>
    /// <param name="spacing">The space between two items.</param>
    /// <param name="lastAtEnd">Whether the last item of the line asks for the end of the line.</param>
    public static double[] Starts(IReadOnlyList<double> widths, double available, double spacing, bool lastAtEnd)
    {
        ArgumentNullException.ThrowIfNull(widths);
        var starts = new double[widths.Count];
        var left = 0.0;
        for (var index = 0; index < widths.Count; index++)
        {
            starts[index] = left;
            left += widths[index] + spacing;
        }
        if (lastAtEnd && widths.Count > 1 && double.IsFinite(available))
        {
            var last = widths.Count - 1;
            starts[last] = Math.Max(starts[last], available - widths[last]);
        }
        return starts;
    }

    /// <summary>
    /// Where the first line that holds one of the wanted items starts, or null when none of them is shown. Items wrap with
    /// the width, so the line that holds the button of an operation is not always the last one.
    /// </summary>
    /// <param name="lines">The line of each shown item (see <see cref="Lines"/>).</param>
    /// <param name="lineTops">Where each line starts.</param>
    /// <param name="wanted">The indexes, among the shown items, of the items that count.</param>
    public static double? FirstLineTop(IReadOnlyList<int> lines, IReadOnlyList<double> lineTops, IEnumerable<int> wanted)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(lineTops);
        ArgumentNullException.ThrowIfNull(wanted);
        double? top = null;
        foreach (var index in wanted)
        {
            if (index < 0 || index >= lines.Count || lines[index] < 0 || lines[index] >= lineTops.Count)
                continue;
            var candidate = lineTops[lines[index]];
            if (top is not { } best || candidate < best)
                top = candidate;
        }
        return top;
    }
}
