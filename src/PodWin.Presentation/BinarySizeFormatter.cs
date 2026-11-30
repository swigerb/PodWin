namespace PodWin.Presentation;

internal static class BinarySizeFormatter
{
    private const decimal bytesPerKilobyte = 1024;
    private static readonly string[] units = ["KB", "MB", "GB", "TB", "PB", "EB"];

    public static string Format(long bytes, IFormatProvider formatProvider)
    {
        ArgumentNullException.ThrowIfNull(formatProvider);
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes), "Byte counts must be nonnegative.");

        if (bytes < bytesPerKilobyte)
        {
            var unit = bytes == 1 ? "byte" : "bytes";
            return bytes.ToString("0", formatProvider) + " " + unit;
        }

        // Match the Images surface's KB/MB labels while treating their values as binary units.
        var value = bytes / bytesPerKilobyte;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        var rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        return rounded.ToString("0.#", formatProvider) + " " + units[unitIndex];
    }
}
