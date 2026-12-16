using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The App composes the flow through ContainerRunComposition and passes ownedSession.RunContainerAsync as
// the Run port. These tests drive that same composition against the real OwnedSessionService.
public sealed class ContainerRunCompositionTests
{
    private static readonly AsyncLocal<bool> onUi = new();

    private static readonly Inventory inventory = new([], [ContainerRunFlowTests.image], DateTimeOffset.UtcNow);

    private sealed class FakeUi : IRunUiThread
    {
        private int invocations;
        public int FailOnInvocation { get; init; }
        public List<string> Payloads { get; } = [];

        public Task<T> InvokeAsync<T>(Func<Task<T>> work)
        {
            var number = Interlocked.Increment(ref invocations);
            lock (Payloads) Payloads.Add(typeof(T).Name);
            if (number == FailOnInvocation)
                return Task.FromException<T>(new InvalidOperationException("The UI thread is unavailable."));
            return Task.Run(async () =>
            {
                onUi.Value = true;
                try { return await work(); }
                finally { onUi.Value = false; }
            });
        }
    }

    private sealed class Host(ContainerRunFlowTests.OwnedFixture owned, ContainerRunViewModel model)
    {
        public bool OwnerReady { get; set; } = true;
        public int ConfirmCalls { get; private set; }
        public bool? ConfirmOnUi { get; private set; }
        public bool? RefreshOnUi { get; private set; }
        public bool? InspectOnUi { get; private set; }
        public Func<ConsentContent, CancellationToken, Task<bool>> Confirm { get; set; } =
            (_, _) => Task.FromResult(true);
        public Func<RuntimeSession, CancellationToken, Task<Inventory>> ReadInventory { get; set; } =
            (_, _) => Task.FromResult(inventory);
        public Func<OrdinaryContainerRunPlan, OrdinaryContainerRunPlan?, RuntimeSession?, CancellationToken,
            Task<OrdinaryContainerRunResult>> Run { get; set; } = owned.Service.RunContainerAsync;

        public ContainerRunHostPorts Ports => new(
            () => OwnerReady &&
                owned.Service.Lifecycle is { State: SessionState.Running } lifecycle &&
                lifecycle.Target == model.Target,
            (content, token) =>
            {
                ConfirmCalls++;
                ConfirmOnUi = onUi.Value;
                return Confirm(content, token);
            },
            ReadInventory,
            Run,
            token =>
            {
                RefreshOnUi = onUi.Value;
                return Task.FromResult(inventory);
            },
            (_, _) =>
            {
                InspectOnUi = onUi.Value;
                return Task.FromResult<ContainerInspect?>(null);
            });
    }

    [Fact]
    public async Task ConfirmedRunReachesTheOwnerExactlyOnceWithTheConfirmedPlanAndTarget()
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel(port: true);
        var host = new Host(owned, model);

        var flow = await ContainerRunComposition.RunAsync(
            new ContainerRunFlow(), model, host.Ports, new FakeUi(), default);

        Assert.Equal(ContainerRunFlowStatus.Completed, flow.Status);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, flow.Result!.Outcome);
        Assert.Equal(1, owned.RunCalls);
        Assert.NotNull(model.ConfirmedPlan);
        Assert.Equal(model.ConfirmedPlan, owned.LastPlan);
        Assert.Equal(model.Target, owned.LastPlan!.Target);
        Assert.Equal(ContainerRunPostRun.Refreshed, flow.PostRun);
    }

    [Theory]
    [InlineData("not-ready", ContainerRunFlowStatus.Completed)]
    [InlineData("declined", ContainerRunFlowStatus.ConsentCanceled)]
    [InlineData("canceled", ContainerRunFlowStatus.Completed)]
    [InlineData("confirm-throws", ContainerRunFlowStatus.Completed)]
    [InlineData("edited-during-review", ContainerRunFlowStatus.Completed)]
    [InlineData("image-changed", ContainerRunFlowStatus.Completed)]
    [InlineData("target-changed", ContainerRunFlowStatus.Completed)]
    public async Task EveryRefusalOrCancelPathReachesTheOwnerZeroTimes(string path, ContainerRunFlowStatus status)
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel();
        var host = new Host(owned, model);
        switch (path)
        {
            case "not-ready": host.OwnerReady = false; break;
            case "declined": host.Confirm = (_, _) => Task.FromResult(false); break;
            case "canceled": host.Confirm = (_, token) => Task.FromException<bool>(new OperationCanceledException(token)); break;
            case "confirm-throws": host.Confirm = (_, _) => Task.FromException<bool>(new InvalidOperationException()); break;
            case "edited-during-review": host.Confirm = (_, _) => { model.Name = "edited"; return Task.FromResult(true); }; break;
            case "image-changed": host.ReadInventory = (_, _) => Task.FromResult(new Inventory([], [], DateTimeOffset.UtcNow)); break;
            case "target-changed":
                host.ReadInventory = (_, _) => { owned.ChangeLifecycleTarget(); return Task.FromResult(inventory); };
                break;
        }

        var flow = await ContainerRunComposition.RunAsync(
            new ContainerRunFlow(), model, host.Ports, new FakeUi(), default);

        Assert.Equal(status, flow.Status);
        Assert.Equal(0, owned.RunCalls);
        Assert.Null(owned.LastPlan);
        if (status == ContainerRunFlowStatus.Completed)
            Assert.NotEqual(OrdinaryContainerRunOutcome.Running, flow.Result!.Outcome);
    }

    [Fact]
    public async Task ABusyFlowShowsNoSecondReviewAndCausesNoSecondOwnerCall()
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel();
        var host = new Host(owned, model);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Confirm = (_, _) => release.Task;
        var shared = new ContainerRunFlow();
        var ui = new FakeUi();

        var first = ContainerRunComposition.RunAsync(shared, model, host.Ports, ui, default);
        var second = await ContainerRunComposition.RunAsync(shared, model, host.Ports, ui, default);
        release.SetResult(true);
        var completed = await first;

        Assert.Equal(ContainerRunFlowStatus.Busy, second.Status);
        Assert.Equal(1, host.ConfirmCalls);
        Assert.Equal(ContainerRunFlowStatus.Completed, completed.Status);
        Assert.Equal(1, owned.RunCalls);
    }

    [Fact]
    public async Task ExceptionAfterDispatchIsUnknownAndNeverNotStarted()
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel();
        var host = new Host(owned, model)
        {
            Run = (_, _, _, _) => Task.FromException<OrdinaryContainerRunResult>(new IOException("lost"))
        };

        var flow = await ContainerRunComposition.RunAsync(
            new ContainerRunFlow(), model, host.Ports, new FakeUi(), default);

        Assert.Equal(ContainerRunFlowStatus.Completed, flow.Status);
        Assert.Equal(OrdinaryContainerRunOutcome.Unknown, flow.Result!.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.SessionLost, flow.Result.Failure);
        Assert.Equal(ContainerRunPostRun.NotAttempted, flow.PostRun);
    }

    [Theory]
    [InlineData("confirm")]
    [InlineData("read")]
    public async Task ExceptionBeforeDispatchIsNotStarted(string where)
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel();
        var host = new Host(owned, model);
        if (where == "confirm")
            host.Confirm = (_, _) => throw new InvalidOperationException("boom");
        else
            host.ReadInventory = (_, _) => throw new IOException("boom");

        var flow = await ContainerRunComposition.RunAsync(
            new ContainerRunFlow(), model, host.Ports, new FakeUi(), default);

        Assert.Equal(OrdinaryContainerRunOutcome.NotStarted, flow.Result!.Outcome);
        Assert.Equal(0, owned.RunCalls);
    }

    [Theory]
    [InlineData(2, ContainerRunPostRun.RefreshFailed)]
    [InlineData(3, ContainerRunPostRun.Refreshed)]
    public async Task ACapturedResultSurvivesAFailureAfterCapture(int failingUiCall, ContainerRunPostRun postRun)
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel();
        var host = new Host(owned, model);

        var flow = await ContainerRunComposition.RunAsync(
            new ContainerRunFlow(), model, host.Ports, new FakeUi { FailOnInvocation = failingUiCall }, default);

        Assert.Equal(OrdinaryContainerRunOutcome.Running, flow.Result!.Outcome);
        Assert.Equal(1, owned.RunCalls);
        Assert.Equal(postRun, flow.PostRun);
    }

    [Fact]
    public async Task PortsThatTouchUiStateRunOnTheUiThreadAndTheResultIsMarshaledLast()
    {
        await using var owned = await ContainerRunFlowTests.OwnedFixture.CreateAsync();
        var model = ContainerRunFlowTests.CreateModel(port: true);
        var host = new Host(owned, model);
        var ui = new FakeUi();

        await ContainerRunComposition.RunAsync(new ContainerRunFlow(), model, host.Ports, ui, default);

        Assert.True(host.ConfirmOnUi);
        Assert.True(host.RefreshOnUi);
        Assert.True(host.InspectOnUi);
        Assert.Equal(
            [nameof(Boolean), nameof(Inventory), nameof(ContainerInspect), nameof(ContainerRunFlowResult)],
            ui.Payloads);
    }
}
