using System.Globalization;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The series, the geometry and the words of a live usage chart (#342): a missing reading is a gap, never zero.
public sealed class UsageSeriesTests
{
    [Fact]
    public void AMissingReadingIsAGapAndNeverZero()
    {
        var series = UsageSeries.Empty.Add(1).Add(null).Add(3);

        Assert.Equal([1d, null, 3d], series.Values.ToArray());
        Assert.Equal(1, series.Lowest);
        Assert.Equal(3, series.Highest);
        Assert.Equal(3, series.Current);
        Assert.Null(series.Add(null).Current);
        Assert.Equal(1, series.Add(null).Lowest);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void AValueThatIsNotAFiniteNonNegativeNumberIsAGap(double value)
    {
        Assert.Equal([null], UsageSeries.Empty.Add(value).Values.ToArray());
    }

    [Fact]
    public void OnlyTheLastSixtyReadingsAreKept()
    {
        var series = UsageSeries.Empty;
        for (var value = 0; value < 75; value++)
            series = series.Add(value);

        Assert.Equal(UsageSeries.Capacity, series.Count);
        Assert.Equal(15, series.Values[0]);
        Assert.Equal(74, series.Current);
        Assert.Equal(15, series.Lowest);
        Assert.Equal(74, series.Highest);
    }

    [Fact]
    public void AnEmptySeriesHasNoStatisticsAndAddingDoesNotChangeTheOriginal()
    {
        var added = UsageSeries.Empty.Add(5);

        Assert.Null(UsageSeries.Empty.Current);
        Assert.Null(UsageSeries.Empty.Lowest);
        Assert.Null(UsageSeries.Empty.Highest);
        Assert.False(UsageSeries.Empty.HasValues);
        Assert.Equal(0, UsageSeries.Empty.Count);
        Assert.True(added.HasValues);
    }

    [Fact]
    public void AGapEndsTheLineAndTheNewestReadingIsAtTheRightEdge()
    {
        var series = UsageSeries.Empty.Add(1).Add(2).Add(null).Add(3).Add(4);

        var segments = UsageChartGeometry.Segments(series, width: 590, height: 100, scale: 4);

        Assert.Equal(2, segments.Count);
        Assert.Equal([new(550, 75), new(560, 50)], segments[0]);
        Assert.Equal([new(580, 25), new(590, 0)], segments[1]);
    }

    [Fact]
    public void ALoneValueBetweenGapsStillShowsAsAShortLine()
    {
        var series = UsageSeries.Empty.Add(null).Add(2).Add(null);

        var segment = Assert.Single(UsageChartGeometry.Segments(series, width: 590, height: 100, scale: 4));

        Assert.Equal(2, segment.Count);
        Assert.Equal(segment[0].Y, segment[1].Y);
        Assert.True(segment[1].X > segment[0].X);
        Assert.Equal(50, segment[0].Y);
    }

    [Fact]
    public void ALoneValueAtTheRightEdgeStaysInsideTheChart()
    {
        var segment = Assert.Single(UsageChartGeometry.Segments(UsageSeries.Empty.Add(2), width: 590, height: 100, scale: 4));

        Assert.All(segment, point => Assert.InRange(point.X, 0, 590));
    }

    [Fact]
    public void AValueAboveTheScaleIsDrawnAtTheTopEdgeNotOutsideTheChart()
    {
        var segment = Assert.Single(UsageChartGeometry.Segments(
            UsageSeries.Empty.Add(1).Add(100), width: 590, height: 100, scale: 4));

        Assert.Equal(0, segment[1].Y);
        Assert.Equal(75, segment[0].Y);
    }

    [Theory]
    [InlineData(0, 100, 4)]
    [InlineData(590, 0, 4)]
    [InlineData(590, 100, 0)]
    [InlineData(double.NaN, 100, 4)]
    public void ASizeOrScaleThatCannotBeDrawnDrawsNothing(double width, double height, double scale)
    {
        Assert.Empty(UsageChartGeometry.Segments(UsageSeries.Empty.Add(1).Add(2), width, height, scale));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.4, 1)]
    [InlineData(1, 1)]
    [InlineData(1.5, 2)]
    [InlineData(2.5, 5)]
    [InlineData(7, 10)]
    [InlineData(12, 20)]
    [InlineData(40, 50)]
    [InlineData(99, 100)]
    [InlineData(100, 100)]
    [InlineData(250, 500)]
    public void ThePercentScaleIsARoundNumberAtOrAboveTheHighestValue(double highest, double expected)
    {
        Assert.Equal(expected, UsageChartGeometry.PercentScale(highest));
    }

    [Theory]
    [InlineData(0, 1_048_576)]
    [InlineData(1_048_576, 1_048_576)]
    [InlineData(1_048_577, 2_097_152)]
    [InlineData(314_572_800, 536_870_912)]
    public void TheMemoryScaleIsAPowerOfTwoOfAtLeastOneMebibyte(double highest, double expected)
    {
        Assert.Equal(expected, UsageChartGeometry.BytesScale(highest));
    }

    [Fact]
    public void TheCpuTextGivesTheNewestLowestAndHighestValueAndTheScale()
    {
        var series = UsageSeries.Empty.Add(0.5).Add(12.5).Add(40);

        Assert.Equal("CPU: now 40%, lowest 0.5%, highest 40%. Scale 0 to 50%. Readings shown: 3.",
            UsageChartText.Cpu(LocalizationTests.English, series));
    }

    [Fact]
    public void AGapAtTheEndSaysNotReportedForTheNewestValue()
    {
        var series = UsageSeries.Empty.Add(1).Add(null);

        Assert.Equal("CPU: now Not reported, lowest 1%, highest 1%. Scale 0 to 1%. Readings shown: 2.",
            UsageChartText.Cpu(LocalizationTests.English, series));
    }

    [Fact]
    public void ASeriesWithoutAnyValueSaysSoAndNeverInventsOne()
    {
        Assert.Equal("CPU: not reported. Readings shown: 0.", UsageChartText.Cpu(LocalizationTests.English, UsageSeries.Empty));
        Assert.Equal("Memory: not reported. Readings shown: 2.",
            UsageChartText.Memory(LocalizationTests.English, UsageSeries.Empty.Add(null).Add(null)));
    }

    [Fact]
    public void TheMemoryTextUsesBinaryUnitsAndAPowerOfTwoScale()
    {
        var series = UsageSeries.Empty.Add(10 * 1_048_576d).Add(20 * 1_048_576d);

        Assert.Equal("Memory: now 20 MiB, lowest 10 MiB, highest 20 MiB. Scale 0 to 32 MiB. Readings shown: 2.",
            UsageChartText.Memory(LocalizationTests.English, series));
    }

    [Fact]
    public void NumbersFollowTheCultureOfThePerson()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal("12,5%", UsageChartText.Percent(12.5));
            Assert.Equal("1,5 MiB", UsageChartText.Bytes(1.5 * 1_048_576));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
