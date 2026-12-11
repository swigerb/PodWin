using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class VolumeDetailsStatusTests
{
    [Fact]
    public async Task RevealAndCopyReportThePinnedStatusStrings()
    {
        var summary = new VolumeSummary
        {
            Availability = "available",
            Driver = "local",
            Group = "",
            Labels = "",
            Links = "",
            Mountpoint = "/mnt/private",
            Name = "private-data",
            Scope = "local",
            Size = "0",
            Status = ""
        };
        var inspect = new VolumeInspect
        {
            Name = summary.Name,
            Driver = "local",
            CreatedAt = "2026-01-01T00:00:00Z",
            Mountpoint = summary.Mountpoint,
            Scope = "local"
        };
        var model = new VolumeDetailsViewModel(
            LocalizationTests.English,
            _ => Task.FromResult(inspect),
            new VolumeListItem(summary));

        await model.LoadAsync(CancellationToken.None);
        model.RevealValues();

        Assert.Equal(
            "Sensitive values are revealed for this dialog only.",
            model.Status);

        model.ReportCopyResult(true);
        Assert.Equal(
            "Mountpoint copied. It is excluded from clipboard history and not synced to other devices.",
            model.Status);

        model.ReportCopyResult(false);
        Assert.Equal(
            "Clipboard unavailable. The mountpoint was not copied.",
            model.Status);
    }
}
