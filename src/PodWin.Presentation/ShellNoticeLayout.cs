namespace PodWin.Presentation;

public static class ShellNoticeLayout
{
    public const double MaximumNoticeShare = 0.4;
    public const double MinimumPageShare = 0.25;

    public static double MaximumHeight(double pageHeight, double reservedHeight)
    {
        if (pageHeight <= 0)
            return 0;

        var maximumForPageShare = Math.Max(0, pageHeight - reservedHeight - pageHeight * MinimumPageShare);
        return Math.Min(pageHeight * MaximumNoticeShare, maximumForPageShare);
    }
}
