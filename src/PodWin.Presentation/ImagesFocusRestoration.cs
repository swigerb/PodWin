namespace PodWin.Presentation;

public static class ImagesFocusRestoration
{
    public static TTarget SelectTarget<TTarget>(
        ImageListItem original,
        IReadOnlyList<ImageListItem> currentRows,
        Func<ImageListItem, TTarget?> actionsTarget,
        Func<ImageListItem, TTarget?> rowTarget,
        TTarget fallback)
        where TTarget : class
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(currentRows);
        ArgumentNullException.ThrowIfNull(actionsTarget);
        ArgumentNullException.ThrowIfNull(rowTarget);
        ArgumentNullException.ThrowIfNull(fallback);

        var replacement = FindReplacement(original, currentRows);
        return replacement is null
            ? fallback
            : actionsTarget(replacement) ?? rowTarget(replacement) ?? fallback;
    }

    public static ImageListItem? FindReplacement(
        ImageListItem original,
        IReadOnlyList<ImageListItem> currentRows)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(currentRows);

        foreach (var row in currentRows)
            if (ReferenceEquals(row, original))
                return row;

        foreach (var row in currentRows)
            if (string.Equals(row.RowAutomationId, original.RowAutomationId, StringComparison.Ordinal))
                return row;

        foreach (var row in currentRows)
            if (string.Equals(row.Id, original.Id, StringComparison.Ordinal) &&
                string.Equals(row.Repository, original.Repository, StringComparison.Ordinal) &&
                string.Equals(row.Tag, original.Tag, StringComparison.Ordinal))
                return row;

        return null;
    }
}
