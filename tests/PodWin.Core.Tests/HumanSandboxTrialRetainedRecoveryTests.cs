using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// CF-N9: qualification can now flip while a trial result is retained; recovery must not depend on it.
public sealed class HumanSandboxTrialRetainedRecoveryTests
{
    private const string clientVersion = "3.0.5";

    public static TheoryData<bool, string> Flips()
    {
        var data = new TheoryData<bool, string>();
        foreach (var presented in new[] { true, false })
            foreach (var flip in new[] { "rediscovery-unknown", "rediscovery-client", "failed", "timed-out", "stale", "invalidated" })
                data.Add(presented, flip);
        return data;
    }

    [Fact]
    public async Task RetainedTrialReceivesLiveAvailabilityNotificationsWithoutRefreshingDisplayedState()
    {
        RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);
        var state = new NativeRuntimeObservationState();
        AcceptObserved(state);
        var provider = Provider(() => environment, state);
        var manager = new Manager();
        var confirmation = new Confirmation();
        var trial = Trial(manager, provider, confirmation);
        var retained = new HumanSandboxTrialResultState();
        await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(trial, "registry.example/pod:latest", retained,
            () => false, (_, _) => Task.FromResult(true), CancellationToken.None);
        await trial.StopCommand.ExecuteAsync(null);
        var stable = (trial.Status, trial.HasError, trial.Result, trial.Sandbox);
        var recorder = new Recorder(trial);

        Change(recorder, () => state.AdvanceNativeObservationGeneration(), false);
        Change(recorder, () => AcceptObserved(state), true);
        Change(recorder, () => state.AdvanceNativeObservationGeneration(), false);
        environment = null;
        Change(recorder, () => state.Invalidate(), false);
        Change(recorder, () => state.AdvanceNativeObservationGeneration(), false);
        environment = new(clientVersion, clientVersion, []);
        Change(recorder, () => state.Accept(new(NativeRuntimeObservationStatus.TimedOut, state.Generation)), false);
        var stale = state.Generation - 1;
        Change(recorder, () => state.AdvanceNativeObservationGeneration(), false);
        Change(recorder, () => AcceptObserved(state, "3.0.4"), false);
        Change(recorder, () => state.Accept(new(NativeRuntimeObservationStatus.Failed, stale)), false, 0);
        Change(recorder, () => state.AdvanceNativeObservationGeneration(), false);
        Change(recorder, () => AcceptObserved(state), true);

        Assert.Equal(stable, (trial.Status, trial.HasError, trial.Result, trial.Sandbox));
        // The registry is read before the review, after the confirmation and by the stop.
        Assert.Equal((1, 3, 1, 1), (confirmation.Calls, manager.Lists, manager.Creates, manager.Executes));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AvailabilityCanDropDuringExecutionWithoutChangingTheRunResult(bool flip)
    {
        RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);
        var state = new NativeRuntimeObservationState();
        AcceptObserved(state);
        var manager = new Manager();
        var confirmation = new Confirmation();
        var trial = Trial(manager, Provider(() => environment, state), confirmation);
        var recorder = new Recorder(trial);
        manager.DuringExecute = () => { if (flip) state.Invalidate(); };

        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(trial, "reference",
            new(), () => false, (_, _) => Task.FromResult(true), CancellationToken.None);

        Assert.Equal(HumanSandboxTrialLaunchOutcome.Presented, outcome);
        Assert.False(trial.HasError);
        Assert.Equal(0, trial.Result!.ExitCode);
        Assert.True(trial.CanStop);
        Assert.Equal(flip, recorder.Values.Any(item => item.Name == nameof(trial.IsAvailable) &&
            !item.Value && item.IsBusy));
        await trial.StopCommand.ExecuteAsync(null);
        Assert.Equal((1, 3, 1, 1), (confirmation.Calls, manager.Lists, manager.Creates, manager.Executes));
    }

    [Fact]
    public async Task AvailabilitySubscriptionFollowsTheRunningAndRetainedLifetime()
    {
        var environment = new RuntimeEnvironment(clientVersion, clientVersion, []);
        var state = new NativeRuntimeObservationState();
        AcceptObserved(state);
        var provider = Provider(() => environment, state);
        var retained = new HumanSandboxTrialResultState();
        // Use a separate Manager per VM so a retained sandbox cannot make later runs look busy.
        var first = Trial(new Manager(), provider);
        var second = Trial(new Manager(), provider);
        var firstRecorder = new Recorder(first);
        var secondRecorder = new Recorder(second);

        await Run(first, retained);
        await Run(second, retained);
        firstRecorder.Clear();
        secondRecorder.Clear();
        state.AdvanceNativeObservationGeneration();
        Assert.Empty(firstRecorder.Availability);
        Assert.Equal(2, secondRecorder.Availability.Count);
        AcceptObserved(state);
        secondRecorder.Clear();

        using var cancellation = new CancellationTokenSource();
        var canceledManager = new Manager { DuringExecute = cancellation.Cancel };
        var canceled = Trial(canceledManager, provider);
        var canceledRecorder = new Recorder(canceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(canceled, "canceled", retained,
                () => false, (_, _) => Task.FromResult(true), cancellation.Token));
        Assert.Equal(1, canceledManager.Executes);
        Assert.True(retained.Contains(second));
        Assert.True(cancellation.IsCancellationRequested);
        canceledRecorder.Clear();
        state.AdvanceNativeObservationGeneration();
        Assert.Empty(canceledRecorder.Availability);
        Assert.Single(secondRecorder.Availability, item => item.Name == nameof(second.IsAvailable));
        Assert.Single(secondRecorder.Availability, item => item.Name == nameof(second.CanRun));
        Assert.Equal(1, secondRecorder.CanExecuteChanges);

        var blocked = Trial(new Manager(), provider);
        var blockedRecorder = new Recorder(blocked);
        Assert.Equal(HumanSandboxTrialLaunchOutcome.BlockedByDialog,
            await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(blocked, "blocked", retained,
                () => true, (_, _) => Task.FromResult(true), CancellationToken.None));
        state.AdvanceNativeObservationGeneration();
        Assert.Empty(blockedRecorder.Availability);
    }

    [Fact]
    public async Task AvailabilityRecoveryDoesNotRewriteARefusal()
    {
        var state = new NativeRuntimeObservationState();
        RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);
        var trial = Trial(new Manager(), Provider(() => environment, state));
        var retained = new HumanSandboxTrialResultState();
        await Run(trial, retained);
        var refusal = (trial.Status, trial.HasError);
        Assert.True(refusal.HasError);
        var recorder = new Recorder(trial);

        AcceptObserved(state);

        Assert.Equal(refusal, (trial.Status, trial.HasError));
        Assert.Contains(recorder.Values, item => item.Name == nameof(trial.IsAvailable) && item.Value);
        Assert.DoesNotContain(recorder.Values, item => item.Name is nameof(trial.Status) or nameof(trial.HasError));
    }

    [Theory, MemberData(nameof(Flips))]
    public async Task RetainedResultStaysRecoverableAndStoppableAfterQualificationFlips(bool presented, string flip)
    {
        RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);
        var state = new NativeRuntimeObservationState();
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation, new NativeRuntimeObservation(
            clientVersion, DateTimeOffset.UnixEpoch, RuntimeChannel.Direct, state.Generation, clientVersion)));
        var provider = new DiscoveredHumanSandboxTrialAvailability(
            () => environment, state, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, true);
        var manager = new Manager();
        var confirmation = new Confirmation();
        var trial = new HumanSandboxTrialViewModel(
            manager, new(new AgentSandboxSession(), new Dialogs(), new Inline()), LocalizationTests.English,
            PodWinChannelCapabilities.Direct, confirmation, provider)
        {
            SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
        };
        var retained = new HumanSandboxTrialResultState();
        await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            trial, "registry.example/pod:latest", retained, () => false,
            (_, _) => Task.FromResult(presented), CancellationToken.None);
        var (status, result, sandbox) = (trial.Status, trial.Result, trial.Sandbox);
        Assert.NotNull(result);
        Assert.True(trial.IsAvailable);

        switch (flip)
        {
            case "rediscovery-unknown": environment = null; break;
            case "rediscovery-client": environment = new("3.0.4", "3.0.4", []); break;
            case "failed": state.Accept(new(NativeRuntimeObservationStatus.Failed, state.Generation)); break;
            case "timed-out": state.Accept(new(NativeRuntimeObservationStatus.TimedOut, state.Generation)); break;
            case "stale": state.AdvanceNativeObservationGeneration(); break;
            default: state.Invalidate(); break;
        }

        Assert.False(trial.IsAvailable);
        Assert.False(trial.CanRun);
        Assert.True(trial.CanStop);
        Assert.True(trial.StopCommand.CanExecute(null));
        Assert.True(retained.HasTrial);
        Assert.True(retained.CanStop);
        Assert.True(await retained.OpenAsync((reopened, reference) =>
        {
            Assert.Same(trial, reopened);
            Assert.Equal("registry.example/pod:latest", reference);
            return Task.FromResult(true);
        }));
        Assert.Equal((status, result, sandbox), (trial.Status, trial.Result, trial.Sandbox));

        await trial.StopCommand.ExecuteAsync(null);

        Assert.Equal(1, manager.Kills);
        Assert.Equal(SandboxState.Stopped, trial.Sandbox!.State);
        Assert.Same(result, trial.Result);
        Assert.False(trial.CanStop);
        Assert.Equal((1, 3, 1, 1), (confirmation.Calls, manager.Lists, manager.Creates, manager.Executes));
    }

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public int Calls { get; private set; }

        public Task<HumanSandboxTrialProposal?> ConfirmAsync(HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Calls++;
            return Task.FromResult<HumanSandboxTrialProposal?>(proposal);
        }
    }

    private sealed class Manager : ISandboxManager, ISandboxUserOperations
    {
        private static readonly Guid id = Guid.Parse("abcdefab-cdef-cdef-cdef-abcdefabcdef");
        private SandboxInstance? snapshot;
        public event EventHandler? Changed { add { } remove { } }
        public int Creates { get; private set; }
        public int Executes { get; private set; }
        public int Kills { get; private set; }
        public int Lists { get; private set; }
        public Action? DuringExecute { get; set; }

        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) => throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            Lists++;
            return Task.FromResult(snapshot is null ? [] : ImmutableArray.Create(snapshot));
        }
        public Task KillAsync(Guid sandboxId, CancellationToken token)
        {
            Kills++;
            snapshot = new(id, "container", SandboxState.Stopped, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);
            return Task.CompletedTask;
        }
        public Task DestroyAsync(Guid sandboxId, CancellationToken token) => Task.CompletedTask;
        public async Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token)
        {
            Creates++;
            await using var lease = approval.Consume(SandboxOperation.Create, approval.Config, Guid.NewGuid(), [], token);
            return snapshot = new(id, "container", SandboxState.Running, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);
        }
        public async Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token)
        {
            Executes++;
            DuringExecute?.Invoke();
            await using var lease = approval.Consume(
                SandboxOperation.Execute, approval.Config, approval.Id!.Value, approval.Argv, token);
            return new(0, "NAME=PodWin", "", false);
        }
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Dialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class Inline : IAgentSandboxDispatcher
    { public bool TryEnqueue(Action action) { action(); return true; } }

    private static HumanSandboxTrialViewModel Trial(
        Manager manager, IHumanSandboxTrialAvailability availability, Confirmation? confirmation = null)
    {
        var consent = new AgentSandboxConsent(new AgentSandboxSession(), new Dialogs(), new Inline());
        return new HumanSandboxTrialViewModel(manager, consent, LocalizationTests.English,
            PodWinChannelCapabilities.Direct, confirmation ?? new(), availability)
        {
            SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", [])
        };
    }

    private static DiscoveredHumanSandboxTrialAvailability Provider(
        Func<RuntimeEnvironment?> environment, NativeRuntimeObservationState state) =>
        new(environment, state, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, true);

    private static void AcceptObserved(NativeRuntimeObservationState state, string client = clientVersion) =>
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation,
            new(clientVersion, DateTimeOffset.UnixEpoch, RuntimeChannel.Direct, state.Generation, client)));

    private static async Task Run(HumanSandboxTrialViewModel trial, HumanSandboxTrialResultState retained) =>
        await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(trial, "reference", retained,
            () => false, (_, _) => Task.FromResult(true), CancellationToken.None);

    private static void Change(Recorder recorder, Action change, bool available, int expected = 1)
    {
        recorder.Clear();
        change();
        Assert.Equal(expected * 2, recorder.Availability.Count);
        Assert.All(recorder.Availability, item => Assert.Equal(available, item.Value));
        Assert.DoesNotContain(recorder.Values, item =>
            item.Name is nameof(HumanSandboxTrialViewModel.CanStop) or
                nameof(HumanSandboxTrialViewModel.Status) or nameof(HumanSandboxTrialViewModel.HasError));
        Assert.Equal(expected, recorder.CanExecuteChanges);
    }

    private sealed class Recorder
    {
        private readonly HumanSandboxTrialViewModel trial;
        public List<(string Name, bool Value, bool IsBusy)> Values { get; } = [];
        public List<(string Name, bool Value, bool IsBusy)> Availability =>
            Values.Where(item => item.Name is nameof(trial.IsAvailable) or nameof(trial.CanRun)).ToList();
        public int CanExecuteChanges { get; private set; }
        public Recorder(HumanSandboxTrialViewModel trial)
        {
            this.trial = trial;
            trial.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(trial.IsAvailable) or nameof(trial.CanRun) or
                    nameof(trial.CanStop) or nameof(trial.Status) or nameof(trial.HasError))
                    Values.Add((e.PropertyName!, e.PropertyName switch
                    {
                        nameof(trial.IsAvailable) => trial.IsAvailable,
                        nameof(trial.CanRun) => trial.CanRun,
                        nameof(trial.CanStop) => trial.CanStop,
                        nameof(trial.HasError) => trial.HasError,
                        _ => false
                    }, trial.IsBusy));
            };
            trial.RunCommand.CanExecuteChanged += (_, _) => CanExecuteChanges++;
        }
        public void Clear() { Values.Clear(); CanExecuteChanges = 0; }
    }
}
