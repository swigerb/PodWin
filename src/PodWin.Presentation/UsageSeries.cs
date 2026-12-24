using System.Collections.Immutable;
using System.Globalization;

namespace PodWin.Presentation;

/// <summary>
/// The last readings of one value, newest last. A reading that was not reported is a gap, never zero, and a value
/// that is not a finite, non-negative number is treated as not reported.
/// </summary>
public sealed class UsageSeries
{
    public const int Capacity = 60;

    private UsageSeries(ImmutableArray<double?> values) => Values = values;

    public static UsageSeries Empty { get; } = new([]);

    public ImmutableArray<double?> Values { get; }

    public int Count => Values.Length;

    /// <summary>The newest reading, or null when it was not reported or there is none.</summary>
    public double? Current => Values.IsEmpty ? null : Values[^1];

    public double? Lowest => Reported().Select(value => (double?)value).Min();

    public double? Highest => Reported().Select(value => (double?)value).Max();

    public bool HasValues => Values.Any(value => value is not null);

    /// <summary>Returns the series with one more reading. The oldest reading leaves once 60 are kept.</summary>
    public UsageSeries Add(double? value)
    {
        double? kept = value is { } number && double.IsFinite(number) && number >= 0 ? number : null;
        var next = Values.Length >= Capacity
            ? Values.RemoveAt(0).Add(kept)
            : Values.Add(kept);
        return new(next);
    }

    private IEnumerable<double> Reported() => Values.Where(value => value is not null).Select(value => value!.Value);
}

public readonly record struct UsageChartPoint(double X, double Y);

/// <summary>Turns a series into the lines of a small chart. The newest reading is at the right edge.</summary>
public static class UsageChartGeometry
{
    private const double oneMebibyte = 1_048_576;

    /// <summary>
    /// Returns one line for each run of reported values. A gap ends the line, so a missing reading is never drawn as
    /// zero. A run of one value becomes a short line, so it still shows.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<UsageChartPoint>> Segments(
        UsageSeries series, double width, double height, double scale)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (!(width > 0) || !(height > 0) || !(scale > 0))
            return [];

        var segments = new List<IReadOnlyList<UsageChartPoint>>();
        var run = new List<UsageChartPoint>();
        for (var index = 0; index < series.Count; index++)
        {
            if (series.Values[index] is not { } value)
            {
                Close(run, segments, width);
                continue;
            }
            var slot = UsageSeries.Capacity - series.Count + index;
            var x = width * slot / (UsageSeries.Capacity - 1);
            var y = height - Math.Clamp(value / scale, 0, 1) * height;
            run.Add(new(x, y));
        }
        Close(run, segments, width);
        return segments;
    }

    /// <summary>The top of the scale: a round number at or above the highest value, so the line does not jump.</summary>
    public static double PercentScale(double highest)
    {
        if (!(highest > 1))
            return 1;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(highest)));
        var fraction = highest / magnitude;
        var step = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
        return step * magnitude;
    }

    /// <summary>The top of the scale for memory: the next power of two at or above the highest value, at least 1 MiB.</summary>
    public static double BytesScale(double highest)
    {
        var scale = oneMebibyte;
        while (scale < highest && scale < double.MaxValue / 2)
            scale *= 2;
        return scale;
    }

    private static void Close(List<UsageChartPoint> run, List<IReadOnlyList<UsageChartPoint>> segments, double width)
    {
        if (run.Count == 1)
        {
            var only = run[0];
            run[0] = new(Math.Max(0, only.X - 1), only.Y);
            run.Add(new(Math.Min(width, only.X + 1), only.Y));
        }
        if (run.Count > 0)
            segments.Add(run.ToArray());
        run.Clear();
    }
}

/// <summary>
/// The words that go with a chart: the newest, lowest and highest value, the top of the scale, and how many readings
/// the chart shows. The chart itself is hidden from assistive technology. This text is not, and it is never a live
/// region.
/// </summary>
public static class UsageChartText
{
    public static string Cpu(IUiStrings strings, UsageSeries series) => Describe(
        strings, strings.GetString("ResourceUsageChartCpuLabel"), series, Percent, UsageChartGeometry.PercentScale);

    public static string Memory(IUiStrings strings, UsageSeries series) => Describe(
        strings, strings.GetString("ResourceUsageChartMemoryLabel"), series, Bytes, UsageChartGeometry.BytesScale);

    public static string Percent(double value) =>
        value.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    public static string Bytes(double value)
    {
        var rounded = Math.Round(value);
        return BinarySizeFormatter.FormatBinary(
            rounded is >= 0 and < 9e18 ? (long)rounded : long.MaxValue, CultureInfo.CurrentCulture);
    }

    private static string Describe(
        IUiStrings strings, string label, UsageSeries series, Func<double, string> format, Func<double, double> scale)
    {
        if (series.Highest is not { } highest || series.Lowest is not { } lowest)
            return string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ResourceUsageChartNoValues"), label, series.Count);
        var now = series.Current is { } current ? format(current) : strings.GetString("ResourceUsageNotReported");
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("ResourceUsageChartText"),
            label, now, format(lowest), format(highest), format(scale(highest)), series.Count);
    }
}
