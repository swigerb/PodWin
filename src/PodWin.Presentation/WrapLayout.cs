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
