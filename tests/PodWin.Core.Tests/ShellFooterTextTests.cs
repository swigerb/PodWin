using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ShellFooterTextTests
{
    [Theory]
    [InlineData("en-US", 0, "0 containers", "0 images")]
    [InlineData("en-US", 1, "1 container", "1 image")]
    [InlineData("en-US", 2, "2 containers", "2 images")]
    [InlineData("en-US", 1000, "1,000 containers", "1,000 images")]
    [InlineData("de-DE", 0, "0 containers", "0 images")]
    [InlineData("de-DE", 1, "1 container", "1 image")]
    [InlineData("de-DE", 2, "2 containers", "2 images")]
    [InlineData("de-DE", 1000, "1.000 containers", "1.000 images")]
    public void ReadySnapshotUsesLocalizedCountsAndNoStatusPrefix(
        string cultureName, int count, string containers, string images)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        using var scope = new CultureScope(culture);
        var inventory = Inventory(count, capturedAt);

        var text = ShellFooterText.Compose(
            Status(SessionStatusTone.Success, "Connected · test"),
            inventory,
            ContainerInventoryState.Ready,
            LocalizationTests.English);

        Assert.Equal(
            $"{containers} · {images} · Read {capturedAt.ToLocalTime().ToString("g", culture)}",
            text);
        Assert.DoesNotContain("Connected", text, StringComparison.Ordinal);
        Assert.DoesNotContain("|", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionStatusTone.Caution, "Connection stale")]
    [InlineData(SessionStatusTone.Critical, "Runtime unavailable")]
    [InlineData(SessionStatusTone.Neutral, "Starting session")]
    public void NonSuccessStatusPrefixesSnapshotDetail(SessionStatusTone tone, string status)
    {
        var text = ShellFooterText.Compose(
            Status(tone, status),
            Inventory(1, capturedAt),
            ContainerInventoryState.Ready,
            LocalizationTests.English);

        Assert.Equal(
            status + " · 1 container · 1 image · Read " +
            capturedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            text);
    }

    [Theory]
    [InlineData(ContainerInventoryState.Stale)]
    [InlineData(ContainerInventoryState.Failed)]
    public void StaleAndFailedSnapshotsRetainTheStatusAndLastReadTime(ContainerInventoryState state)
    {
        var status = "Connection needs attention";
        var expectedDetail = string.Format(
            CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("ShellSnapshotStale"),
            capturedAt.ToLocalTime());

        var text = ShellFooterText.Compose(
            Status(SessionStatusTone.Caution, status),
            Inventory(2, capturedAt),
            state,
            LocalizationTests.English);

        Assert.Equal(status + " · " + expectedDetail, text);
    }

    [Theory]
    [InlineData(ContainerInventoryState.Stale, InventoryStaleReason.ImagePull, "ShellSnapshotStaleAfterPull")]
    [InlineData(ContainerInventoryState.Failed, InventoryStaleReason.ImagePull, "ShellSnapshotStaleAfterPull")]
    [InlineData(ContainerInventoryState.Stale, InventoryStaleReason.ImageLoad, "ShellSnapshotStaleAfterLoad")]
    [InlineData(ContainerInventoryState.Failed, InventoryStaleReason.ImageLoad, "ShellSnapshotStaleAfterLoad")]
    public void ImageInvalidationUsesOperationCopyWithoutClaimingAReadFailed(
        ContainerInventoryState state, InventoryStaleReason reason, string key)
    {
        var status = "Connection stale";
        var text = ShellFooterText.Compose(
            Status(SessionStatusTone.Caution, status),
            Inventory(2, capturedAt),
            state,
            LocalizationTests.English,
            reason);

        Assert.DoesNotContain("failed operation", text, StringComparison.OrdinalIgnoreCase);
        var expectedDetail = string.Format(
            CultureInfo.CurrentCulture, LocalizationTests.English.GetString(key), capturedAt.ToLocalTime());
        Assert.Equal(status + " · " + expectedDetail, text);
    }

    [Fact]
    public void FailedInventoryWithoutSnapshotLeavesTheFooterBlank()
    {
        Assert.Equal(
            string.Empty,
            ShellFooterText.Compose(
                Status(SessionStatusTone.Critical, "Connection failed"),
                null,
                ContainerInventoryState.Failed,
                LocalizationTests.English));
    }

    [Fact]
    public void NoSnapshotLeavesTheFooterBlank()
    {
        var status = Status(SessionStatusTone.Neutral, "Not connected");

        Assert.Equal(
            string.Empty,
            ShellFooterText.Compose(status, null, ContainerInventoryState.Unknown, LocalizationTests.English));
    }

    private static readonly DateTimeOffset capturedAt =
        new(2026, 11, 25, 16, 42, 0, TimeSpan.Zero);

    private static Inventory Inventory(int count, DateTimeOffset captured) =>
        new(
            Enumerable.Range(0, count)
                .Select(index => new ContainerSummary(
                    $"container-{index}", $"container-{index}", "example:latest", "running", "Up", string.Empty))
                .ToArray(),
            Enumerable.Range(0, count)
                .Select(index => new ImageSummary(
                    $"image-{index}", "example", "latest", "1 MB"))
                .ToArray(),
            captured);

    private static SessionStatusSummary Status(SessionStatusTone tone, string text) =>
        new(text, text, tone, string.Empty, SessionStatusPrimaryAction.None);

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo previousCulture;
        private readonly CultureInfo previousUiCulture;

        public CultureScope(CultureInfo culture)
        {
            previousCulture = CultureInfo.CurrentCulture;
            previousUiCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}

public sealed class CountTextTests
{
    [Theory]
    [InlineData("en-US", 1, "1 container")]
    [InlineData("en-US", 2, "2 containers")]
    [InlineData("en-US", 1000, "1,000 containers")]
    [InlineData("de-DE", 1, "1 container")]
    [InlineData("de-DE", 2, "2 containers")]
    [InlineData("de-DE", 1000, "1.000 containers")]
    public void FormatChoosesOneOrManyAndUsesCurrentCulture(
        string cultureName, int count, string expected)
    {
        using var scope = new CultureScope(cultureName);

        Assert.Equal(
            expected,
            CountText.Format(
                count,
                "ShellSnapshotContainersOne",
                "ShellSnapshotContainersMany",
                LocalizationTests.English));
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo previousCulture = CultureInfo.CurrentCulture;
        private readonly CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;

        public CultureScope(string cultureName)
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}

public sealed class PaneFooterTextTests
{
    [Theory]
    [InlineData(null, RuntimeChannel.Direct, "Direct")]
    [InlineData(null, RuntimeChannel.Store, "Microsoft Store")]
    [InlineData("3.0.4", RuntimeChannel.Direct, "WSLc 3.0.4 · Direct")]
    [InlineData("3.0.4", RuntimeChannel.Store, "WSLc 3.0.4 · Microsoft Store")]
    public void ComposeShowsRuntimeWhenKnownAndAlwaysNamesTheChannel(
        string? version, RuntimeChannel channel, string expected) =>
        Assert.Equal(expected, PaneFooterText.Compose(version, channel, LocalizationTests.English));
}
