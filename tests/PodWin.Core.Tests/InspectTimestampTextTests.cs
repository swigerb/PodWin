using System.Globalization;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class InspectTimestampTextTests
{
    [Fact]
    public void UtcTimestampUsesTheCurrentCultureInLocalTime()
    {
        const string raw = "2026-01-01T00:00:00Z";
        var timestamp = DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture);

        Assert.Equal(
            timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            InspectTimestampText.Format(raw, LocalizationTests.English));
        Assert.Equal(raw, InspectTimestampText.Tooltip(raw));
    }

    [Fact]
    public void ParseFailureReturnsTheRawTimestamp() =>
        Assert.Equal(
            "not-a-timestamp",
            InspectTimestampText.Format("not-a-timestamp", LocalizationTests.English));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void MissingTimestampUsesTheLocalizedFallback(string? raw)
    {
        Assert.Equal("Not reported", InspectTimestampText.Format(raw, LocalizationTests.English));
        Assert.Null(InspectTimestampText.Tooltip(raw));
    }
}
