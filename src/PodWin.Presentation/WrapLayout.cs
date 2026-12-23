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
}
