using System.Globalization;

namespace PodWin.Presentation;

public static class ImageUsageText
{
    public static string Format(int? count, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return count switch
        {
            null => strings.GetString("ImagesUsageUnknown"),
            0 => strings.GetString("ImagesUsageUnused"),
            1 => strings.GetString("ImagesUsageSingular"),
            _ => string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesUsagePlural"), count)
        };
    }
}
