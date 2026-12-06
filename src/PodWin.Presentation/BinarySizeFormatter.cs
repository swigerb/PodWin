using System.Collections.Concurrent;
using System.Globalization;

namespace PodWin.Presentation;

internal static class BinarySizeFormatter
{
    private const decimal bytesPerKilobyte = 1024;
    private static readonly string[] units = ["KB", "MB", "GB", "TB", "PB", "EB"];
    private static readonly string[] binaryUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
    private static readonly ConcurrentDictionary<string, (bool Success, long Bytes)> parsed = new();

    public static string Format(long bytes, IFormatProvider formatProvider) =>
        FormatCore(bytes, formatProvider);

    public static string Format(ulong bytes, IFormatProvider formatProvider) =>
        FormatCore(bytes, formatProvider);

    public static string FormatBinary(long bytes, IFormatProvider formatProvider)
    {
        ArgumentNullException.ThrowIfNull(formatProvider);
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes), "Byte counts must be nonnegative.");

        decimal value = bytes;
        var unitIndex = 0;
        while (value >= bytesPerKilobyte && unitIndex < binaryUnits.Length - 1)
        {
            value /= bytesPerKilobyte;
            unitIndex++;
        }

        return Math.Round(value, unitIndex == 0 ? 0 : 1, MidpointRounding.AwayFromZero)
            .ToString(unitIndex == 0 ? "0" : "0.#", formatProvider) + " " + binaryUnits[unitIndex];
    }

    public static string Format(string? size, IFormatProvider formatProvider)
    {
        ArgumentNullException.ThrowIfNull(formatProvider);
        return TryParse(size, out var bytes) ? Format(bytes, formatProvider) : size ?? "";
    }

    public static bool TryParse(string? size, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(size))
            return false;
        var result = parsed.GetOrAdd(size, Parse);
        bytes = result.Bytes;
        return result.Success;
    }

    private static (bool Success, long Bytes) Parse(string size)
    {
        var valueText = size.AsSpan().Trim();
        var numberLength = 0;
        while (numberLength < valueText.Length &&
            (char.IsDigit(valueText[numberLength]) || valueText[numberLength] is '.' or ','))
            numberLength++;
        if (numberLength == 0 ||
            !decimal.TryParse(valueText[..numberLength], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value))
            return (false, 0);

        var unit = valueText[numberLength..].Trim().ToString();
        var (factor, exponent) = unit.ToUpperInvariant() switch
        {
            "" or "B" => (1m, 0),
            "KB" => (1000m, 1),
            "MB" => (1000m, 2),
            "GB" => (1000m, 3),
            "TB" => (1000m, 4),
            "PB" => (1000m, 5),
            "KIB" => (1024m, 1),
            "MIB" => (1024m, 2),
            "GIB" => (1024m, 3),
            "TIB" => (1024m, 4),
            "PIB" => (1024m, 5),
            _ => (0m, -1)
        };
        if (exponent < 0)
            return (false, 0);
        for (var index = 0; index < exponent; index++)
        {
            if (value > long.MaxValue / factor)
                return (false, 0);
            value *= factor;
        }
        if (value < 0 || value > long.MaxValue)
            return (false, 0);

        return (true, decimal.ToInt64(decimal.Round(value, 0, MidpointRounding.AwayFromZero)));
    }

    private static string FormatCore(decimal bytes, IFormatProvider formatProvider)
    {
        ArgumentNullException.ThrowIfNull(formatProvider);
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes), "Byte counts must be nonnegative.");
        if (bytes < bytesPerKilobyte)
        {
            var unit = bytes == 1 ? "byte" : "bytes";
            return bytes.ToString("0", formatProvider) + " " + unit;
        }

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
