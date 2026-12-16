using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagePullOutcomeLifetimeTests
{
    private static readonly ImageSummary alpine = new("sha256:" + new string('a', 64), "alpine", "latest", "8 MB");
    private static readonly DateTimeOffset start = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task<(ImagesViewModel Images, ManualClock Clock)> SettledAsync(
        Func<IProgress<ImagePullProgress>, CancellationToken, Task>? operation = null)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        images.Apply([], [], start.AddSeconds(-5));
        await images.Pull.RunAsync(operation ?? ((_, _) => Task.CompletedTask), CancellationToken.None);
        return (images, clock);
    }

    [Fact]
    public async Task SucceededCardClosesWhenASnapshotCapturedAfterItSettledIsApplied()
    {
        var (images, _) = await SettledAsync();
        Assert.Equal(ImagePullOutcome.Succeeded, images.Pull.Outcome);

        images.Apply([alpine], [], start.AddSeconds(1));

        Assert.Equal(ImagePullOutcome.None, images.Pull.Outcome);
        Assert.False(images.Pull.IsOutcomeBannerVisible);
        Assert.False(images.Pull.IsActivityVisible);
        Assert.Equal(images.Pull.UnavailableMessage, images.Pull.Status);
    }

    [Fact]
    public async Task SucceededCardStaysForASnapshotCapturedBeforeItSettled()
    {
        var (images, clock) = await SettledAsync();
        clock.Now = start.AddSeconds(30);

        images.Apply([], [], start.AddSeconds(-1));
        images.Apply([], []);

        Assert.Equal(ImagePullOutcome.Succeeded, images.Pull.Outcome);
        Assert.True(images.Pull.IsOutcomeBannerVisible);
    }

    [Fact]
    public async Task SucceededCardStaysForASnapshotCapturedAtTheSettleInstant()
    {
        var (images, _) = await SettledAsync();

        images.Apply([], [], start);

        Assert.Equal(ImagePullOutcome.Succeeded, images.Pull.Outcome);
        Assert.True(images.Pull.IsOutcomeBannerVisible);
    }

    [Fact]
    public async Task RemovalThatEmptiesTheListLeavesNoSucceededCard()
    {
        var (images, _) = await SettledAsync();
        images.Apply([alpine], [], start.AddSeconds(1));
        images.Apply([], [], start.AddSeconds(60));

        Assert.False(images.Pull.IsOutcomeBannerVisible);
        Assert.Equal(ImagePullOutcome.None, images.Pull.Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedAndCanceledOutcomesSurviveARefresh(bool cancel)
    {
        var clock = new ManualClock(start);
        var images = new ImagesViewModel(LocalizationTests.English, null, clock);
        images.Pull.HasRunningOwner = true;
        using var source = new CancellationTokenSource();
        var expected = cancel ? ImagePullOutcome.Canceled : ImagePullOutcome.Failed;
        var pending = images.Pull.RunAsync(async (_, token) =>
        {
            if (!cancel)
                throw new InvalidOperationException("registry rejected the reference");
            images.Pull.CancelCommand.Execute(null);
            await Task.Delay(Timeout.Infinite, token);
        }, source.Token);
        await pending;
        Assert.Equal(expected, images.Pull.Outcome);
        var status = images.Pull.Status;

        images.Apply([alpine], [], start.AddMinutes(5));

        Assert.Equal(expected, images.Pull.Outcome);
        Assert.Equal(status, images.Pull.Status);
        Assert.True(images.Pull.IsOutcomeBannerVisible);
    }

    [Fact]
    public async Task DismissClearsAnIdleOutcomeAndRestoresTheIdleStatus()
    {
        var (images, _) = await SettledAsync();

        images.Pull.DismissOutcome();

        Assert.Equal(ImagePullOutcome.None, images.Pull.Outcome);
        Assert.True(images.Pull.IsStatusVisible);
        Assert.Equal(images.Pull.UnavailableMessage, images.Pull.Status);
    }

    [Fact]
    public async Task DismissDuringAPullChangesNothing()
    {
        var (images, _) = await SettledAsync();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = images.Pull.RunAsync((_, token) =>
            ImagePullCompletion.WaitAsync(completion.Task, () => { }, token), CancellationToken.None);
        var status = images.Pull.Status;

        images.Pull.DismissOutcome();
        images.Apply([alpine], [], start.AddHours(1));

        Assert.True(images.Pull.IsPulling);
        Assert.Equal(status, images.Pull.Status);
        completion.SetResult();
        await pending;
        Assert.Equal(ImagePullOutcome.Succeeded, images.Pull.Outcome);
    }

    [Fact]
    public async Task DismissKeepsAFailureOnlyUntilTheUserClosesIt()
    {
        var (images, _) = await SettledAsync((_, _) => throw new IOException("disk"));
        Assert.Equal(ImagePullOutcome.Failed, images.Pull.Outcome);

        images.Pull.DismissOutcome();

        Assert.Equal(ImagePullOutcome.None, images.Pull.Outcome);
    }

    [Fact]
    public void OutcomeBannerIsClosableAndClosingIsWiredToTheViewModel()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "ImagesPage.xaml"));
        var bar = Assert.Single(markup.Descendants(presentation + "InfoBar"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") == "ImagePullOutcome");
        Assert.Equal("True", (string?)bar.Attribute("IsClosable"));
        var handler = Assert.IsType<string>((string?)bar.Attribute("Closed"));
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "ImagesPage.xaml.cs"));
        var start = code.IndexOf("void " + handler + "(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        Assert.Contains("Pull.DismissOutcome()", code[start..], StringComparison.Ordinal);
    }
}
