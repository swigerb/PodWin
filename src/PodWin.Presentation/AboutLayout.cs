namespace PodWin.Presentation;

public static class AboutLinkGroupLayout
{
    public static bool UseThreeColumns(double availableWidth, double textScaleFactor)
    {
        if (double.IsNaN(availableWidth) || availableWidth <= 0 || availableWidth < 960)
            return false;

        var normalizedTextScale = double.IsNaN(textScaleFactor)
            ? 1
            : Math.Max(1, textScaleFactor);
        return normalizedTextScale < 1.5;
    }
}

public readonly record struct AboutExpansionBounds(
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    public double Height => Bottom - Top;

    public static AboutExpansionBounds Resolve(
        AboutExpansionBounds attribution,
        AboutExpansionBounds setup,
        AboutExpansionBounds lowestVisibleLink,
        AboutExpansionBounds? visibleStoreLink,
        double viewportHeight)
    {
        if (double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight) ||
            viewportHeight <= 0)
            return setup;

        var throughSetup = Union(attribution, setup);
        var allLinks = Union(throughSetup, lowestVisibleLink);
        if (allLinks.Height <= viewportHeight)
            return allLinks;

        if (visibleStoreLink is { } storeLink)
        {
            var throughStore = Union(throughSetup, storeLink);
            if (throughStore.Height <= viewportHeight)
                return throughStore;
        }

        return throughSetup.Height <= viewportHeight ? throughSetup : setup;
    }

    private static AboutExpansionBounds Union(
        AboutExpansionBounds first,
        AboutExpansionBounds second) =>
        new(
            Math.Min(first.Left, second.Left),
            Math.Min(first.Top, second.Top),
            Math.Max(first.Right, second.Right),
            Math.Max(first.Bottom, second.Bottom));
}
