namespace PodWin.Presentation;

public static class NavigationPaneLayout
{
    public static double OpenPaneWidth(
        double textScaleFactor,
        double baseWidth,
        double maximumWidth)
    {
        if (!double.IsFinite(baseWidth))
            throw new ArgumentOutOfRangeException(nameof(baseWidth));
        if (!double.IsFinite(maximumWidth))
            throw new ArgumentOutOfRangeException(nameof(maximumWidth));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baseWidth);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumWidth, baseWidth);
        if (!double.IsFinite(textScaleFactor))
            throw new ArgumentOutOfRangeException(nameof(textScaleFactor));
        var growth = Math.Clamp(textScaleFactor - 1, 0, 1);
        return baseWidth + (maximumWidth - baseWidth) * growth;
    }
}
