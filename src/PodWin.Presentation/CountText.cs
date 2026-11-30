using System.Globalization;

namespace PodWin.Presentation;

public static class CountText
{
    public static string Format(int count, string oneKey, string manyKey, IUiStrings strings) =>
        string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString(count == 1 ? oneKey : manyKey),
            count);
}
