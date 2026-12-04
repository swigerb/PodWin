using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Threading.Channels;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests.Egress;

public sealed class SandboxEgressLeaseTests
{
    private static readonly TimeSpan setupWait = TimeSpan.FromSeconds(30);
    // Separate scheduling safety bound for tests whose product timers use ManualTimeProvider;
    // contractWait1/contractWait2 continue to bound real-clock product promptness.
    private static readonly TimeSpan manualClockSettleWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan contractWait1 = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan contractWait2 = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan contractWait5 = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan contractShutdownSynchronousWait =
        TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task EmptyPolicyCreatesNothing()
    {
        int factories = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy([]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(EmptyPolicyCreatesNothing));
        await WaitStartAsync(lease.StartAsync(_ =>
        {
            factories++;
            throw new InvalidOperationException();
        }, KillAsync, default));

        Assert.Equal(SandboxNetworkState.Disabled, lease.Status.State);
        Assert.Empty(lease.ExecEnvironment);
        Assert.False(lease.RequiresStart);
        Assert.Equal(0, factories);
    }

    [Fact]
    public async Task StartFallsBackFromPythonToPerl()
    {
        var argv = new List<ImmutableArray<string>>();
        RelayProcess? active = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(StartFallsBackFromPythonToPerl));

        await WaitStartAsync(lease.StartAsync(candidate =>
        {
            argv.Add(candidate);
            if (argv.Count == 1)
                throw new IOException("missing python");
            active = RelayProcess.Active(candidate);
            active.ExitWhenInputDisposed = true;
            return active;
        }, KillAsync, default));

        ushort firstPort = ushort.Parse(argv[0][^1], CultureInfo.InvariantCulture);
        ushort secondPort = ushort.Parse(argv[1][^1], CultureInfo.InvariantCulture);
        Assert.Equal(RelayScripts.Argv(1, firstPort), argv[0]);
        Assert.Equal(RelayScripts.Argv(2, secondPort), argv[1]);
        Assert.NotEqual(firstPort, secondPort);
        Assert.Equal(SandboxNetworkState.Active, lease.Status.State);
        Assert.Equal(secondPort, lease.Status.ProxyPort);
        Assert.NotNull(active);
    }

    public static TheoryData<string, SandboxEgressFailure, SandboxNetworkEvent> StartFailures => new()
    {
        { "no-interpreter-exit", SandboxEgressFailure.NoInterpreter, SandboxNetworkEvent.RelayUnavailable },
        { "no-interpreter-output", SandboxEgressFailure.NoInterpreter, SandboxNetworkEvent.RelayUnavailable },
        { "start-throws", SandboxEgressFailure.NoInterpreter, SandboxNetworkEvent.RelayUnavailable },
        { "capability", SandboxEgressFailure.CapabilityUnavailable, SandboxNetworkEvent.RelayUnavailable },
        { "listen-failed", SandboxEgressFailure.ListenFailed, SandboxNetworkEvent.RelayUnavailable },
        { "start-timeout", SandboxEgressFailure.StartTimeout, SandboxNetworkEvent.RelayUnavailable },
        { "wrong-port", SandboxEgressFailure.ProtocolViolation, SandboxNetworkEvent.ProtocolViolation },
        { "zero-pid", SandboxEgressFailure.ProtocolViolation, SandboxNetworkEvent.ProtocolViolation }
    };

    [Theory]
    [MemberData(nameof(StartFailures))]
    public async Task StartFailureClassification(
        string scenario, SandboxEgressFailure failure, SandboxNetworkEvent networkEvent)
    {
        var clock = new ManualTimeProvider();
        var reporter = new RecordingReporter();
        var processes = new List<RelayProcess>();
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock, reporter));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(StartFailureClassification));
        async Task<int> Kill(uint pid, CancellationToken token)
        {
            processes.ForEach(process => process.Exit(137));
            return 137;
        }

        Task start = lease.StartAsync(argv =>
        {
            if (scenario == "capability")
                throw new SandboxCapabilityUnavailableException("relay unsupported");
            var process = new RelayProcess(argv, Scenario(argv, scenario))
            {
                ExitWhenInputDisposed = true,
                ThrowOnStart = scenario == "start-throws"
            };
            processes.Add(process);
            return process;
        }, Kill, default);

        if (scenario == "start-timeout")
        {
            await WaitForAsync(() => processes.Count == 1, setupWait);
            await AdvanceAsync(clock, EgressLimits.RelayHelloTimeout);
            await WaitForAsync(() => processes.Count == 2, setupWait);
            await AdvanceAsync(clock, EgressLimits.RelayHelloTimeout);
        }

        var exception = await WaitTaskAsync(
            Assert.ThrowsAsync<SandboxEgressUnavailableException>(() => start),
            manualClockSettleWait,
            $"Start failure {scenario} did not settle.");
        Assert.Equal(failure, exception.Failure);
        Assert.Equal(failure, lease.Status.Failure);
        Assert.Equal(SandboxNetworkState.Failed, lease.Status.State);
        Assert.Equal(1, reporter.Events.Count(value => value == networkEvent));
        Assert.Empty(lease.ExecEnvironment);
    }

    [Fact]
    public async Task WrongRoleHelloIsProtocolViolation()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(WrongRoleHelloIsProtocolViolation));
        Task start = lease.StartAsync(
            argv =>
            {
                relay = new RelayProcess(
                    argv,
                    async process =>
                    {
                        await process.ReadHostFrameAsync();
                        ushort port = ushort.Parse(
                            argv[^1],
                            CultureInfo.InvariantCulture);
                        byte[] hello = RelayProtocol.Encode(
                            RelayProtocol.Hello(2, 1, port, process.Pid));
                        hello[5] = 99;
                        await process.OutputStream.WriteAsync(hello);
                    })
                {
                    ExitWhenInputDisposed = true
                };
                return relay;
            },
            KillAsync,
            default);

        Exception? startException = await WaitTaskAsync(
            Record.ExceptionAsync(() => start),
            contractWait1,
            "Wrong-role HELLO did not settle as a start failure.");
        Assert.IsType<SandboxEgressUnavailableException>(startException);
    }

    [Fact]
    public async Task CanceledStartLeavesTerminalState()
    {
        using var cancel = new CancellationTokenSource();
        int created = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(CanceledStartLeavesTerminalState));
        Task start = lease.StartAsync(
            argv =>
            {
                Interlocked.Increment(ref created);
                return new RelayProcess(
                    argv,
                    _ => Task.Delay(Timeout.Infinite))
                {
                    ExitWhenInputDisposed = true
                };
            },
            KillAsync,
            cancel.Token);
        await WaitForAsync(
            () => Volatile.Read(ref created) == 1,
            setupWait);

        cancel.Cancel();

        await WaitTaskAsync(
            Assert.ThrowsAnyAsync<OperationCanceledException>(() => start),
            contractWait1,
            "Canceled StartAsync did not settle.");
        Assert.Equal(SandboxNetworkState.Failed, lease.Status.State);
        Assert.Equal(
            SandboxEgressFailure.StartTimeout,
            lease.Status.Failure);
        Assert.NotNull(lease.ShutdownReason);
        Assert.Empty(lease.ExecEnvironment);
    }

    [Fact]
    public async Task ProtocolViolationStartsInContainerKill()
    {
        RelayProcess? relay = null;
        int kills = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(ProtocolViolationStartsInContainerKill));
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                relay.ExitWhenInputDisposed = false;
                return relay;
            },
            async (pid, token) =>
            {
                kills++;
                Assert.Equal(relay!.Pid, pid);
                relay.Exit(137);
                return 137;
            },
            default));

        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.ProtocolViolation);
        try
        {
            // Contract: allow the in-container kill callback to run before asserting it ran.
            await Task.Delay(50);
            Assert.Equal(1, kills);
        }
        finally
        {
            relay!.Exit(137);
            await WaitTaskAsync(
                shutdown,
                contractWait1,
                "ProtocolViolation teardown did not finish.");
        }
    }

    [Fact]
    public async Task RelayOnlyTeardownStartsInContainerKill()
    {
        RelayProcess? relay = null;
        int kills = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(RelayOnlyTeardownStartsInContainerKill));
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                relay.ExitWhenInputDisposed = false;
                return relay;
            },
            async (pid, token) =>
            {
                kills++;
                Assert.Equal(relay!.Pid, pid);
                relay.Exit(137);
                return 137;
            },
            default));

        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.ProtocolViolation);
        try
        {
            // Contract: allow the relay kill callback to run before asserting it ran.
            await Task.Delay(50);
            Assert.Equal(1, kills);
        }
        finally
        {
            relay!.Exit(137);
            await WaitTaskAsync(
                shutdown,
                contractWait1,
                "Relay-only teardown did not finish.");
        }
    }

    [Fact]
    public async Task RelayKillUsesCancelableBoundedToken()
    {
        RelayProcess? relay = null;
        bool canCancel = false;
        bool none = true;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(RelayKillUsesCancelableBoundedToken));
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                relay.ExitWhenInputDisposed = false;
                return relay;
            },
            async (pid, token) =>
            {
                canCancel = token.CanBeCanceled;
                none = token == CancellationToken.None;
                relay!.Exit(137);
                return await Task.FromResult(137);
            },
            default));

        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.ProtocolViolation);
        await WaitTaskAsync(
            shutdown,
            contractWait1,
            "Bounded relay kill teardown did not finish.");

        Assert.True(canCancel);
        Assert.False(none);
    }

    [Fact]
    public async Task LeaseDisposedKillsValidatedRelay()
    {
        RelayProcess? relay = null;
        int kills = 0;
        bool pidIsValidated = false;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                return relay;
            },
            async (pid, token) =>
            {
                kills++;
                pidIsValidated = relay!.Pid == pid;
                relay.Exit(137);
                return 137;
            },
            default));
        await WaitTaskAsync(
            lease.DisposeAsync().AsTask(),
            contractWait5,
            "LeaseDisposed teardown did not finish within the test bound.");

        Assert.Equal(1, kills);
        Assert.True(pidIsValidated,
            "LeaseDisposed sent a kill for a PID that was not from the validated HELLO.");
    }

    public static TheoryData<EgressShutdownReason> ShutdownReasons => new()
    {
        EgressShutdownReason.LeaseDisposed, EgressShutdownReason.SandboxDestroyed,
        EgressShutdownReason.SandboxStopped, EgressShutdownReason.SessionTerminated,
        EgressShutdownReason.OwnerDisposed, EgressShutdownReason.RelayExited,
        EgressShutdownReason.StdoutEnded, EgressShutdownReason.StreamFault,
        EgressShutdownReason.ProtocolViolation, EgressShutdownReason.RelayStalled,
        EgressShutdownReason.StartTimeout, EgressShutdownReason.StartFailed
    };

    [Theory]
    [MemberData(nameof(ShutdownReasons))]
    public async Task TeardownRunsOnceForEveryTrigger(EgressShutdownReason reason)
    {
        var clock = new ManualTimeProvider();
        var reporter = new RecordingReporter();
        RelayProcess? relay = null;
        int kills = 0;
        bool stdinDisposedBeforeKill = true;
        bool killPidIsValidated = true;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock, reporter));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(TeardownRunsOnceForEveryTrigger));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            return relay;
        }, async (pid, token) =>
        {
            kills++;
            stdinDisposedBeforeKill &= relay!.InputStream.DisposeCount == 1;
            killPidIsValidated &= relay.Pid == pid;
            relay.Exit(137);
            return 137;
        }, default));

        Task first = lease.ShutdownAsync(reason);
        Task second = lease.ShutdownAsync(reason);
        if (!ShouldKill(reason))
            relay!.Exit(137);
        await WaitTaskAsync(
            Task.WhenAll(first, second),
            manualClockSettleWait,
            $"Teardown did not finish for {reason}.");

        Assert.Equal(reason, lease.ShutdownReason);
        Assert.Equal(1, relay!.InputStream.DisposeCount);
        Assert.Equal(1, relay.OutputStream.DisposeCount);
        Assert.Equal(1, relay.ErrorStream.DisposeCount);
        Assert.Equal(1, relay.DisposeCount);
        Assert.Equal(ShouldKill(reason) ? 1 : 0, kills);
        Assert.True(!ShouldKill(reason) || killPidIsValidated,
            $"{reason} did not receive the validated HELLO PID.");
        Assert.True(!ShouldKill(reason) || stdinDisposedBeforeKill,
            $"{reason} started in-container kill before stdin was disposed.");
        Assert.Equal(reason is EgressShutdownReason.StartTimeout or
            EgressShutdownReason.StartFailed or EgressShutdownReason.ProtocolViolation
            ? SandboxNetworkState.Failed : SandboxNetworkState.Stopped, lease.Status.State);
        Assert.Empty(lease.ExecEnvironment);
        Assert.Equal(0, lease.PendingLoopCount);

        SandboxNetworkEvent? expectedEvent = reason switch
        {
            EgressShutdownReason.StartFailed or EgressShutdownReason.StartTimeout =>
                SandboxNetworkEvent.RelayUnavailable,
            EgressShutdownReason.RelayExited or EgressShutdownReason.StdoutEnded or
                EgressShutdownReason.StreamFault or EgressShutdownReason.RelayStalled =>
                SandboxNetworkEvent.RelayFailed,
            EgressShutdownReason.ProtocolViolation =>
                SandboxNetworkEvent.ProtocolViolation,
            _ => null
        };
        if (expectedEvent is null)
        {
            Assert.DoesNotContain(reporter.Events,
                item => item is SandboxNetworkEvent.RelayFailed or
                    SandboxNetworkEvent.RelayUnavailable or
                    SandboxNetworkEvent.ProtocolViolation);
        }
        else
        {
            Assert.Single(reporter.Events,
                item => item == expectedEvent);
        }
    }

    [Fact]
    public async Task MixedConcurrentTriggersDisposeOnce()
    {
        RelayProcess? relay = null;
        int kills = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(MixedConcurrentTriggersDisposeOnce));
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                relay.ExitWhenInputDisposed = false;
                return relay;
            },
            async (pid, token) =>
            {
                kills++;
                relay!.Exit(137);
                return 137;
            },
            default));

        relay!.Exit(137, holdOutputOpen: true);
        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.SandboxStopped);
        relay.OutputStream.Complete();

        await WaitTaskAsync(
            shutdown,
            contractWait1,
            "Mixed concurrent teardown did not finish.");

        Assert.Equal(EgressShutdownReason.RelayExited, lease.ShutdownReason);
        Assert.Equal(1, relay.InputStream.DisposeCount);
        Assert.Equal(1, relay.OutputStream.DisposeCount);
        Assert.Equal(1, relay.ErrorStream.DisposeCount);
        Assert.Equal(1, relay.DisposeCount);
        Assert.Equal(0, kills);
        Assert.Equal(0, lease.PendingLoopCount);
    }

    [Fact]
    public async Task DataQueueBurstDoesNotTearDown()
    {
        byte[] hello = ReadFixture("clienthello-tls13.hex");
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services(connector: new BulkConnector(256 * 1024)));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(DataQueueBurstDoesNotTearDown));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));
        const int streamCount = 20;
        for (uint id = 1; id <= streamCount; id++)
            await relay!.SendAsync(
                RelayProtocol.Open(id, 443, "example.test"));
        int opened = 0;
        while (opened < streamCount)
        {
            RelayFrame frame = (await relay!
                .ReadHostFrameAsync()
                .WaitAsync(setupWait))!;
            if (frame.Type == RelayFrameType.OpenResult)
                opened++;
        }

        relay!.InputStream.BlockWrites();
        for (uint id = 1; id <= streamCount; id++)
            await relay.SendAsync(RelayProtocol.Data(id, hello));
        // Contract: brief scheduling gate before asserting the lease remains active.
        await Task.Delay(100);

        Assert.Null(lease.ShutdownReason);
        relay.InputStream.ReleaseWrites();
    }

    [Fact]
    public async Task TruncatedFrameAtEofIsStdoutEnded()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TruncatedFrameAtEofIsStdoutEnded));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));
        byte[] partial = RelayProtocol.Encode(
            RelayProtocol.Notice(RelayReason.BadRequest))[..5];

        await relay!.OutputStream.WriteAsync(partial);
        relay.OutputStream.Complete();
        // Contract: wait for product teardown to reach the shutdown state.
        await WaitForAsync(
            () => lease.ShutdownReason is not null,
            contractWait1);

        Assert.Equal(EgressShutdownReason.StdoutEnded, lease.ShutdownReason);
    }

    [Fact]
    public async Task IdleActiveLeaseDoesNotRaiseChangedEverySecond()
    {
        var clock = new ManualTimeProvider();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services(clock));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(IdleActiveLeaseDoesNotRaiseChangedEverySecond));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));
        int changes = 0;
        lease.Changed += () =>
            Interlocked.Increment(ref changes);

        for (int second = 0; second < 5; second++)
        {
            await AdvanceAsync(clock, TimeSpan.FromSeconds(1));
            // Contract: allow each clock step to settle before asserting no change event.
            await Task.Delay(10);
        }

        Assert.Equal(0, Volatile.Read(ref changes));
    }

    [Fact]
    public async Task TryAddDuringStartReachesBroker()
    {
        var helloGate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TryAddDuringStartReachesBroker));
        Task start = lease.StartAsync(argv =>
        {
            relay = new RelayProcess(argv, async process =>
            {
                await process.ReadHostFrameAsync();
                await helloGate.Task;
                await process.SendAsync(RelayProtocol.Hello(
                    2,
                    argv[0] == "python3"
                        ? (byte)1
                        : (byte)2,
                    ushort.Parse(
                        argv[^1],
                        CultureInfo.InvariantCulture),
                    process.Pid));
            })
            {
                ExitWhenInputDisposed = true
            };
            return relay;
        }, KillAsync, default);
        await WaitForAsync(() =>
            lease.Status.State == SandboxNetworkState.Starting &&
            relay is not null,
            setupWait);

        Assert.True(lease.TryAdd("pypi.org"));
        helloGate.TrySetResult();
        await WaitStartAsync(start);
        await relay!.SendAsync(
            RelayProtocol.Open(1, 443, "pypi.org"));
        RelayFrame result = (await relay.ReadHostFrameAsync()
            .WaitAsync(setupWait))!;

        Assert.Equal((byte)RelayReason.Ok, result.Payload.Span[0]);
    }

    [Fact]
    public async Task ConfirmExitFalseDisposesWithoutWaiting()
    {
        var relay = new RelayProcess();
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(ConfirmExitFalseDisposesWithoutWaiting));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            return relay;
        }, KillAsync, default));

        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.OwnerDisposed, confirmExit: false);

        Assert.True(shutdown.IsCompleted);
        Assert.Equal(1, relay.InputStream.DisposeCount);
        Assert.Equal(1, relay.OutputStream.DisposeCount);
        Assert.Equal(1, relay.ErrorStream.DisposeCount);
        Assert.Equal(1, relay.DisposeCount);
        Assert.True(
            relay.DisposeOrder.IndexOf("output") <
                relay.DisposeOrder.IndexOf("process"),
            "Output was not disposed before the relay process.");
        Assert.True(
            relay.DisposeOrder.IndexOf("error") <
                relay.DisposeOrder.IndexOf("process"),
            "Error was not disposed before the relay process.");
    }

    [Fact]
    public async Task ShutdownSynchronousPartDoesNotWaitForBlockedStart()
    {
        var process = new RelayProcess();
        process.BlockStart();
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(ShutdownSynchronousPartDoesNotWaitForBlockedStart));
        Task start = Task.Run(() => lease.StartAsync(
            _ => process,
            KillAsync,
            default));
        await process.StartEntered.Task.WaitAsync(setupWait);
        using var releaseCancellation = new CancellationTokenSource();
        Task releaseLater = Task.Run(async () =>
        {
            try
            {
                // Setup: delayed fake process release is canceled by the test cleanup.
                await Task.Delay(
                    TimeSpan.FromSeconds(1),
                    releaseCancellation.Token);
                process.ReleaseStart();
            }
            catch (OperationCanceledException)
            {
            }
        });

        var stopwatch = Stopwatch.StartNew();
        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.SandboxStopped,
            confirmExit: false);
        stopwatch.Stop();

        try
        {
            Assert.True(
                stopwatch.Elapsed < contractShutdownSynchronousWait,
                $"Shutdown was blocked for {stopwatch.Elapsed.TotalMilliseconds} ms.");
        }
        finally
        {
            process.ReleaseStart();
            releaseCancellation.Cancel();
            await WaitTaskAsync(
                releaseLater,
                contractWait1,
                "The blocked Start() release task did not finish.");
        }

        await WaitTaskAsync(
            shutdown,
            contractWait1,
            "Shutdown did not finish while Start() was blocked.");
        process.Exit(137);
        await WaitTaskAsync(
            Record.ExceptionAsync(() => start),
            contractWait5,
            "The blocked StartAsync task did not settle after shutdown.");
    }

    [Fact]
    public async Task ShutdownDuringStartDefersProcessDisposalAndCleansLateStreams()
    {
        var process = new RelayProcess
        {
            ExitWhenInputDisposed = true,
            DisposeOwnedStreams = false
        };
        process.BlockStart();
        int factories = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(ShutdownDuringStartDefersProcessDisposalAndCleansLateStreams));
        Task start = Task.Run(() => lease.StartAsync(
            _ =>
            {
                factories++;
                return process;
            },
            KillAsync,
            default));
        await process.StartEntered.Task.WaitAsync(setupWait);

        await WaitTaskAsync(
            lease.ShutdownAsync(
                EgressShutdownReason.SandboxStopped),
            contractWait1,
            "Shutdown did not finish for the late-start scenario.");

        Assert.Equal(0, process.DisposeCount);
        Assert.Equal(SandboxNetworkState.Stopped, lease.Status.State);
        Assert.Equal(SandboxEgressFailure.None, lease.Status.Failure);
        Assert.Equal(1, factories);

        process.ReleaseStart();
        await process.Started.Task.WaitAsync(setupWait);
        process.Exit(137);
        await WaitTaskAsync(
            Record.ExceptionAsync(() => start),
            contractWait1,
            "Start did not settle after the blocked process started.");

        Assert.Equal(1, process.InputStream.DisposeCount);
        Assert.Equal(1, process.OutputStream.DisposeCount);
        Assert.Equal(1, process.ErrorStream.DisposeCount);
        Assert.Equal(1, process.DisposeCount);
        Assert.Equal(1, factories);
    }

    [Fact]
    public async Task FailedBlockedStartDoesNotCreateFallbackAfterShutdown()
    {
        var process = new RelayProcess
        {
            ThrowOnStart = true
        };
        process.BlockStart();
        int factories = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(FailedBlockedStartDoesNotCreateFallbackAfterShutdown));
        Task start = Task.Run(() => lease.StartAsync(
            _ =>
            {
                if (Interlocked.Increment(ref factories) != 1)
                    throw new InvalidOperationException(
                        "A fallback relay was created after shutdown.");
                return process;
            },
            KillAsync,
            default));
        await process.StartEntered.Task.WaitAsync(setupWait);

        Task shutdown = lease.ShutdownAsync(
            EgressShutdownReason.SandboxStopped);
        process.ReleaseStart();
        await WaitTaskAsync(
            shutdown,
            contractWait1,
            "Shutdown did not finish.");
        await WaitTaskAsync(
            Record.ExceptionAsync(() => start),
            contractWait1,
            "Failed blocked start did not settle.");

        Assert.Equal(1, factories);
        Assert.Equal(SandboxNetworkState.Stopped, lease.Status.State);
        Assert.Equal(SandboxEgressFailure.None, lease.Status.Failure);
    }

    [Fact]
    public async Task TeardownWaitsFifteenSecondsForExit()
    {
        var clock = new ManualTimeProvider();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(TeardownWaitsFifteenSecondsForExit));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            return relay;
        }, KillAsync, default));

        Task shutdown = lease.ShutdownAsync(EgressShutdownReason.SandboxStopped);
        await AdvanceAsync(clock, TimeSpan.FromSeconds(14));
        Assert.False(shutdown.IsCompleted);
        await AdvanceAsync(clock, TimeSpan.FromSeconds(1));
        await WaitTaskAsync(
            shutdown,
            manualClockSettleWait,
            "Teardown did not finish after the 15 second exit wait.");
        Assert.Equal(1, relay!.DisposeCount);
    }

    [Fact]
    public async Task TeardownNeverThrowsWhenFakeMembersThrow()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TeardownNeverThrowsWhenFakeMembersThrow));
        await WaitStartAsync(lease.StartAsync(argv => relay = RelayProcess.Active(argv), KillAsync, default));
        relay!.InputStream.ThrowOnDispose = true;
        relay.OutputStream.ThrowOnDispose = true;
        relay.ErrorStream.ThrowOnDispose = true;
        relay.ThrowOnDispose = true;

        await WaitTaskAsync(
            lease.ShutdownAsync(
                EgressShutdownReason.OwnerDisposed,
                confirmExit: false),
            contractWait1,
            "OwnerDisposed teardown did not finish.");
        Assert.Equal(SandboxNetworkState.Stopped, lease.Status.State);
    }

    [Fact]
    public async Task TeardownReportsTheFirstDisposeHResult()
    {
        var reporter = new RecordingReporter();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(reporter: reporter));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TeardownReportsTheFirstDisposeHResult));
        await WaitStartAsync(lease.StartAsync(argv => relay = RelayProcess.Active(argv),
            async (pid, token) => { relay!.Exit(137); return 137; }, default));
        relay!.InputStream.ThrowOnDispose = true;
        relay.InputStream.DisposeHResult = 0x11110001;
        relay.OutputStream.ThrowOnDispose = true;
        relay.OutputStream.DisposeHResult = 0x11110002;

        await WaitTaskAsync(
            lease.ShutdownAsync(
                EgressShutdownReason.ProtocolViolation),
            contractWait1,
            "ProtocolViolation teardown did not finish.");

        Assert.Equal(0x11110001, Assert.Single(reporter.ErrorCodes));
        Assert.Equal(SandboxNetworkEvent.ProtocolViolation,
            Assert.Single(reporter.Events));
    }

    [Fact]
    public async Task BrokerViolationIsReportedOnce()
    {
        var reporter = new RecordingReporter();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(reporter: reporter));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(BrokerViolationIsReportedOnce));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));

        await relay!.SendAsync(RelayProtocol.Data(1, new byte[] { 1 }));
        // Contract: wait for product teardown to reach the shutdown state.
        await WaitForAsync(
            () => lease.ShutdownReason is not null,
            contractWait1);
        await lease.WaitForShutdownAsync().WaitAsync(contractWait1);

        Assert.Equal(EgressShutdownReason.ProtocolViolation, lease.ShutdownReason);
        Assert.Single(reporter.Events,
            item => item == SandboxNetworkEvent.ProtocolViolation);
    }

    [Fact]
    public async Task StderrDrainHasNoIdleTimeout()
    {
        var clock = new ManualTimeProvider();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(StderrDrainHasNoIdleTimeout));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));

        await WaitTaskAsync(
            relay!.ErrorStream.ReadStarted.Task,
            setupWait,
            "The mandatory stderr drain never started.");
        await AdvanceAsync(clock, TimeSpan.FromSeconds(60));
        Assert.Equal(SandboxNetworkState.Active, lease.Status.State);
        Assert.Null(lease.ShutdownReason);
        Assert.True(relay.ErrorStream.ReadCount > 0,
            "The stderr drain did not perform a read.");

        relay!.Exit(137);
        await WaitTaskAsync(
            lease.WaitForShutdownAsync(),
            manualClockSettleWait,
            "The stderr drain test lease did not finish shutdown.");
    }

    [Fact]
    public async Task StdoutHeldOpenAfterExitStillTearsDown()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(StdoutHeldOpenAfterExitStillTearsDown));
        await WaitStartAsync(lease.StartAsync(argv => relay = RelayProcess.Active(argv), KillAsync, default));
        relay!.ExitWhenInputDisposed = true;
        relay!.Exit(137, holdOutputOpen: true);
        await lease.WaitForShutdownAsync().WaitAsync(contractWait1);

        Assert.Equal(EgressShutdownReason.RelayExited, lease.ShutdownReason);
        Assert.Equal(SandboxEgressFailure.RelayExited, lease.Status.Failure);
    }

    [Fact]
    public async Task StallAndEofAndStreamFault()
    {
        var clock = new ManualTimeProvider();
        RelayProcess? stalled = null;
        var stalledLease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock));
        await using var stalledCleanup = new BoundedLeaseDisposal(
            stalledLease,
            clock,
            nameof(StallAndEofAndStreamFault));
        await WaitStartAsync(stalledLease.StartAsync(argv => stalled = RelayProcess.Active(argv),
            async (pid, token) => { stalled!.Exit(137); return 137; }, default));
        stalled!.ExitWhenInputDisposed = true;
        stalled!.InputStream.BlockWrites();
        await stalled.SendAsync(RelayProtocol.Open(1, 80, "example.test"));
        await stalled.InputStream.WriteStarted.Task.WaitAsync(setupWait);
        await AdvanceAsync(clock, EgressLimits.PipeStallTimeout);
        await WaitForAsync(
            () => stalledLease.ShutdownReason is not null,
            manualClockSettleWait,
            "The 60 second pipe stall did not trigger teardown.");
        await WaitForAsync(
            () => stalledLease.PendingLoopCount == 1,
            manualClockSettleWait,
            "Teardown did not leave only the stalled write loop pending.");
        await AdvanceAsync(clock, EgressLimits.LoopDrainTimeout);
        await stalledLease.WaitForShutdownAsync()
            .WaitAsync(manualClockSettleWait);
        Assert.Equal(EgressShutdownReason.RelayStalled, stalledLease.ShutdownReason);
        Assert.Equal(1, stalledLease.PendingLoopCount);

        foreach ((Action<RelayProcess> trigger, EgressShutdownReason reason,
                 SandboxEgressFailure failure) in new (Action<RelayProcess>,
                     EgressShutdownReason, SandboxEgressFailure)[]
        {
            (process => process.OutputStream.Complete(), EgressShutdownReason.StdoutEnded,
                SandboxEgressFailure.RelayExited),
            (process => process.OutputStream.Fault(new IOException("read fault")),
                EgressShutdownReason.StreamFault, SandboxEgressFailure.StreamFault)
        })
        {
            RelayProcess? process = null;
            var lease = new SandboxEgressLease(
                new NetworkPolicy(["example.test"]), Services());
            await using var cleanup = new BoundedLeaseDisposal(
                lease,
                null,
                nameof(StallAndEofAndStreamFault));
            await WaitStartAsync(lease.StartAsync(argv => process = RelayProcess.Active(argv),
                async (pid, token) => { process!.Exit(137); return 137; }, default));
            trigger(process!);
            // Contract: wait for the product's shutdown state transition.
            await WaitForAsync(
                () => lease.ShutdownReason is not null,
                contractWait1);
            await lease.WaitForShutdownAsync().WaitAsync(contractWait1);
            Assert.Equal(reason, lease.ShutdownReason);
            Assert.Equal(failure, lease.Status.Failure);
        }
    }

    [Fact]
    public async Task TruncatedStdoutMapsToStdoutEnded()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TruncatedStdoutMapsToStdoutEnded));
        await WaitStartAsync(lease.StartAsync(
            argv =>
            {
                relay = RelayProcess.Active(argv);
                return relay;
            },
            async (pid, token) =>
            {
                relay!.Exit(137);
                return 137;
            },
            default));

        await relay!.OutputStream.WriteAsync(
            RelayProtocol.Encode(
                RelayProtocol.Data(1, new byte[] { 1 }))[..4]);
        relay.OutputStream.Complete();
        // Contract: wait for the product teardown state.
        await WaitForAsync(
            () => lease.ShutdownReason is not null,
            contractWait1);
        await lease.WaitForShutdownAsync().WaitAsync(contractWait1);

        Assert.Equal(EgressShutdownReason.StdoutEnded, lease.ShutdownReason);
        Assert.Equal(SandboxEgressFailure.RelayExited, lease.Status.Failure);
    }

    [Fact]
    public async Task RejectedHelloPidIsNeverAKillTarget()
    {
        RelayProcess? relay = null;
        int kills = 0;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(RejectedHelloPidIsNeverAKillTarget));
        var exitLater = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task start = lease.StartAsync(
            argv =>
            {
                relay = new RelayProcess(
                    argv,
                    Scenario(argv, "wrong-port"));
                _ = Task.Run(async () =>
                {
                    // Contract: delayed fake exit timing is part of the test scenario.
                    await Task.Delay(100);
                    relay.Exit(137);
                    exitLater.TrySetResult();
                });
                return relay;
            },
            async (pid, token) =>
            {
                kills++;
                relay!.Exit(137);
                return 137;
            },
            default);

        await WaitTaskAsync(
            Assert.ThrowsAsync<SandboxEgressUnavailableException>(
                () => start),
            contractWait5,
            "Rejected HELLO start did not fail within the test bound.");
        await WaitTaskAsync(
            exitLater.Task,
            contractWait1,
            "Rejected HELLO process did not exit.");
        Assert.Equal(0, kills);
    }

    [Fact]
    public async Task ExecEnvironmentOnlyWhileActive()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(ExecEnvironmentOnlyWhileActive));
        Assert.Empty(lease.ExecEnvironment);
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));

        string proxy = $"http://127.0.0.1:{lease.Status.ProxyPort}";
        Assert.Equal(new Dictionary<string, string>
        {
            ["HTTPS_PROXY"] = proxy, ["https_proxy"] = proxy,
            ["HTTP_PROXY"] = proxy, ["http_proxy"] = proxy,
            ["NO_PROXY"] = "localhost,127.0.0.1,::1",
            ["no_proxy"] = "localhost,127.0.0.1,::1"
        }, lease.ExecEnvironment);
        await WaitTaskAsync(
            lease.ShutdownAsync(
                EgressShutdownReason.SandboxStopped),
            contractWait1,
            "SandboxStopped teardown did not finish.");
        Assert.Empty(lease.ExecEnvironment);
    }

    [Fact]
    public void TryAddIsAddOnlyAndBounded()
    {
        var wildcard = new SandboxEgressLease(
            new NetworkPolicy(["*.example.com"]), Services());
        Assert.False(wildcard.TryAdd("api.example.com"));
        Assert.True(wildcard.TryAdd("pypi.org"));
        Assert.Throws<ArgumentException>(() => wildcard.TryAdd("*.com"));

        var entries = Enumerable.Range(0, 64)
            .Select(index => $"host{index}.example.com").ToArray();
        var full = new SandboxEgressLease(
            new NetworkPolicy(entries), Services());
        Assert.False(full.TryAdd("another.example.com"));
    }

    [Fact]
    public async Task TryAddUpdatesTheActiveBroker()
    {
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services());
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(TryAddUpdatesTheActiveBroker));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));

        Assert.True(lease.TryAdd("pypi.org"));
        await relay!.SendAsync(RelayProtocol.Open(1, 443, "pypi.org"));
        RelayFrame result = (await relay.ReadHostFrameAsync()
            .WaitAsync(setupWait))!;

        Assert.Equal(RelayFrameType.OpenResult, result.Type);
        Assert.Equal((byte)RelayReason.Ok, result.Payload.Span[0]);
    }

    [Fact]
    public async Task TunnelAwaitsAsyncBrokerOutputWithoutTimerTick()
    {
        var clock = new ManualTimeProvider();
        (DuplexMemoryStream destination, DuplexMemoryStream server) =
            DuplexMemoryStream.CreatePair();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services(clock, connector: new Connector(destination)));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(TunnelAwaitsAsyncBrokerOutputWithoutTimerTick));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            relay.ExitWhenInputDisposed = true;
            return relay;
        }, KillAsync, default));

        await relay!.SendAsync(RelayProtocol.Open(1, 443, "example.test"));
        RelayFrame opened = (await relay.ReadHostFrameAsync()
            .WaitAsync(setupWait))!;
        Assert.Equal(RelayFrameType.OpenResult, opened.Type);
        Assert.Equal((byte)RelayReason.Ok, opened.Payload.Span[0]);

        await relay.SendAsync(RelayProtocol.Data(1, ReadFixture(
            "clienthello-tls13.hex")));
        await server.WriteAsync(new byte[] { 42 });
        var frames = new List<RelayFrame>
        {
            (await relay.ReadHostFrameAsync().WaitAsync(setupWait))!,
            (await relay.ReadHostFrameAsync().WaitAsync(setupWait))!
        };

        Assert.Contains(frames, frame => frame.Type == RelayFrameType.Window);
        Assert.Contains(frames, frame =>
            frame.Type == RelayFrameType.Data &&
            frame.Payload.Span.SequenceEqual(new byte[] { 42 }));
    }

    [Fact]
    public async Task SlowWriterDoesNotStallSixtyFourActiveStreams()
    {
        const int streamCount = 64;
        var pairs = Enumerable.Range(0, streamCount)
            .Select(_ => DuplexMemoryStream.CreatePair())
            .ToArray();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services(connector: new QueueConnector(
                pairs.Select(pair => (Stream)pair.Host).ToArray())));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(SlowWriterDoesNotStallSixtyFourActiveStreams));
        try
        {
            await WaitStartAsync(lease.StartAsync(argv =>
            {
                relay = RelayProcess.Active(argv);
                return relay;
            }, KillAsync, default));
            byte[] hello = ReadFixture("clienthello-tls13.hex");
            for (uint id = 1; id <= streamCount; id++)
            {
                await relay!.SendAsync(RelayProtocol.Open(
                    id, 443, "example.test"));
                RelayFrame opened = (await relay.ReadHostFrameAsync()
                    .WaitAsync(setupWait))!;
                Assert.Equal(RelayFrameType.OpenResult, opened.Type);
                Assert.Equal((byte)RelayReason.Ok, opened.Payload.Span[0]);
                await relay.SendAsync(RelayProtocol.Data(id, hello));
                RelayFrame credit = (await relay.ReadHostFrameAsync()
                    .WaitAsync(setupWait))!;
                Assert.Equal(RelayFrameType.Window, credit.Type);
            }

            await WaitForAsync(
                () => lease.PendingLoopCount >= streamCount + 3,
                setupWait);
            relay!.InputStream.BlockWrites();
            byte[] response = new byte[RelayProtocol.InitialWindow];
            Task[] writes = pairs
                .Select(pair => pair.Relay.WriteAsync(response).AsTask())
                .ToArray();
            await relay.InputStream.WriteStarted.Task.WaitAsync(
                setupWait);
            // Contract: allow blocked writer scheduling to settle before the active-state assertion.
            await Task.Delay(100);

            Assert.Equal(SandboxNetworkState.Active, lease.Status.State);
            Assert.Null(lease.ShutdownReason);
            relay.InputStream.ReleaseWrites();
            await Task.WhenAll(writes);
        }
        finally
        {
            relay?.InputStream.ReleaseWrites();
            foreach (var pair in pairs)
                pair.Relay.CompleteWrites();
            relay?.Exit(137);
        }
    }

    [Fact]
    public async Task CompletedDestinationPumpsArePruned()
    {
        (DuplexMemoryStream destination, DuplexMemoryStream server) =
            DuplexMemoryStream.CreatePair();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]),
            Services(connector: new Connector(destination)));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            null,
            nameof(CompletedDestinationPumpsArePruned));
        await WaitStartAsync(lease.StartAsync(argv =>
        {
            relay = RelayProcess.Active(argv);
            return relay;
        }, KillAsync, default));

        await relay!.SendAsync(RelayProtocol.Open(1, 443, "example.test"));
        Assert.Equal(
            RelayFrameType.OpenResult,
            (await relay.ReadHostFrameAsync())!.Type);
        await relay.SendAsync(RelayProtocol.Data(
            1, ReadFixture("clienthello-tls13.hex")));
        Assert.Equal(
            RelayFrameType.Window,
            (await relay.ReadHostFrameAsync())!.Type);
        await WaitForAsync(() => PumpTaskCount(lease) == 1, setupWait);

        server.CompleteWrites();
        RelayFrame close = (await relay.ReadHostFrameAsync()
            .WaitAsync(setupWait))!;
        Assert.Equal(RelayFrameType.Close, close.Type);
        await WaitForAsync(() => PumpTaskCount(lease) == 0, setupWait);
        Assert.Equal(0, PumpTaskCount(lease));
        relay.Exit(137);
    }

    [Fact]
    public void StallTimerChecksWriterProgressForSixtySeconds()
    {
        string source = File.ReadAllText(Path.Combine(
            RepoDirectory("src", "PodWin.Core", "Egress"),
            "SandboxEgressTunnel.cs"));

        Assert.Contains("Volatile.Read(ref writerPending)", source,
            StringComparison.Ordinal);
        Assert.Contains("EgressLimits.PipeStallTimeout", source,
            StringComparison.Ordinal);
        Assert.Contains("EgressShutdownReason.RelayStalled", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TunnelDoesNotPollBrokerControlOutput()
    {
        string source = File.ReadAllText(Path.Combine(
            RepoDirectory("src", "PodWin.Core", "Egress"),
            "SandboxEgressTunnel.cs"));

        Assert.Contains(".ReadControlFramesAsync(", source, StringComparison.Ordinal);
        Assert.DoesNotContain(".TakePendingFrames(", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangedIsCoalesced()
    {
        var clock = new ManualTimeProvider();
        RelayProcess? relay = null;
        var lease = new SandboxEgressLease(
            new NetworkPolicy(["example.test"]), Services(clock));
        await using var cleanup = new BoundedLeaseDisposal(
            lease,
            clock,
            nameof(ChangedIsCoalesced));
        try
        {
            await WaitStartAsync(lease.StartAsync(argv => relay = RelayProcess.Active(argv), KillAsync, default));
            int changes = 0;
            var times = new List<long>();
            lease.Changed += () => { changes++; times.Add(clock.GetTimestamp()); };
            await relay!.SendAsync(RelayProtocol.Notice(RelayReason.BadRequest));
            await relay.SendAsync(RelayProtocol.Notice(RelayReason.PlainHttp));
            await WaitForAsync(() => lease.Status.Counts.NotHttps == 2, setupWait);

            Assert.Equal(0, changes);
            await AdvanceAsync(clock, TimeSpan.FromSeconds(1));
            Assert.InRange(changes, 1, 1);
            Assert.All(times, timestamp => Assert.Equal(clock.GetTimestamp(), timestamp));
        }
        finally
        {
            relay?.Exit(137);
            // Contract: wait for final product teardown.
            await WaitForAsync(
                () => lease.ShutdownReason is not null,
                manualClockSettleWait);
        }
    }

    [Fact]
    public void NoListenerAnywhere()
    {
        foreach (string root in new[]
                 {
                     RepoDirectory("src", "PodWin.Core"),
                     RepoDirectory("src", "PodWin.App", "AgentSandboxes")
                 })
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain(".Listen(", text, StringComparison.Ordinal);
            Assert.DoesNotContain(".Bind(", text, StringComparison.Ordinal);
            Assert.DoesNotContain("TcpListener", text, StringComparison.Ordinal);
            Assert.DoesNotContain("HttpListener", text, StringComparison.Ordinal);
        }
    }

    private static Func<RelayProcess, Task>? Scenario(
        ImmutableArray<string> argv, string scenario) => scenario switch
    {
        "no-interpreter-exit" => process =>
        {
            process.Exit(126);
            return Task.CompletedTask;
        },
        "no-interpreter-output" => async process =>
        {
            await process.OutputStream.WriteAsync("OCI runtime error".Select(c => (byte)c).ToArray());
        },
        "listen-failed" => async process =>
        {
            await process.ReadHostFrameAsync();
            await process.SendAsync(RelayProtocol.GoAway(RelayReason.ListenFailed));
        },
        "start-timeout" => _ => Task.Delay(Timeout.Infinite),
        "wrong-port" => async process =>
        {
            await process.ReadHostFrameAsync();
            ushort port = checked((ushort)(
                ushort.Parse(argv[^1], CultureInfo.InvariantCulture) + 1));
            await process.SendAsync(RelayProtocol.Hello(
                2, argv[0] == "python3" ? (byte)1 : (byte)2, port, process.Pid));
        },
        "zero-pid" => async process =>
        {
            await process.ReadHostFrameAsync();
            byte[] hello = RelayProtocol.Encode(RelayProtocol.Hello(
                2, argv[0] == "python3" ? (byte)1 : (byte)2,
                ushort.Parse(argv[^1], CultureInfo.InvariantCulture), process.Pid));
            Array.Clear(hello, hello.Length - 4, 4);
            await process.OutputStream.WriteAsync(hello);
        },
        _ => _ => Task.CompletedTask
    };

    private static bool ShouldKill(EgressShutdownReason reason) =>
        reason is EgressShutdownReason.LeaseDisposed or
            EgressShutdownReason.RelayExited or EgressShutdownReason.StdoutEnded or
            EgressShutdownReason.StreamFault or EgressShutdownReason.ProtocolViolation or
            EgressShutdownReason.RelayStalled or EgressShutdownReason.StartTimeout or
            EgressShutdownReason.StartFailed;

    private static EgressServices Services(
        TimeProvider? clock = null, ISandboxNetworkReporter? reporter = null,
        IEgressConnector? connector = null) =>
        new(new Resolver(), connector ?? new Connector(), new LocalAddresses(),
            clock ?? TimeProvider.System, reporter);
    private static int PumpTaskCount(SandboxEgressLease lease)
    {
        object? tunnel = typeof(SandboxEgressLease).GetField(
            "tunnel",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)?.GetValue(lease);
        Assert.NotNull(tunnel);
        object? pumps = typeof(SandboxEgressTunnel).GetField(
            "pumps",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)?.GetValue(tunnel);
        Assert.NotNull(pumps);
        return ((System.Collections.IEnumerable)pumps)
            .Cast<object>()
            .Count();
    }
    private static Task<int> KillAsync(uint pid, CancellationToken token) => Task.FromResult(0);

    private static async Task WaitStartAsync(Task start)
    {
        await WaitTaskAsync(
            start,
            contractWait5,
            "Lease StartAsync did not settle within 5 seconds.");
    }

    private sealed class BoundedLeaseDisposal(
        SandboxEgressLease lease,
        ManualTimeProvider? clock,
        string testName) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Task disposal = lease.DisposeAsync().AsTask();
            if (clock is not null)
            {
                for (int second = 0;
                     second < 25 && !disposal.IsCompleted;
                     second++)
                {
                    await AdvanceAsync(
                        clock,
                        TimeSpan.FromSeconds(1));
                }
            }

            TimeSpan disposalWait = clock is null ? contractWait2 : manualClockSettleWait;
            await WaitTaskAsync(
                disposal,
                disposalWait,
                $"{testName} could not dispose its egress lease " +
                "within the bounded teardown window.");
        }
    }

    private static async Task AdvanceAsync(ManualTimeProvider clock, TimeSpan amount)
    {
        TimeSpan step = TimeSpan.FromSeconds(1);
        TimeSpan remaining = amount;
        while (remaining > TimeSpan.Zero)
        {
            TimeSpan current = remaining < step ? remaining : step;
            clock.Advance(current);
            await Task.Yield();
            remaining -= current;
        }
        await Task.Yield();
    }
    // Contract bounds in this file bound product behavior, not fake setup.
    private static async Task WaitTaskAsync(
        Task task,
        TimeSpan timeout,
        string message)
    {
        try
        {
            await task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            Assert.Fail(message);
        }
    }

    private static async Task<T> WaitTaskAsync<T>(
        Task<T> task,
        TimeSpan timeout,
        string message)
    {
        try
        {
            return await task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            Assert.Fail(message);
            return default!;
        }
    }

    private static async Task WaitForAsync(
        Func<bool> condition,
        TimeSpan? timeout = null,
        string? message = null)
    {
        var deadline = DateTime.UtcNow.Add(
            timeout ?? contractWait1); // Contract: default bound for product-state waits.
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                Assert.Fail(message ?? "Condition was not reached.");
            await Task.Yield();
        }
    }
    private static string RepoDirectory(params string[] segments)
    {
        string relative = Path.Combine(segments);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, relative);
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(relative);
    }
    private static byte[] ReadFixture(string name) =>
        Convert.FromHexString(string.Concat(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", name))
            .Where(c => !char.IsWhiteSpace(c))));

    private sealed class Resolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("8.8.8.8")]);
    }
    private sealed class Connector(Stream? destination = null) : IEgressConnector
    {
        public Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token) =>
            Task.FromResult(destination ?? new MemoryStream());
    }
    private sealed class QueueConnector(Stream[] streams) : IEgressConnector
    {
        private int index;
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            Task.FromResult(streams[index++]);
    }

    private sealed class BulkConnector(int bytes) : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            Task.FromResult<Stream>(new BulkStream(bytes));
    }

    private sealed class BulkStream(int bytes) : Stream
    {
        private int remaining = bytes;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(
            byte[] buffer,
            int offset,
            int count) =>
            ReadAsync(buffer.AsMemory(offset, count))
                .AsTask()
                .GetAwaiter()
                .GetResult();

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken token = default)
        {
            int count = Math.Min(buffer.Length, remaining);
            remaining -= count;
            buffer.Span[..count].Clear();
            return ValueTask.FromResult(count);
        }

        public override void Write(
            byte[] buffer,
            int offset,
            int count)
        {
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken token = default) =>
            ValueTask.CompletedTask;

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();
    }

    private sealed class LocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() => [];
    }
    private sealed class RecordingReporter : ISandboxNetworkReporter
    {
        public List<SandboxNetworkEvent> Events { get; } = [];
        public List<int?> ErrorCodes { get; } = [];
        public void Report(SandboxNetworkEvent networkEvent, int? errorCode)
        {
            Events.Add(networkEvent);
            ErrorCodes.Add(errorCode);
        }
    }
    private sealed class RelayProcess : ISandboxRelayProcess
    {
        private readonly Func<RelayProcess, Task>? started;
        private bool hasStarted, exited;
        public RelayProcess(
            ImmutableArray<string> argv = default,
            Func<RelayProcess, Task>? started = null)
        {
            Argv = argv; this.started = started;
            InputStream = new ControlledWriteStream();
            OutputStream = new ControlledReadStream();
            ErrorStream = new ControlledReadStream();
            InputStream.Disposed += () => DisposeOrder.Add("input");
            OutputStream.Disposed += () => DisposeOrder.Add("output");
            ErrorStream.Disposed += () => DisposeOrder.Add("error");
            InputStream.Disposed += () =>
            {
                if (ExitWhenInputDisposed) Exit(0);
            };
        }
        public static RelayProcess Active(ImmutableArray<string> argv) =>
            new(argv, async process =>
            {
                await process.ReadHostFrameAsync();
                await process.SendAsync(RelayProtocol.Hello(
                    2, argv[0] == "python3" ? (byte)1 : (byte)2,
                    ushort.Parse(argv[^1], CultureInfo.InvariantCulture), process.Pid));
            });
        public event Action<int>? Exited;
        public ImmutableArray<string> Argv { get; }
        public uint Pid { get; } = 4242;
        public List<string> DisposeOrder { get; } = [];
        public bool ExitWhenInputDisposed { get; set; }
        public bool ThrowOnStart { get; set; }
        public bool ThrowOnDispose { get; set; }
        public bool DisposeOwnedStreams { get; set; } = true;
        public int DisposeHResult { get; set; }
        public ControlledWriteStream InputStream { get; }
        public ControlledReadStream OutputStream { get; }
        public ControlledReadStream ErrorStream { get; }
        public int DisposeCount => Volatile.Read(ref disposeCount);
        public TaskCompletionSource<int> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StartEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Stream Input => hasStarted ? InputStream : throw new InvalidOperationException();
        public Stream Output => hasStarted ? OutputStream : throw new InvalidOperationException();
        public Stream Error => hasStarted ? ErrorStream : throw new InvalidOperationException();
        public void Start()
        {
            StartEntered.TrySetResult();
            startGate?.Wait();
            if (ThrowOnStart)
                throw new IOException("start failed");
            hasStarted = true;
            Started.TrySetResult(0);
            if (started is not null) _ = started(this);
        }
        public void BlockStart() => startGate = new ManualResetEventSlim();
        public void ReleaseStart() => startGate?.Set();
        public Task<RelayFrame?> ReadHostFrameAsync() => InputStream.ReadFrameAsync();
        public Task SendAsync(RelayFrame frame) =>
            OutputStream.WriteAsync(RelayProtocol.Encode(frame)).AsTask();
        public void Exit(int code = 0, bool holdOutputOpen = false)
        {
            if (exited) return;
            exited = true;
            if (!holdOutputOpen)
            {
                OutputStream.Complete();
                ErrorStream.Complete();
            }
            Exited?.Invoke(code);
        }
        public void Dispose()
        {
            if (Interlocked.Increment(ref disposeCount) != 1) return;
            DisposeOrder.Add("process");
            if (DisposeOwnedStreams)
            {
                InputStream.Dispose();
                OutputStream.Dispose();
                ErrorStream.Dispose();
            }
            if (ThrowOnDispose) throw new IOException("process dispose failed");
        }
        private int disposeCount;
        private ManualResetEventSlim? startGate;
    }

    private sealed class ControlledReadStream : Stream
    {
        private readonly Channel<byte[]> data = Channel.CreateUnbounded<byte[]>();
        private byte[] current = [];
        private int offset;
        private bool disposed;
        private int readCount;
        public TaskCompletionSource ReadStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ReadCount => Volatile.Read(ref readCount);
        public int DisposeCount { get; private set; }
        public bool ThrowOnDispose { get; set; }
        public int DisposeHResult { get; set; }
        public event Action? Disposed;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public ValueTask WriteAsync(byte[] bytes) => data.Writer.WriteAsync(bytes.ToArray());
        public void Complete() => data.Writer.TryComplete();
        public void Fault(Exception exception) => data.Writer.TryComplete(exception);
        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref readCount);
            ReadStarted.TrySetResult();
            while (offset == current.Length)
            {
                if (!await data.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                    return 0;
                if (!data.Reader.TryRead(out current!)) continue;
                offset = 0;
            }
            int count = Math.Min(buffer.Length, current.Length - offset);
            current.AsMemory(offset, count).CopyTo(buffer);
            offset += count;
            return count;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true; DisposeCount++; data.Writer.TryComplete();
                Disposed?.Invoke();
                if (ThrowOnDispose) throw new IOException("read dispose failed")
                { HResult = DisposeHResult };
            }
            base.Dispose(disposing);
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class ControlledWriteStream : Stream
    {
        private readonly Channel<byte[]> writes = Channel.CreateUnbounded<byte[]>();
        private TaskCompletionSource? release;
        private bool disposed;
        public event Action? Disposed;
        public int DisposeCount { get; private set; }
        public bool ThrowOnDispose { get; set; }
        public int DisposeHResult { get; set; }
        public TaskCompletionSource WriteStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockWrites() =>
            release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ReleaseWrites() => release?.TrySetResult();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Write(byte[] buffer, int offset, int count) =>
            WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (release is not null)
            {
                WriteStarted.TrySetResult();
                await release.Task.ConfigureAwait(false);
            }
            await writes.Writer.WriteAsync(buffer.ToArray(), cancellationToken).ConfigureAwait(false);
        }
        public async Task<RelayFrame?> ReadFrameAsync()
        {
            byte[] bytes = await writes.Reader.ReadAsync();
            return RelayProtocol.Decode(bytes);
        }
        public void FailWrites() => writes.Writer.TryComplete(new IOException("write fault"));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true; DisposeCount++; writes.Writer.TryComplete();
                Disposed?.Invoke();
                if (ThrowOnDispose) throw new IOException("write dispose failed")
                { HResult = DisposeHResult };
            }
            base.Dispose(disposing);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object sync = new();
        private readonly List<ManualTimer> timers = [];
        private long timestamp;
        private DateTimeOffset utc = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() { lock (sync) return utc; }
        public override long GetTimestamp() { lock (sync) return timestamp; }
        public override long TimestampFrequency => 1_000_000_000;
        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            lock (sync) timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }
        public void Advance(TimeSpan amount)
        {
            List<ManualTimer> due;
            lock (sync)
            {
                timestamp += checked(amount.Ticks * 100);
                utc += amount;
                due = timers.Where(timer => timer.IsDue(timestamp)).ToList();
            }
            foreach (ManualTimer timer in due)
                timer.Fire(timestamp);
        }
        internal void Remove(ManualTimer timer)
        {
            lock (sync) timers.Remove(timer);
        }
    }

    private sealed class ManualTimer(
        ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private long due = -1, period;
        public bool Change(TimeSpan dueTime, TimeSpan periodTime)
        {
            due = ToTimestamp(dueTime);
            if (due >= 0) due += owner.GetTimestamp();
            period = ToTimestamp(periodTime);
            return true;
        }
        public bool IsDue(long now) => due >= 0 && due <= now;
        public void Fire(long now)
        {
            long next = period > 0 ? now + period : -1;
            due = next;
            callback(state);
        }
        private static long ToTimestamp(TimeSpan value) =>
            value == Timeout.InfiniteTimeSpan ? -1 : checked(value.Ticks * 100);
        public void Dispose() { due = -1; owner.Remove(this); }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
