using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The two decisions of step 1 that the window must not take for itself. The window calls them in the order that the wiring tests pin.
public sealed class StarterPullRulesTests
{
    private static readonly RuntimeSession Chosen = new(29, "PodWin");

    private sealed class FakeRuntime(RuntimeSession target) : IOwnedSessionRuntime
    {
        public RuntimeSession Target { get; } = target;
        public Task<SessionState> ObserveAsync(CancellationToken cancellationToken) => Task.FromResult(SessionState.Stopped);
        public Task<SessionState> StartAsync(CancellationToken cancellationToken) => Task.FromResult(SessionState.Running);
        public Task<SessionState> TerminateAsync(CancellationToken cancellationToken) => Task.FromResult(SessionState.Stopped);
    }

    private static async Task<SessionLifecycle> Lifecycle(RuntimeSession target, SessionState state)
    {
        var lifecycle = new SessionLifecycle(new FakeRuntime(target));
        if (state == SessionState.Running)
            await lifecycle.StartAsync(target, CancellationToken.None);
        else if (state == SessionState.Stopped)
            await lifecycle.TerminateAsync(target, CancellationToken.None);
        Assert.Equal(state, lifecycle.State);
        return lifecycle;
    }

    private static readonly StarterPullResult Read = new(StarterPullStatus.Pulled, null, InventoryRefresh.Succeeded);

    // A pull that did not succeed leaves nothing to run: the list is not read, and step 2 has nothing to be made for.
    [Theory]
    [InlineData(OperationResult.Failed)]
    [InlineData(OperationResult.Canceled)]
    [InlineData(OperationResult.Unknown)]
    [InlineData(OperationResult.NeedsAttention)]
    [InlineData(OperationResult.NotStarted)]
    public async Task APullThatDidNotSucceedLeavesNothingToRunAndNeverReadsTheList(OperationResult pull)
    {
        var reads = 0;

        var result = await StarterPullRules.AfterPullAsync(pull, () =>
        {
            reads++;
            return Task.FromResult(Read);
        });

        Assert.Equal(0, reads);
        Assert.Same(StarterPullResult.NotCompleted, result);
    }

    // A result that is added to the enum later does not go on by default.
    [Fact]
    public async Task OnlyASucceededPullGoesOnAndAnyOtherResultStops()
    {
        foreach (var pull in Enum.GetValues<OperationResult>())
        {
            var reads = 0;

            var result = await StarterPullRules.AfterPullAsync(pull, () =>
            {
                reads++;
                return Task.FromResult(Read);
            });

            Assert.Equal(pull == OperationResult.Succeeded ? 1 : 0, reads);
            Assert.Equal(pull == OperationResult.Succeeded ? Read : StarterPullResult.NotCompleted, result);
        }
    }

    [Fact]
    public async Task ASucceededPullReadsTheListOnceAndReturnsWhatTheReadGave()
    {
        var reads = 0;
        var gave = new StarterPullResult(StarterPullStatus.Pulled, null, InventoryRefresh.Failed);

        var result = await StarterPullRules.AfterPullAsync(OperationResult.Succeeded, () =>
        {
            reads++;
            return Task.FromResult(gave);
        });

        Assert.Equal(1, reads);
        Assert.Same(gave, result);
    }

    [Fact]
    public async Task TheChosenOwnerIsRunningOnlyWhileItIsRunningAndStillTheConnectedOne()
    {
        var running = await Lifecycle(Chosen, SessionState.Running);

        Assert.True(StarterPullRules.IsChosenOwnerRunning(running, Chosen, Chosen));
        Assert.True(StarterPullRules.IsChosenOwnerRunning(running, Chosen, new RuntimeSession(29, "PodWin")));
    }

    [Fact]
    public async Task AnOwnerThatIsNotRunningIsNeverTheChosenOne()
    {
        Assert.False(StarterPullRules.IsChosenOwnerRunning(await Lifecycle(Chosen, SessionState.Stopped), Chosen, Chosen));
        Assert.False(StarterPullRules.IsChosenOwnerRunning(await Lifecycle(Chosen, SessionState.Unknown), Chosen, Chosen));
        Assert.False(StarterPullRules.IsChosenOwnerRunning(null, Chosen, Chosen));
    }

    // The session that the window is connected to is the third thing that has to match: the owner can run while the window has
    // moved to another session or to none.
    [Fact]
    public async Task ARunningOwnerOfAnotherSessionThanTheConnectedOneIsNotTheChosenOne()
    {
        var running = await Lifecycle(Chosen, SessionState.Running);

        Assert.False(StarterPullRules.IsChosenOwnerRunning(running, Chosen, null));
        Assert.False(StarterPullRules.IsChosenOwnerRunning(running, Chosen, new RuntimeSession(30, "PodWin")));
        Assert.False(StarterPullRules.IsChosenOwnerRunning(running, Chosen, new RuntimeSession(29, "podwin")));
    }

    // The person chose one session; another running owner is not the one that the consent was for.
    [Fact]
    public async Task ARunningOwnerThatIsNotTheSessionThatThePersonChoseIsNotTheChosenOne()
    {
        var other = new RuntimeSession(30, "PodWin Other");
        var running = await Lifecycle(other, SessionState.Running);

        Assert.False(StarterPullRules.IsChosenOwnerRunning(running, Chosen, other));
        Assert.False(StarterPullRules.IsChosenOwnerRunning(running, Chosen, Chosen));
    }
}
