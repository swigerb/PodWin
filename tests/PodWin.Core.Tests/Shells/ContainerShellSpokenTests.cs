using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// "Opening shell…" is a status line of the Containers page, and a status line speaks through LiveText like every other one.
// These tests drive the real view model and a real LiveLine with a clock that moves when the test says so. The line is
// declared in ContainersPage.xaml with no subject and no page, so only an open dialog covers it, and the pinned list of
// LiveRegionContractTests holds that declaration.
public sealed class ContainerShellSpokenTests
{
    private static readonly TimeSpan second = TimeSpan.FromSeconds(1);
    private const string statusLine = "ContainerShellStatus";

    private static (ContainersViewModel Model, ShellUiKit Kit, Stage Stage) Page()
    {
        var kit = new ShellUiKit();
        var model = kit.Model();
        var stage = new Stage();
        stage.Add(statusLine, () => model.ShellStatus, () => model.ShellStatus.Length > 0);
        stage.Watch(model);
        stage.Watch(model.Outcome);
        stage.Load();
        return (model, kit, stage);
    }

    // A shell that has begun to start and stays pending until the test lets it go on.
    private sealed class Launch
    {
        public IProgress<ShellLaunchState>? Progress { get; private set; }

        public TaskCompletionSource<ShellLaunchResult> End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ShellLaunchResult> Run(
            ShellLaunchRequest request, IShellLaunchGuard guard, IProgress<ShellLaunchState> progress, CancellationToken token)
        {
            Progress = progress;
            progress.Report(ShellLaunchState.Pending);
            return End.Task;
        }
    }

    private static async Task<ContainerShellOpened> Start(ContainersViewModel model, ShellUiKit kit, Launch launch)
    {
        kit.Launcher.Behavior = launch.Run;
        return await model.OpenShellAsync(
            Assert.Single(model.Items), (_, _, _) => Task.FromResult(true), CancellationToken.None);
    }

    [Fact]
    public async Task OpeningShellIsSpokenOnceWhenTheShellHasBeenStartingForThePauseAndTheResultFollowsAsTheBanner()
    {
        var (model, kit, stage) = Page();
        var launch = new Launch();

        var opened = await Start(model, kit, launch);
        stage.Advance(second);

        Assert.Equal([statusLine], stage.HeardLines);
        Assert.Equal("Opening shell…", stage.Heard[0].Text);
        stage.Advance(second * 10);
        Assert.Single(stage.Heard);

        launch.Progress!.Report(ShellLaunchState.Opened);
        stage.Advance(second);

        Assert.Equal([statusLine, "Banner"], stage.HeardLines);
        Assert.Equal("Shell opened for web", stage.Heard[1].Text);
        launch.End.SetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
    }

    [Fact]
    public async Task AShellThatOpensWithinThePauseSaysOnlyItsResult()
    {
        var (model, kit, stage) = Page();
        var launch = new Launch();

        var opened = await Start(model, kit, launch);
        stage.Advance(TimeSpan.FromMilliseconds(100));
        launch.Progress!.Report(ShellLaunchState.Opened);
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
        launch.End.SetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
    }

    // The review is a dialog, and it has just closed when the shell starts. The line waits for the dialog and its pause.
    [Fact]
    public async Task OpeningShellWaitsForAnOpenDialogAndIsSaidWhenItClosesIfTheShellStillStarts()
    {
        var (model, kit, stage) = Page();
        var launch = new Launch();
        stage.DialogIsOpen = true;

        var opened = await Start(model, kit, launch);
        stage.Advance(second);
        Assert.Empty(stage.Heard);

        stage.DialogIsOpen = false;
        var closedAt = stage.Elapsed;
        stage.Advance(second);

        Assert.Equal([statusLine], stage.HeardLines);
        Assert.True(stage.Heard[0].At >= closedAt);
        launch.End.SetResult(new(ShellLaunchState.NoBroker));
        await opened.Completion;
    }

    [Fact]
    public async Task AShellThatOpenedWhileADialogWasOpenIsNeverSpokenAsOpeningAfterwards()
    {
        var (model, kit, stage) = Page();
        var launch = new Launch();
        stage.DialogIsOpen = true;

        var opened = await Start(model, kit, launch);
        launch.Progress!.Report(ShellLaunchState.Opened);
        stage.DialogIsOpen = false;
        stage.Advance(second);

        Assert.DoesNotContain(statusLine, stage.HeardLines);
        launch.End.SetResult(new(ShellLaunchState.Ended));
        await opened.Completion;
    }

    [Fact]
    public async Task EachShellThatStartsIsSpokenAsOpeningOnce()
    {
        var (model, kit, stage) = Page();
        var first = new Launch();
        var firstShell = await Start(model, kit, first);
        stage.Advance(second);
        first.Progress!.Report(ShellLaunchState.Opened);
        stage.Advance(second);

        var next = new Launch();
        var nextShell = await Start(model, kit, next);
        stage.Advance(second);

        Assert.Equal([statusLine, "Banner", statusLine], stage.HeardLines);
        first.End.SetResult(new(ShellLaunchState.Ended));
        next.End.SetResult(new(ShellLaunchState.Ended));
        await Task.WhenAll(firstShell.Completion, nextShell.Completion);
    }
}
