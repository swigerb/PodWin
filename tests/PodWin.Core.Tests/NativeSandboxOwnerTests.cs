using System.Collections.Immutable;
using System.Net;
using System.Text;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.Core.Tests.Egress;

namespace PodWin.Core.Tests;

public class NativeSandboxOwnerTests
{
    private static SandboxConfig Config(params string[] hosts) =>
        new("mcr.microsoft.com/cbl-mariner/base-core:2.0", new NetworkPolicy(hosts), new SandboxLimits());

    [Fact]
    public async Task CreatePullsCreatesWithNetworkDisabledStartsAndReturnsTheObservedId()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);

        var id = await owner.CreateContainerAsync(Config(), CancellationToken.None);

        Assert.Equal("c1", id);
        Assert.Equal("mcr.microsoft.com/cbl-mariner/base-core:2.0", Assert.Single(session.PullCalls));
        Assert.Single(session.CreateCalls);
        Assert.True(session.CreateCalls[0].NetworkDisabled);
        Assert.Equal(SessionState.Running, owner.ObserveState());
    }

    [Fact]
    public async Task CreateWithEgressStartsRelayBeforeReturning()
    {
        var trace = new List<string>();
        FakeRelayProcess? relay = null;
        var container = new FakeContainer();
        container.OnStart = () =>
        {
            trace.Add("container:start");
            container.IsRunning = true;
        };
        container.OnRelay = argv =>
        {
            relay = new FakeRelayProcess(argv, trace);
            return relay;
        };
        var session = new FakeSession { NextContainer = container };
        var owner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(session));
        await using var egress = Lease();

        string id = await owner.CreateContainerAsync(
            Config("example.test"), egress, CancellationToken.None);

        Assert.Equal("c1", id);
        Assert.Equal(["container:start", "relay:start"], trace);
        Assert.Equal(SandboxNetworkState.Active, egress.Status.State);
        Assert.Single(container.RelayArgvCalls);
        Assert.Equal(
            RelayScripts.Argv(1,
                ushort.Parse(
                    container.RelayArgvCalls[0][^1],
                    System.Globalization.CultureInfo.InvariantCulture)),
            container.RelayArgvCalls[0]);
        Assert.True(session.CreateCalls[0].NetworkDisabled);
    }

    [Fact]
    public async Task RelayStartFailureDeletesTheContainerAndFaultsTheLease()
    {
        var container = new FakeContainer
        {
            OnRelay = _ =>
                throw new SandboxCapabilityUnavailableException("relay unavailable")
        };
        var owner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(new FakeSession { NextContainer = container }));
        await using var egress = Lease();

        var exception = await Assert.ThrowsAsync<SandboxEgressUnavailableException>(
            () => owner.CreateContainerAsync(
                Config("example.test"), egress, CancellationToken.None));

        Assert.Equal(
            SandboxEgressFailure.CapabilityUnavailable, exception.Failure);
        Assert.Equal([true], container.DeleteCalls);
        Assert.True(container.Disposed);
        Assert.Equal(SandboxNetworkState.Failed, egress.Status.State);
    }

    [Fact]
    public async Task AttachStartsRelayInTheRetainedContainer()
    {
        var container = new FakeContainer
        {
            OnRelay = argv => new FakeRelayProcess(argv)
        };
        var raw = new NativeSandboxOwner(
            new FakeSession { NextContainer = container });
        var owner = Assert.IsAssignableFrom<ISandboxEgressOwner>(raw);
        await raw.CreateContainerAsync(Config(), CancellationToken.None);
        await using var egress = new SandboxEgressLease(
            new NetworkPolicy([]), new EgressServices(
                new Resolver(), new Connector(), new LocalAddresses(),
                TimeProvider.System));
        Assert.True(egress.TryAdd("example.test"));

        await owner.AttachEgressAsync(
            "c1", egress, CancellationToken.None);

        Assert.Equal(SandboxNetworkState.Active, egress.Status.State);
        Assert.Single(container.RelayArgvCalls);
        Assert.Empty(container.DeleteCalls);
    }

    [Fact]
    public async Task CreateRefusesASecondContainer()
    {
        var session = new FakeSession { NextContainer = new FakeContainer() };
        var owner = new NativeSandboxOwner(session);

        await owner.CreateContainerAsync(Config(), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.CreateContainerAsync(Config(), CancellationToken.None));

        Assert.Single(session.CreateCalls);
    }

    [Fact]
    public async Task CreateHonorsCancellationBeforeAnyNativeCall()
    {
        var session = new FakeSession();
        var owner = new NativeSandboxOwner(session);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => owner.CreateContainerAsync(Config(), cts.Token));

        Assert.Empty(session.PullCalls);
    }

    [Fact]
    public async Task CreateDeletesAndDisposesWhenStartFails()
    {
        var container = new FakeContainer { OnStart = () => throw new InvalidOperationException() };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);

        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.CreateContainerAsync(Config(), CancellationToken.None));

        Assert.Equal(new List<bool> { true }, container.DeleteCalls);
        Assert.True(container.Disposed);
        Assert.Equal(SessionState.Unknown, owner.ObserveState());

        // A later create is allowed (no "already exists").
        session.NextContainer = new FakeContainer();
        Assert.Equal("c1", await owner.CreateContainerAsync(Config(), CancellationToken.None));
    }

    [Fact]
    public async Task CreateDeletesWhenTheContainerIsNotObservedRunning()
    {
        var container = new FakeContainer { OnStart = () => { } };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);

        await Assert.ThrowsAsync<IOException>(() => owner.CreateContainerAsync(Config(), CancellationToken.None));

        Assert.Equal(new List<bool> { true }, container.DeleteCalls);
        Assert.True(container.Disposed);
    }

    [Fact]
    public async Task CreateReturnsBeforeNativeWorkCompletes()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        var gate = new ManualResetEventSlim(false);
        session.OnPull = token =>
        {
            gate.Wait(token);
            return Task.CompletedTask;
        };

        var task = owner.CreateContainerAsync(Config(), CancellationToken.None);
        Assert.False(task.IsCompleted);
        gate.Set();

        Assert.Equal("c1", await task);
    }

    [Fact]
    public async Task CreateCancelsAnInFlightPullAndCreatesNothing()
    {
        var pullStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new FakeSession
        {
            OnPull = async token =>
            {
                pullStarted.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
        };
        var owner = new NativeSandboxOwner(session);
        using var cts = new CancellationTokenSource();

        var create = owner.CreateContainerAsync(Config(), cts.Token);
        await pullStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(session.CreateCalls);

        // A canceled pull must not leave the owner stuck in its creating state.
        session.OnPull = null;
        session.NextContainer = new FakeContainer();
        Assert.Equal("c1", await owner.CreateContainerAsync(Config(), CancellationToken.None));
    }

    [Fact]
    public async Task ObserveStateIsRunningOnlyForARetainedRunningContainer()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        var terminatedCount = 0;
        owner.Terminated += () => terminatedCount++;

        Assert.Equal(SessionState.Unknown, owner.ObserveState());
        await owner.CreateContainerAsync(Config(), CancellationToken.None);
        Assert.Equal(SessionState.Running, owner.ObserveState());
        container.IsRunning = false;
        Assert.Equal(SessionState.Unknown, owner.ObserveState());
        container.IsRunning = true;
        session.RaiseTerminated();
        Assert.Equal(SessionState.Unknown, owner.ObserveState());
        Assert.Equal(1, terminatedCount);
    }

    [Fact]
    public async Task ExecuteRunsTheCommandInTheRetainedContainer()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        var result = await owner.ExecuteAsync("c1", ImmutableArray.Create("echo", "ok"), new SandboxLimits(), CancellationToken.None);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("ok", result.StandardOutput);
    }

    [Fact]
    public async Task ExecuteRefusesAnUnknownContainerId()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);

        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync("other", ImmutableArray.Create("echo"), new SandboxLimits(), CancellationToken.None));

        await owner.CreateContainerAsync(Config(), CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.ExecuteAsync("other", ImmutableArray.Create("echo"), new SandboxLimits(), CancellationToken.None));

        Assert.Equal(0, container.CreateProcessCalls);
    }

    [Fact]
    public async Task ExecPassesEnvironmentOnlyWhenEgressIsActive()
    {
        var denyAllContainer = new FakeContainer();
        var denyAll = new NativeSandboxOwner(
            new FakeSession { NextContainer = denyAllContainer });
        await denyAll.CreateContainerAsync(
            Config(), CancellationToken.None);
        await denyAll.ExecuteAsync(
            "c1", ["echo", "ok"], new SandboxLimits(),
            CancellationToken.None);
        Assert.Empty(denyAllContainer.Environments);

        var activeContainer = new FakeContainer
        {
            OnRelay = argv => new FakeRelayProcess(argv)
        };
        var active = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(
                new FakeSession { NextContainer = activeContainer }));
        await using var egress = Lease();
        await active.CreateContainerAsync(
            Config("example.test"), egress, CancellationToken.None);
        await ((ISandboxSessionOwner)active).ExecuteAsync(
            "c1", ["echo", "ok"], new SandboxLimits(),
            CancellationToken.None);

        Assert.Same(
            egress.ExecEnvironment,
            Assert.Single(activeContainer.Environments));
    }

    // Found with WSLc 3.1.0 on a real PC. The SDK answers a thread of another kind than the one that created the container with
    // RPC_E_WRONG_THREAD, even when it is only asked for the ID. Kill Switch asks from the thread of the window, so it failed, and
    // the sandbox kept running. The thread of this test is no pool thread, like the window's.
    [Theory]
    [InlineData("kill")]
    [InlineData("destroy")]
    [InlineData("execute")]
    [InlineData("attach")]
    public async Task ARequestFromTheWindowNeverCallsTheContainerOnTheThreadOfTheWindow(string request)
    {
        var container = new FakeContainer { OnRelay = argv => new FakeRelayProcess(argv) };
        var owner = new NativeSandboxOwner(new FakeSession { NextContainer = container });
        await owner.CreateContainerAsync(Config(), CancellationToken.None);
        await using var egress = new SandboxEgressLease(new NetworkPolicy([]), new EgressServices(
            new Resolver(), new Connector(), new LocalAddresses(), TimeProvider.System));
        Assert.True(egress.TryAdd("example.test"));
        container.BeforeCall = () =>
        {
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
            if (!Thread.CurrentThread.IsThreadPoolThread)
                throw new System.Runtime.InteropServices.COMException(
                    "The application called an interface that was marshalled for a different thread.", unchecked((int)0x8001010E));
#pragma warning restore CA2201
        };

        var asked = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new Thread(() =>
        {
            try
            {
                asked.SetResult(request switch
                {
                    "kill" => owner.KillAsync("c1", CancellationToken.None),
                    "destroy" => owner.DestroyAsync("c1", CancellationToken.None),
                    "execute" => owner.ExecuteAsync("c1", ["echo", "ok"], new SandboxLimits(), CancellationToken.None),
                    _ => ((ISandboxEgressOwner)owner).AttachEgressAsync("c1", egress, CancellationToken.None)
                });
            }
            catch (Exception exception)
            {
                asked.SetException(exception);
            }
        });
        window.Start();
        await await asked.Task;

        Assert.Equal(request is "kill" or "destroy", container.StopCalls is [SandboxNativeSignal.Kill]);
        Assert.Equal(request == "destroy", container.DeleteCalls is [true]);
        Assert.Equal(request == "execute", container.CreateProcessCalls > 0);
        Assert.Equal(request == "attach", container.RelayArgvCalls.Count == 1);
    }

    [Fact]
    public async Task KillStopsWithSigkillAndConfirms()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await owner.KillAsync("c1", CancellationToken.None);

        Assert.Equal(new List<SandboxNativeSignal> { SandboxNativeSignal.Kill }, container.StopCalls);
        Assert.Empty(container.DeleteCalls);
        Assert.False(container.Disposed);
    }

    [Fact]
    public async Task KillThrowsWhenTheContainerStillRuns()
    {
        var container = new FakeContainer { OnStop = () => { } };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => owner.KillAsync("c1", CancellationToken.None));
    }

    // "Not running" is no proof. WSLc has an answer for "I can't tell", and an emergency stop may not take that for a stop.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KillThrowsWhenWslcCannotTellWhetherTheContainerEnded(bool stopFails)
    {
        var container = new FakeContainer();
        container.OnStop = () =>
        {
            container.IsRunning = false;
            container.StateIsUnknown = true;
            if (stopFails)
                throw new IOException("The stop failed.");
        };
        var owner = new NativeSandboxOwner(new FakeSession { NextContainer = container });
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => owner.KillAsync("c1", CancellationToken.None));
    }

    [Fact]
    public async Task KillToleratesAStopFailureWhenAlreadyStopped()
    {
        var container = new FakeContainer();
        container.OnStop = () => { container.IsRunning = false; throw new InvalidOperationException(); };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await owner.KillAsync("c1", CancellationToken.None);
    }

    [Fact]
    public async Task KillStartsTeardownBeforeStop()
    {
        FakeRelayProcess? relay = null;
        var trace = new List<string>();
        var container = new FakeContainer
        {
            OnRelay = argv => relay = new FakeRelayProcess(
                argv, trace, exitWhenInputDisposed: false)
        };
        var owner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(new FakeSession { NextContainer = container }));
        await using var egress = Lease();
        await owner.CreateContainerAsync(
            Config("example.test"), egress, CancellationToken.None);
        container.OnStop = () =>
        {
            trace.Add("container:stop");
            Assert.Equal(
                EgressShutdownReason.SandboxStopped, egress.ShutdownReason);
            Assert.Equal(1, relay!.InputDisposeCount);
            container.IsRunning = false;
            relay.Exit(137);
        };

        await ((ISandboxSessionOwner)owner).KillAsync(
            "c1", CancellationToken.None);

        Assert.True(
            trace.IndexOf("container:start") <
            trace.IndexOf("container:stop"));
        Assert.Equal(
            EgressShutdownReason.SandboxStopped, egress.ShutdownReason);
    }

    [Fact]
    public async Task KillPropagatesAStopFailureWhileRunning()
    {
        var container = new FakeContainer { OnStop = () => throw new InvalidOperationException() };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.KillAsync("c1", CancellationToken.None));
    }

    [Fact]
    public async Task DestroyDeletesWithForceAndReleasesTheContainer()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await owner.DestroyAsync("c1", CancellationToken.None);

        Assert.Equal(new List<bool> { true }, container.DeleteCalls);
        Assert.True(container.Disposed);
        Assert.Equal(SessionState.Unknown, owner.ObserveState());
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.DestroyAsync("c1", CancellationToken.None));
    }

    [Fact]
    public async Task DestroyFailureKeepsTheContainerRetained()
    {
        var container = new FakeContainer { OnStop = () => { }, DeleteThrows = () => new IOException() };
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => owner.DestroyAsync("c1", CancellationToken.None));

        Assert.False(container.Disposed);
        Assert.Equal(SessionState.Running, owner.ObserveState());
    }

    [Fact]
    public async Task DisposeReleasesHandlesWithoutDeleting()
    {
        var container = new FakeContainer();
        var session = new FakeSession { NextContainer = container };
        var owner = new NativeSandboxOwner(session);
        await owner.CreateContainerAsync(Config(), CancellationToken.None);
        var terminatedCount = 0;
        owner.Terminated += () => terminatedCount++;

        owner.Dispose();

        Assert.Empty(container.DeleteCalls);
        Assert.True(container.Disposed);
        Assert.True(session.Disposed);
        session.RaiseTerminated();
        Assert.Equal(0, terminatedCount);
        owner.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => owner.CreateContainerAsync(Config(), CancellationToken.None));
    }

    [Fact]
    public async Task DestroyAndTerminatedAndDisposeTearDownFirst()
    {
        var destroyContainer = new FakeContainer
        {
            OnRelay = argv => new FakeRelayProcess(argv)
        };
        var destroyOwner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(
                new FakeSession { NextContainer = destroyContainer }));
        await using var destroyed = Lease();
        await destroyOwner.CreateContainerAsync(
            Config("example.test"), destroyed, CancellationToken.None);
        destroyContainer.OnStop = () =>
        {
            Assert.Equal(
                EgressShutdownReason.SandboxDestroyed, destroyed.ShutdownReason);
            destroyContainer.IsRunning = false;
        };

        await ((ISandboxSessionOwner)destroyOwner).DestroyAsync(
            "c1", CancellationToken.None);
        Assert.True(destroyContainer.Disposed);

        var terminatedSession = new FakeSession
        {
            NextContainer = new FakeContainer
            {
                OnRelay = argv => new FakeRelayProcess(argv)
            }
        };
        var terminatedOwner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(terminatedSession));
        await using var terminated = Lease();
        await terminatedOwner.CreateContainerAsync(
            Config("example.test"), terminated, CancellationToken.None);
        terminatedSession.RaiseTerminated();
        Assert.Equal(
            EgressShutdownReason.SessionTerminated, terminated.ShutdownReason);

        var disposedContainer = new FakeContainer
        {
            OnRelay = argv => new FakeRelayProcess(
                argv, exitWhenInputDisposed: false)
        };
        var disposedOwner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            new NativeSandboxOwner(
                new FakeSession { NextContainer = disposedContainer }));
        await using var disposed = Lease();
        await disposedOwner.CreateContainerAsync(
            Config("example.test"), disposed, CancellationToken.None);
        ((ISandboxSessionOwner)disposedOwner).Dispose();
        Assert.Equal(
            EgressShutdownReason.OwnerDisposed, disposed.ShutdownReason);
        Assert.True(disposedContainer.Disposed);
    }

    [Fact]
    public async Task OperationTrackedOwnerForwardsEgress()
    {
        FakeRelayProcess? relay = null;
        var native = new NativeSandboxOwner(new FakeSession
        {
            NextContainer = new FakeContainer
            {
                OnRelay = argv => relay = new FakeRelayProcess(argv)
            }
        });
        bool released = false;
        await using var ownerLease = new OwnedSandboxOwnerLease(
            native, new RuntimeSession(1, "owned"), _ => released = true,
            () => false);
        var owner = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            ownerLease.Owner);
        await using var egress = Lease();

        await owner.CreateContainerAsync(
            Config("example.test"), egress, CancellationToken.None);

        Assert.NotNull(relay);
        Assert.Equal(SandboxNetworkState.Active, egress.Status.State);
        await owner.AttachEgressAsync("c1", egress, CancellationToken.None);
        Assert.Equal(1, relay!.RelayCalls);
        await ownerLease.DisposeAsync();
        Assert.True(released);
        native.Dispose();

        await using var plainLease = new OwnedSandboxOwnerLease(
            new PlainOwner(), new RuntimeSession(2, "plain"), _ => { },
            () => false);
        var plain = Assert.IsAssignableFrom<ISandboxEgressOwner>(
            plainLease.Owner);
        await using var unavailable = Lease();
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => plain.CreateContainerAsync(
                Config("example.test"), unavailable, CancellationToken.None));
    }

    private static SandboxEgressLease Lease() =>
        new(new NetworkPolicy(["example.test"]), new EgressServices(
            new Resolver(), new Connector(), new LocalAddresses(),
            TimeProvider.System));

    private static string RepoFile(params string[] segments)
    {
        string relative = Path.Combine(segments);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException(relative);
    }

    private sealed class FakeSession : ISandboxNativeSession
    {
        public List<string> PullCalls { get; } = [];
        public List<(string Image, bool NetworkDisabled)> CreateCalls { get; } = [];
        public bool Disposed { get; private set; }
        public FakeContainer? NextContainer { get; set; }
        public Func<CancellationToken, Task>? OnPull { get; set; }
        public event Action? Terminated;

        public void Start() { }
        public void Terminate() { }

        public Task PullImageAsync(string imageReference, CancellationToken token)
        {
            PullCalls.Add(imageReference);
            return OnPull?.Invoke(token) ?? Task.CompletedTask;
        }

        public ISandboxNativeContainer CreateContainer(string imageReference, bool networkDisabled)
        {
            CreateCalls.Add((imageReference, networkDisabled));
            return NextContainer ?? new FakeContainer();
        }

        public ISandboxNativeContainer OpenContainer(string exactContainerId) => throw new NotSupportedException();

        public void Dispose() => Disposed = true;

        public void RaiseTerminated() => Terminated?.Invoke();
    }

    private sealed class FakeContainer : ISandboxNativeContainer
    {
        private bool isRunning;

        /// <summary>Runs before every call that would go to WSLc, on the thread that makes it.</summary>
        public Action? BeforeCall { get; set; }

        public string Id
        {
            get
            {
                BeforeCall?.Invoke();
                return "c1";
            }
        }

        public bool IsRunning
        {
            get
            {
                BeforeCall?.Invoke();
                return isRunning;
            }
            set => isRunning = value;
        }

        /// <summary>WSLc can answer neither that the container runs nor that it ended.</summary>
        public bool StateIsUnknown { get; set; }

        public bool HasEnded
        {
            get
            {
                BeforeCall?.Invoke();
                return !isRunning && !StateIsUnknown;
            }
        }

        public Action? OnStart { get; set; }
        public Action? OnStop { get; set; }
        public Func<ImmutableArray<string>, ISandboxRelayProcess>? OnRelay { get; set; }
        public Func<Exception?>? DeleteThrows { get; set; }
        public List<SandboxNativeSignal> StopCalls { get; } = [];
        public List<bool> DeleteCalls { get; } = [];
        public int CreateProcessCalls { get; private set; }
        public List<ImmutableArray<string>> RelayArgvCalls { get; } = [];
        public List<ImmutableDictionary<string, string>> Environments { get; } = [];
        public bool Disposed { get; private set; }

        public void Start()
        {
            BeforeCall?.Invoke();
            if (OnStart is { } onStart)
                onStart();
            else
                IsRunning = true;
        }

        public void Stop(SandboxNativeSignal signal, TimeSpan timeout)
        {
            BeforeCall?.Invoke();
            StopCalls.Add(signal);
            if (OnStop is { } onStop)
                onStop();
            else
                IsRunning = false;
        }

        public void Delete(bool force)
        {
            BeforeCall?.Invoke();
            DeleteCalls.Add(force);
            var ex = DeleteThrows?.Invoke();
            if (ex is not null)
                throw ex;
        }

        public ISandboxNativeProcess CreateProcess(ImmutableArray<string> argv)
        {
            BeforeCall?.Invoke();
            CreateProcessCalls++;
            return new FakeProcess();
        }

        public ISandboxNativeProcess CreateProcess(
            ImmutableArray<string> argv,
            ImmutableDictionary<string, string> environment)
        {
            Environments.Add(environment);
            return CreateProcess(argv);
        }

        public ISandboxRelayProcess CreateRelayProcess(
            ImmutableArray<string> argv)
        {
            BeforeCall?.Invoke();
            RelayArgvCalls.Add(argv);
            return OnRelay?.Invoke(argv) ??
                throw new InvalidOperationException("No relay process was configured.");
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class Resolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<IPAddress>>(
                [IPAddress.Parse("8.8.8.8")]);
    }
    private sealed class Connector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint, CancellationToken token) =>
            Task.FromResult<Stream>(new MemoryStream());
    }
    private sealed class LocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() => [];
    }

    private sealed class PlainOwner : ISandboxSessionOwner
    {
#pragma warning disable CS0067, CS0414
        public event Action? Terminated;
#pragma warning restore CS0067, CS0414
        public void Start() { }
        public void Terminate() { }
        public void Dispose() => Terminated = null;
        public SessionState ObserveState() => SessionState.Unknown;
        public Task<string> CreateContainerAsync(
            SandboxConfig config, CancellationToken token) =>
            Task.FromResult("plain");
        public Task<ExecResult> ExecuteAsync(
            string exactContainerId, ImmutableArray<string> command,
            SandboxLimits limits, CancellationToken token) =>
            throw new NotSupportedException();
        public Task KillAsync(
            string exactContainerId, CancellationToken token) =>
            Task.CompletedTask;
        public Task DestroyAsync(
            string exactContainerId, CancellationToken token) =>
            Task.CompletedTask;
    }

    private sealed class FakeRelayProcess : ISandboxRelayProcess
    {
        private readonly DuplexMemoryStream host;
        private readonly DuplexMemoryStream relay;
        private readonly ImmutableArray<string> argv;
        private readonly List<string>? trace;
        private readonly DisposeNotifyingStream input;
        private bool started;
        private bool exited;
        private readonly bool exitWhenInputDisposed;
        public FakeRelayProcess(
            ImmutableArray<string> argv, List<string>? trace = null,
            bool exitWhenInputDisposed = true)
        {
            this.argv = argv;
            this.trace = trace;
            this.exitWhenInputDisposed = exitWhenInputDisposed;
            (host, relay) = DuplexMemoryStream.CreatePair();
            input = new DisposeNotifyingStream(host, () =>
            {
                InputDisposeCount++;
                if (this.exitWhenInputDisposed)
                    Exit(0);
            });
        }
        public event Action<int>? Exited;
        public int InputDisposeCount { get; private set; }
        public int RelayCalls => handshakeComplete ? 1 : 0;
        private bool handshakeComplete;
        public Stream Input => started ? input :
            throw new InvalidOperationException();
        public Stream Output => started ? host :
            throw new InvalidOperationException();
        public Stream Error => started ? Stream.Null :
            throw new InvalidOperationException();
        public void Start()
        {
            started = true;
            trace?.Add("relay:start");
            _ = HandshakeAsync();
        }
        public void Exit(int code)
        {
            if (exited)
                return;
            exited = true;
            Exited?.Invoke(code);
        }
        public void Dispose()
        {
            input.Dispose();
            host.Dispose();
            relay.Dispose();
        }
        private async Task HandshakeAsync()
        {
            _ = await new RelayFrameReader(relay)
                .ReadAsync().ConfigureAwait(false);
            byte variant = argv[0] == "python3" ? (byte)1 : (byte)2;
            ushort port = ushort.Parse(
                argv[^1], System.Globalization.CultureInfo.InvariantCulture);
            await relay.WriteAsync(RelayProtocol.Encode(
                RelayProtocol.Hello(2, variant, port, 4242)))
                .ConfigureAwait(false);
            handshakeComplete = true;
        }
    }

    private sealed class DisposeNotifyingStream(
        DuplexMemoryStream inner, Action disposed) : Stream
    {
        private bool isDisposed;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken token = default) =>
            inner.WriteAsync(buffer, token);
        public override void Write(
            byte[] buffer, int offset, int count) =>
            inner.Write(buffer, offset, count);
        public override Task FlushAsync(CancellationToken token) =>
            inner.FlushAsync(token);
        public override void Flush() => inner.Flush();
        protected override void Dispose(bool disposing)
        {
            if (disposing && !isDisposed)
            {
                isDisposed = true;
                inner.CompleteWrites();
                disposed();
            }
            base.Dispose(disposing);
        }
        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();
        public override void SetLength(long value) =>
            throw new NotSupportedException();
        public override int Read(
            byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class FakeProcess : ISandboxNativeProcess
    {
        public event Action<ReadOnlyMemory<byte>>? StandardOutput;
        // Required by ISandboxNativeProcess; the fake never raises it, so suppress the unused-event warning.
        #pragma warning disable CS0067
        public event Action<ReadOnlyMemory<byte>>? StandardError;
        #pragma warning restore CS0067
        public event Action<int>? Exited;
        public bool Disposed { get; private set; }

        public void Start()
        {
            StandardOutput?.Invoke(Encoding.UTF8.GetBytes("ok"));
            Exited?.Invoke(0);
        }

        public void Dispose() => Disposed = true;
    }
}
