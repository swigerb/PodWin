using System.Globalization;

namespace PodWin.Presentation;

public static class InspectTimestampText
{
    public static string Format(string? raw, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        if (string.IsNullOrWhiteSpace(raw))
            return strings.GetString("ContainerDetailsNotReported");

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var timestamp)
            ? timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : raw;
    }

    public static string? Tooltip(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw;
}
