using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionLifecycleViewModelTests
{
    private static readonly RuntimeSession target = new(7, "PodWin owned & exact");

    [Fact]
    public async Task CancelingObserveIssuesNoRuntimeCommands()
    {
        var actions = new FakeActions(target) { State = SessionState.Running };
        var viewModel = CreateViewModel(actions);

        var observed = await viewModel.ObserveAsync(target, false, default);

        Assert.Empty(actions.Calls);
        Assert.Equal(SessionState.Running, observed);
        Assert.Equal(SessionState.Running, viewModel.State);
    }

    [Fact]
    public async Task ConfirmedObservationRunsOnceForTheExactTargetWithConsent()
    {
        var actions = new FakeActions(target) { ObservationResult = SessionState.Running };
        var viewModel = CreateViewModel(actions);

        Assert.Equal(SessionState.Running, await viewModel.ObserveAsync(target, true, default));

        Assert.Equal([new Call("observe", target, true)], actions.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCanceledObservationNeverLeavesRunningDisplayed(bool canceled)
    {
        var actions = new FakeActions(target) { State = SessionState.Running };
        actions.Failure = canceled ? new OperationCanceledException() : new IOException("read failed");
        var viewModel = CreateViewModel(actions);

        if (canceled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => viewModel.ObserveAsync(target, true, default));
        else
            await Assert.ThrowsAsync<IOException>(() => viewModel.ObserveAsync(target, true, default));

        Assert.Equal(SessionState.Unknown, viewModel.State);
        Assert.Equal([new Call("observe", target, true)], actions.Calls);
    }

    [Fact]
    public async Task MissingOrChangedTargetNeverFallsBackToDefault()
    {
        var actions = new FakeActions(null);
        var viewModel = CreateViewModel(actions);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            viewModel.ObserveAsync(new(0, "default"), true, default));
        Assert.Empty(actions.Calls);
    }

    [Fact]
    public void ConfirmationAndStatusTextIdentifyTheExactSession()
    {
        var viewModel = new SessionLifecycleViewModel(
            new FakeActions(target), LocalizationTests.English);

        Assert.Contains(target.Name, viewModel.StatusText);
        Assert.Contains($"ID {target.Id}", viewModel.StatusText);
        Assert.Contains(target.Name, viewModel.ObserveTitle(target));
        Assert.Contains($"ID {target.Id}", viewModel.ObserveTitle(target));
        Assert.Contains("may start its VM", viewModel.ObserveMessage(target));
    }

    [Fact]
    public void AppServicesDelegatesTheSessionGraphToTheSeamThatCompositionTestsResolve()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "AppServices.cs"));

        Assert.Contains("services.AddSessionServices();", source);
        Assert.DoesNotContain("services.AddSingleton<SessionLaunchFlowViewModel>();", source);
        Assert.DoesNotContain("services.AddSingleton<OwnedSessionService>();", source);
    }

    private static SessionLifecycleViewModel CreateViewModel(FakeActions actions) =>
        new(actions, new ResourceStrings(key => key));

    private sealed record Call(string Name, RuntimeSession? Target, bool HasConsent);

    private sealed class FakeActions(RuntimeSession? target) : ISessionLifecycleActions
    {
        public RuntimeSession? Target { get; set; } = target;
        public SessionState State { get; set; } = SessionState.Unknown;
        public SessionState ObservationResult { get; init; } = SessionState.Unknown;
        public Exception? Failure { get; set; }
        public List<Call> Calls { get; } = [];

        public Task<SessionState> ObserveAsync(
            RuntimeSession? confirmedTarget, bool hasExplicitConsent, CancellationToken cancellationToken)
        {
            Calls.Add(new("observe", confirmedTarget, hasExplicitConsent));
            if (Failure is not null)
                return Task.FromException<SessionState>(Failure);
            State = ObservationResult;
            return Task.FromResult(State);
        }

    }
}
