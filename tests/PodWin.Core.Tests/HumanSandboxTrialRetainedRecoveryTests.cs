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

    [Theory, MemberData(nameof(Flips))]
    public async Task RetainedResultStaysRecoverableAndStoppableAfterQualificationFlips(bool presented, string flip)
    {
        RuntimeEnvironment? environment = new(clientVersion, clientVersion, []);
        var state = new NativeRuntimeObservationState();
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation, new NativeRuntimeObservation(
            clientVersion, DateTimeOffset.UnixEpoch, RuntimeChannel.Direct, state.Generation, clientVersion)));
        var provider = new DiscoveredHumanSandboxTrialAvailability(
            () => environment, state, "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct, true);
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
        Assert.Equal((1, 2, 1, 1), (confirmation.Calls, manager.Lists, manager.Creates, manager.Executes));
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
}
