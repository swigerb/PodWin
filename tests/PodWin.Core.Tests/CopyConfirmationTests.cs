using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Every press of a copy button is confirmed, also a second press for the same item. A status line reads text that is new,
// and the same text again is not a change, so each view model clears the line before it sets it. These tests record the
// values that the line takes, which is what a binding sees: every result must come right after a clear.
public sealed class CopyConfirmationTests
{
    [Fact]
    public void CopyingTheVersionTwiceClearsTheLineBetweenTheResults()
    {
        var model = new AboutViewModel(
            LocalizationTests.English, new NoLauncher(), AboutVersionChannel.Direct, "1.2.3", null, new Clipboard());

        var seen = Record(model, nameof(AboutViewModel.CopyStatus), () => model.CopyStatus,
            () => model.CopyVersionCommand.Execute(null), () => model.CopyVersionCommand.Execute(null));

        AssertEveryResultFollowsAClear(seen, presses: 2);
    }

    [Fact]
    public void CopyingTheDiagnosticsTwiceClearsTheLineBetweenTheResults()
    {
        var model = new EnvironmentViewModel(LocalizationTests.English);

        var seen = Record(model, nameof(EnvironmentViewModel.CopyDiagnosticsStatus), () => model.CopyDiagnosticsStatus,
            () => model.ReportDiagnosticsCopy(true), () => model.ReportDiagnosticsCopy(true));

        AssertEveryResultFollowsAClear(seen, presses: 2);
    }

    [Fact]
    public async Task CopyingAVolumeValueTwiceClearsTheLineBetweenTheResults()
    {
        var summary = new VolumeSummary
        {
            Availability = "available", Driver = "local", Group = "", Labels = "", Links = "",
            Mountpoint = "/mnt/data", Name = "data", Scope = "local", Size = "0", Status = ""
        };
        var inspect = new VolumeInspect
        {
            Name = "data", Driver = "local", CreatedAt = "2026-01-01T00:00:00Z", Mountpoint = "/mnt/data",
            Scope = "local"
        };
        var model = new VolumeDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(inspect), new VolumeListItem(summary));
        await model.LoadAsync(CancellationToken.None);

        var seen = Record(model, nameof(VolumeDetailsViewModel.Status), () => model.Status,
            () => model.ReportCopyResult(true), () => model.ReportCopyResult(true));

        AssertEveryResultFollowsAClear(seen, presses: 2);
    }

    [Fact]
    public void CopyingTheSameImageValueOrTwoDifferentOnesClearsTheLineBetweenTheResults()
    {
        var model = new ImageDetailsViewModel(
            LocalizationTests.English, _ => throw new InvalidOperationException(), _ => []);

        var seen = Record(model, nameof(ImageDetailsViewModel.Status), () => model.Status,
            () => model.ReportCopy(true), () => model.ReportCopy(true), () => model.ReportValueCopy(true),
            () => model.ReportValueCopy(true));

        AssertEveryResultFollowsAClear(seen, presses: 4);
    }

    // Copy JSON and then Copy all say the same thing, and the container details reuse one line for both.
    [Fact]
    public void ContainerDetailsActionsThatSayTheSameThingTwiceClearTheLineBetweenTheResults()
    {
        var model = new ContainerDetailsViewModel(LocalizationTests.English, _ => Task.FromResult("[]"));

        var seen = Record(model, nameof(ContainerDetailsViewModel.ActionStatus), () => model.ActionStatus,
            () => model.SetActionStatus("Copied"), () => model.SetActionStatus("Copied"));

        AssertEveryResultFollowsAClear(seen, presses: 2);
    }

    // The values that the property takes after each change that it reported, in order.
    private static string?[] Record(
        System.ComponentModel.INotifyPropertyChanged model, string property, Func<string?> read, params Action[] presses)
    {
        var seen = new List<string?>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == property)
                seen.Add(read());
        };
        foreach (var press in presses)
            press();
        return [.. seen];
    }

    private static void AssertEveryResultFollowsAClear(string?[] seen, int presses)
    {
        Assert.Equal(presses, seen.Count(value => !string.IsNullOrEmpty(value)));
        for (var index = 1; index < seen.Length; index++)
            if (!string.IsNullOrEmpty(seen[index]))
                Assert.True(string.IsNullOrEmpty(seen[index - 1]),
                    $"Result {index} came right after '{seen[index - 1]}' instead of a clear.");
    }

    private sealed class Clipboard : IClipboardTextWriter
    {
        public bool TrySetText(string text, ClipboardWriteOptions options) => true;
    }

    private sealed class NoLauncher : ILegalDocumentLauncher
    {
        public Task<LegalDocumentLaunchResult> LaunchAsync(LegalDocument document, CancellationToken cancellationToken) =>
            Task.FromResult(LegalDocumentLaunchResult.Opened);
    }
}
