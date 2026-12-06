namespace PodWin.Presentation;

public readonly record struct CommandPaletteHeaderBounds(double Top, double Bottom);

public readonly record struct CommandPaletteRowBounds(double Top, double Bottom);

public readonly record struct CommandPaletteGroupBounds(
    CommandPaletteHeaderBounds Header,
    bool HasRows,
    CommandPaletteRowBounds? FirstRow);

public static class CommandPaletteViewportPolicy
{
    public static double? FitHeightBeforeOrphanedHeader(
        double viewportHeight,
        IEnumerable<CommandPaletteGroupBounds> groups)
    {
        if (viewportHeight <= 0)
            return null;

        var candidates = groups.ToList();
        var trailingHeader = candidates
            .Where(group => group.HasRows &&
                group.Header.Top < viewportHeight &&
                group.Header.Bottom > 0)
            .OrderBy(group => group.Header.Top)
            .LastOrDefault();
        if (!trailingHeader.HasRows || trailingHeader.Header.Top <= 0)
            return null;

        var firstRowTop = trailingHeader.FirstRow?.Top ?? double.PositiveInfinity;
        if (firstRowTop < viewportHeight)
            return null;

        var hasVisiblePrecedingRow = candidates.Any(group =>
            group.FirstRow is { } row &&
            row.Top < trailingHeader.Header.Top &&
            row.Bottom > 0);
        return hasVisiblePrecedingRow ? trailingHeader.Header.Top : null;
    }
}
