namespace PodWin.Presentation;

public static class ShellNoticeLayout
{
    public const double MaximumNoticeShare = 0.4;
    public const double MinimumPageShare = 0.25;
    public const double MinimumNoticeHeight = 48;

    public static double MaximumHeight(double pageHeight, double reservedHeight)
    {
        if (!double.IsFinite(pageHeight) || !(pageHeight > 0) ||
            !double.IsFinite(reservedHeight))
            return MinimumNoticeHeight;

        var maximumForPageShare = Math.Max(0, pageHeight - reservedHeight - pageHeight * MinimumPageShare);
        return Math.Max(
            MinimumNoticeHeight,
            Math.Min(pageHeight * MaximumNoticeShare, maximumForPageShare));
    }
}
