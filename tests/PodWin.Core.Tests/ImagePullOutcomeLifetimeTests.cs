using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>How long the Images banner keeps a result. Pull is the flow that never reads the list on its own.</summary>
public sealed class ImagePullOutcomeLifetimeTests
{
    private static readonly RuntimeSession session = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);
    private static readonly ImageSummary alpine = new("sha256:" + new string('a', 64), "alpine", "latest", "8 MB");
    private static readonly DateTimeOffset start = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Apply(ImagesViewModel images, DateTimeOffset? capturedAt, params ImageSummary[] rows)
    {
        images.SetMutationContext(new([], rows, capturedAt ?? default), session, capabilities);
        images.Apply(rows, [], capturedAt);
    }

    private static async Task<(ImagesViewModel Images, ManualClock Clock)> SettledAsync(
        Func<IProgress<ImagePullProgress>, CancellationToken, Task>? operation = null)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));
        await images.Pull.RunAsync(session, operation ?? ((_, _) => Task.CompletedTask), CancellationToken.None);
        return (images, clock);
    }

    [Fact]
    public async Task ANewerSnapshotConfirmsTheSuccessAndTheNextOneClosesIt()
    {
        var (images, _) = await SettledAsync();
        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Refresh inventory to see the current list.", true),
            images.Outcome.Current);
        Assert.True(images.Outcome.CanReadSession);
        Assert.False(images.IsStatusVisible);

        Apply(images, start.AddSeconds(1), alpine);
        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false), images.Outcome.Current);

        // The same snapshot can be applied twice in one refresh. Only a later read closes the banner.
        Apply(images, start.AddSeconds(1), alpine);
        Assert.True(images.Outcome.IsOpen);

        Apply(images, start.AddSeconds(60));
        Assert.False(images.Outcome.IsOpen);
        Assert.True(images.IsStatusVisible || images.IsEmptyStateVisible);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(null)]
    public async Task ASnapshotThatIsNotNewerProvesNothing(int? seconds)
    {
        var (images, clock) = await SettledAsync();
        clock.Now = start.AddSeconds(30);

        Apply(images, seconds is { } offset ? start.AddSeconds(offset) : null);

        Assert.True(images.Outcome.OffersRefresh);
        Assert.Equal("Image pulled", images.Outcome.Title);
    }

    [Theory]
    [InlineData(false, OutcomeSeverity.Error, "Image not pulled")]
    [InlineData(true, OutcomeSeverity.Warning, "Pull canceled")]
    public async Task FailedAndCanceledResultsSurviveEveryRefresh(bool cancel, OutcomeSeverity severity, string title)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        Apply(images, start.AddSeconds(-5));
        using var source = new CancellationTokenSource();
        await images.Pull.RunAsync(session, async (_, token) =>
        {
            if (!cancel)
                throw new InvalidOperationException("registry rejected the reference");
            images.Pull.CancelCommand.Execute(null);
            await Task.Delay(Timeout.Infinite, token);
        }, source.Token);

        for (var minute = 1; minute <= 3; minute++)
        {
            Apply(images, start.AddMinutes(minute), alpine);
            Assert.Equal(severity, images.Outcome.Severity);
            Assert.Equal(title, images.Outcome.Title);
            Assert.EndsWith(" Inventory refreshed.", images.Outcome.Message, StringComparison.Ordinal);
            Assert.False(images.Outcome.OffersRefresh);
        }
        images.Outcome.Dismiss();
        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public async Task APullInProgressIgnoresOlderResultsAndSnapshots()
    {
        var (images, _) = await SettledAsync();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = images.Pull.RunAsync(session, (_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        var status = images.Pull.Status;
        Assert.False(images.Outcome.IsOpen);

        Apply(images, start.AddHours(1), alpine);

        Assert.True(images.Pull.IsPulling);
        Assert.Equal(status, images.Pull.Status);
        completion.SetResult();
        await pending;
        Assert.Equal("Image pulled", images.Outcome.Title);
    }

    [Fact]
    public async Task DisconnectKeepsAnUnreadResultButItCanOnlyReadItsOwnSession()
    {
        var (images, _) = await SettledAsync();

        images.Apply(null);
        Assert.Equal("Connect to PodWin again to see the current list.", images.Outcome.Message);
        Assert.False(images.Outcome.CanReadSession);

        // Another session's list says nothing about this pull.
        images.SetMutationContext(new([], [], start.AddSeconds(1)), new(71, "Other"), capabilities);
        images.Apply([alpine], [], start.AddSeconds(1));
        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public async Task ReconnectingToTheSameSessionConfirmsTheResult()
    {
        var (images, _) = await SettledAsync();
        images.Apply(null);

        Apply(images, start.AddSeconds(1), alpine);

        Assert.Equal(new(OutcomeSeverity.Success, "Image pulled", "Inventory refreshed.", false), images.Outcome.Current);
    }

    [Fact]
    public async Task DisconnectClosesAResultThatNeedsNothing()
    {
        var (images, _) = await SettledAsync();
        Apply(images, start.AddSeconds(1), alpine);

        images.Apply(null);

        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public void EveryPageShowsItsResultInTheOneSharedBar()
    {
        XNamespace controls = "using:PodWin.App.Controls";
        foreach (var page in new[] { "ContainersPage", "ImagesPage", "VolumesPage", "NetworksPage" })
        {
            var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", page + ".xaml"));
            var bar = Assert.Single(markup.Descendants(controls + "OutcomeBar"));
            Assert.Equal("{x:Bind ViewModel.Outcome, Mode=OneWay}", (string?)bar.Attribute("Outcome"));
            Assert.Equal("Outcome_RefreshRequested", (string?)bar.Attribute("RefreshRequested"));
            Assert.Equal(page[..^4] + "Outcome", (string?)bar.Attribute("OutcomeId"));
        }
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs"));
        Assert.Contains("args.Reason == InfoBarCloseReason.CloseButton", code, StringComparison.Ordinal);
        Assert.Contains("outcome?.Dismiss();", code, StringComparison.Ordinal);
    }
}
