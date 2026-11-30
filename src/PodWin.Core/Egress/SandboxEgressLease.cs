using System.Collections.Immutable;
using System.Security.Cryptography;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;

namespace PodWin.Core;

public enum EgressShutdownReason
{
    LeaseDisposed,
    SandboxDestroyed,
    SandboxStopped,
    SessionTerminated,
    OwnerDisposed,
    RelayExited,
    StdoutEnded,
    StreamFault,
    ProtocolViolation,
    RelayStalled,
    StartTimeout,
    StartFailed
}

public sealed class SandboxEgressLease : ISandboxNetworkEnforcementLease
{
    private readonly object sync = new();
    private readonly EgressServices services;
    private readonly CancellationTokenSource lifetime = new();
    private NetworkPolicy effective;
    private SandboxNetworkStatus status;
    private SandboxEgressTunnel? tunnel;
    private Task? startTask;
    private Task? shutdownTask;
    private Task? counterTask;
    private TaskCompletionSource? completion;
    private Func<uint, CancellationToken, Task<int>>? kill;
    private ImmutableDictionary<string, string> environment =
        ImmutableDictionary<string, string>
            .Empty
            .WithComparers(StringComparer.Ordinal);
    private SandboxEgressFailure startFailure;
    private EgressShutdownReason? reason;
    private int shutdown;
    private int lastPort;
    private long changedAt;

    public SandboxEgressLease(
        NetworkPolicy initial,
        EgressServices services)
    {
        effective = initial ??
            throw new ArgumentNullException(nameof(initial));
        this.services = services ??
            throw new ArgumentNullException(nameof(services));
        status = SandboxNetworkStatus.Disabled(initial);
        changedAt = services.Time.GetTimestamp();
    }

    public event Action? Changed;

    public SandboxNetworkStatus Status =>
        Volatile.Read(ref status);

    public NetworkPolicy EffectivePolicy
    {
        get
        {
            lock (sync)
            {
                return effective;
            }
        }
    }

    public ImmutableDictionary<string, string> ExecEnvironment =>
        Volatile.Read(ref environment);

    public int PendingLoopCount =>
        tunnel?.PendingLoopCount ?? 0;

    internal bool RequiresStart =>
        !EffectivePolicy.AllowedHosts.IsEmpty &&
        startTask is null;

    internal EgressShutdownReason? ShutdownReason
    {
        get
        {
            lock (sync)
            {
                return reason;
            }
        }
    }

    internal Task WaitForShutdownAsync()
    {
        lock (sync)
        {
            return shutdownTask ?? Task.CompletedTask;
        }
    }

    public bool TryAdd(string entry)
    {
        if (!NetworkPolicy.TryNormalizeEntry(entry, out string? normalized))
        {
            throw new ArgumentException(
                "The destination entry is invalid.",
                nameof(entry));
        }

        lock (sync)
        {
            if (effective.Covers(normalized) ||
                effective.AllowedHosts.Length >=
                    NetworkPolicy.MaxAllowedHosts)
            {
                return false;
            }

            effective = new(
            [
                ..effective.AllowedHosts,
                normalized
            ]);
            tunnel?.Broker?.SetPolicy(effective);
            status = status with
            {
                Destinations =
                [
                    ..effective.AllowedHosts.Order(
                        StringComparer.Ordinal)
                ]
            };
            return true;
        }
    }

    public Task StartAsync(
        Func<ImmutableArray<string>, ISandboxRelayProcess> createRelay,
        Func<uint, CancellationToken, Task<int>> killInContainer,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(createRelay);
        ArgumentNullException.ThrowIfNull(killInContainer);
        if (EffectivePolicy.AllowedHosts.IsEmpty)
        {
            return Task.CompletedTask;
        }

        bool claimed = false;
        TaskCompletionSource? started = null;
        CancellationToken lifetimeToken = default;
        Task task;
        lock (sync)
        {
            if (shutdownTask is not null)
            {
                return Task.FromException(
                    new SandboxEgressUnavailableException(
                        status.Failure == SandboxEgressFailure.None
                            ? SandboxEgressFailure.CapabilityUnavailable
                            : status.Failure));
            }

            kill = killInContainer;
            if (startTask is null)
            {
                lifetimeToken = lifetime.Token;
                started = new(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                startTask = started.Task;
                claimed = true;
            }

            task = startTask;
        }

        if (claimed)
        {
            _ = CompleteStartAsync(
                started!,
                createRelay,
                token,
                lifetimeToken);
        }

        return task;
    }

    private async Task CompleteStartAsync(
        TaskCompletionSource started,
        Func<ImmutableArray<string>, ISandboxRelayProcess> createRelay,
        CancellationToken token,
        CancellationToken lifetimeToken)
    {
        try
        {
            await StartCoreAsync(
                createRelay,
                token,
                lifetimeToken).ConfigureAwait(false);
            started.TrySetResult();
        }
        catch (OperationCanceledException exception)
        {
            started.TrySetCanceled(exception.CancellationToken);
        }
        catch (Exception exception)
        {
            started.TrySetException(exception);
        }
    }

    private async Task StartCoreAsync(
        Func<ImmutableArray<string>, ISandboxRelayProcess> createRelay,
        CancellationToken token,
        CancellationToken lifetimeToken)
    {
        using var linked =
            CancellationTokenSource.CreateLinkedTokenSource(
                token,
                lifetimeToken);
        linked.Token.ThrowIfCancellationRequested();
        lock (sync)
        {
            if (shutdown != 0)
            {
                throw new OperationCanceledException(
                    linked.Token);
            }

            status = status with
            {
                State = SandboxNetworkState.Starting
            };
        }

        RaiseChanged();
        bool onlyNoInterpreter = true;
        for (byte variant = 1; variant <= 2; variant++)
        {
            SandboxEgressTunnel? attempt = null;
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                lock (sync)
                {
                    if (shutdown != 0)
                    {
                        throw new OperationCanceledException(
                            linked.Token);
                    }
                }

                ushort port = NewPort();
                ISandboxRelayProcess process = createRelay(
                [
                    ..RelayScripts.Argv(variant, port)
                ]);
                attempt = new(
                    EffectivePolicy,
                    services,
                    process,
                    variant,
                    port,
                    value => ShutdownAsync(value),
                    CountersChanged);
                lock (sync)
                {
                    if (shutdown != 0)
                    {
                        throw new OperationCanceledException(
                            linked.Token);
                    }

                    tunnel = attempt;
                }

                await attempt
                    .StartAsync(linked.Token)
                    .ConfigureAwait(false);
                attempt.Broker?.SetPolicy(EffectivePolicy);
                token.ThrowIfCancellationRequested();
                lock (sync)
                {
                    if (shutdown != 0)
                    {
                        throw new OperationCanceledException(
                            linked.Token);
                    }

                    string url = $"http://127.0.0.1:{port}";
                    environment = ImmutableDictionary
                        .Create<string, string>(
                            StringComparer.Ordinal)
                        .Add("HTTPS_PROXY", url)
                        .Add("https_proxy", url)
                        .Add("HTTP_PROXY", url)
                        .Add("http_proxy", url)
                        .Add(
                            "NO_PROXY",
                            "localhost,127.0.0.1,::1")
                        .Add(
                            "no_proxy",
                            "localhost,127.0.0.1,::1");
                    status = status with
                    {
                        State = SandboxNetworkState.Active,
                        ProxyPort = port,
                        Failure = SandboxEgressFailure.None,
                        Counts = attempt.Broker!.Counts,
                        ByteBudgetExhausted =
                            attempt.Broker.ByteBudgetExhausted
                    };
                }

                RaiseChanged();
                return;
            }
            catch (SandboxCapabilityUnavailableException)
            {
                startFailure =
                    SandboxEgressFailure.CapabilityUnavailable;
                onlyNoInterpreter = false;
                await AbortAsync(attempt).ConfigureAwait(false);
                await ShutdownAsync(
                    EgressShutdownReason.StartFailed);
                throw new SandboxEgressUnavailableException(
                    startFailure);
            }
            catch (SandboxEgressUnavailableException exception)
            {
                await AbortAsync(attempt).ConfigureAwait(false);
                if (exception.Failure is
                    SandboxEgressFailure.ProtocolViolation or
                    SandboxEgressFailure.ListenFailed)
                {
                    startFailure = exception.Failure;
                    await ShutdownAsync(
                        exception.Failure ==
                            SandboxEgressFailure.ProtocolViolation
                            ? EgressShutdownReason.ProtocolViolation
                            : EgressShutdownReason.StartFailed);
                    throw;
                }

                if (exception.Failure !=
                    SandboxEgressFailure.NoInterpreter)
                {
                    onlyNoInterpreter = false;
                }
            }
            catch (OperationCanceledException)
            {
                await AbortAsync(attempt).ConfigureAwait(false);
                startFailure = SandboxEgressFailure.StartTimeout;
                if (shutdown == 0)
                {
                    await ShutdownAsync(
                        EgressShutdownReason.StartFailed,
                        confirmExit: false);
                }

                throw;
            }
            catch
            {
                await AbortAsync(attempt).ConfigureAwait(false);
            }
            finally
            {
                lock (sync)
                {
                    if (ReferenceEquals(tunnel, attempt) &&
                        status.State != SandboxNetworkState.Active &&
                        shutdown == 0)
                    {
                        tunnel = null;
                    }
                }
            }
        }

        startFailure = onlyNoInterpreter
            ? SandboxEgressFailure.NoInterpreter
            : SandboxEgressFailure.StartTimeout;
        await ShutdownAsync(
            startFailure == SandboxEgressFailure.StartTimeout
                ? EgressShutdownReason.StartTimeout
                : EgressShutdownReason.StartFailed);
        throw new SandboxEgressUnavailableException(startFailure);
    }

    public Task ShutdownAsync(
        EgressShutdownReason value,
        bool confirmExit = true)
    {
        SandboxEgressTunnel? current;
        Task task;
        lock (sync)
        {
            if (Interlocked.CompareExchange(
                    ref shutdown,
                    1,
                    0) != 0)
            {
                return shutdownTask!;
            }

            reason = value;
            completion = new(
                TaskCreationOptions.RunContinuationsAsynchronously);
            shutdownTask = task = completion.Task;
            current = tunnel;
            status = status with
            {
                State = value is
                    EgressShutdownReason.StartFailed or
                    EgressShutdownReason.StartTimeout or
                    EgressShutdownReason.ProtocolViolation
                    ? SandboxNetworkState.Failed
                    : SandboxNetworkState.Stopped,
                ProxyPort = null,
                Failure = FailureFor(value),
                Counts = current?.Broker?.Counts ??
                    status.Counts,
                ByteBudgetExhausted =
                    current?.Broker?.ByteBudgetExhausted ??
                    status.ByteBudgetExhausted
            };
            environment = ImmutableDictionary<string, string>
                .Empty
                .WithComparers(StringComparer.Ordinal);
        }

        try
        {
            lifetime.Cancel();
        }
        catch
        {
        }

        if (current is not null)
        {
            current.BeginShutdown(
                kill ?? RefuseKill,
                ShouldKill(value));
        }

        RaiseChanged();
        _ = FinishAsync(current, confirmExit);
        return task;
    }

    private async Task FinishAsync(
        SandboxEgressTunnel? current,
        bool confirmExit)
    {
        try
        {
            if (current is not null)
            {
                await current
                    .CompleteShutdownAsync(confirmExit)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
        }
        finally
        {
            try
            {
                lifetime.Dispose();
            }
            catch
            {
            }

            Report(reason, current);
            completion?.TrySetResult();
        }
    }

    private async Task AbortAsync(
        SandboxEgressTunnel? attempt)
    {
        if (attempt is not null)
        {
            await attempt
                .AbortAsync(kill ?? RefuseKill)
                .ConfigureAwait(false);
        }
    }

    private SandboxEgressFailure FailureFor(
        EgressShutdownReason value) =>
        value switch
        {
            EgressShutdownReason.StartFailed =>
                startFailure == SandboxEgressFailure.None
                    ? SandboxEgressFailure.NoInterpreter
                    : startFailure,
            EgressShutdownReason.StartTimeout =>
                SandboxEgressFailure.StartTimeout,
            EgressShutdownReason.ProtocolViolation =>
                SandboxEgressFailure.ProtocolViolation,
            EgressShutdownReason.StreamFault =>
                SandboxEgressFailure.StreamFault,
            EgressShutdownReason.RelayStalled =>
                SandboxEgressFailure.RelayStalled,
            EgressShutdownReason.RelayExited or
                EgressShutdownReason.StdoutEnded =>
                SandboxEgressFailure.RelayExited,
            _ => SandboxEgressFailure.None
        };

    private static bool ShouldKill(
        EgressShutdownReason value) =>
        value is
            EgressShutdownReason.RelayExited or
            EgressShutdownReason.StdoutEnded or
            EgressShutdownReason.StreamFault or
            EgressShutdownReason.ProtocolViolation or
            EgressShutdownReason.RelayStalled or
            EgressShutdownReason.LeaseDisposed or
            EgressShutdownReason.StartTimeout or
            EgressShutdownReason.StartFailed;

    private void CountersChanged()
    {
        bool changed;
        lock (sync)
        {
            if (tunnel?.Broker is null ||
                status.State != SandboxNetworkState.Active)
            {
                return;
            }

            SandboxNetworkCounts counts = tunnel.Broker.Counts;
            bool budget = tunnel.Broker.ByteBudgetExhausted;
            changed =
                status.Counts != counts ||
                status.ByteBudgetExhausted != budget;
            status = status with
            {
                Counts = counts,
                ByteBudgetExhausted = budget
            };
            if (!changed ||
                (counterTask is not null &&
                !counterTask.IsCompleted)
                )
            {
                return;
            }
        }

        long frequency = services.Time.TimestampFrequency;
        long elapsed =
            services.Time.GetTimestamp() - changedAt;
        if (elapsed >= frequency)
        {
            RaiseChanged();
            return;
        }

        lock (sync)
        {
            counterTask = PublishAsync(
                TimeSpan.FromSeconds(
                    (double)(frequency - elapsed) /
                    frequency));
        }
    }

    private async Task PublishAsync(TimeSpan delay)
    {
        try
        {
            await Task.Delay(
                delay,
                services.Time,
                lifetime.Token).ConfigureAwait(false);
            RaiseChanged();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void RaiseChanged()
    {
        changedAt = services.Time.GetTimestamp();
        try
        {
            Changed?.Invoke();
        }
        catch
        {
        }
    }

    private void Report(
        EgressShutdownReason? value,
        SandboxEgressTunnel? current)
    {
        SandboxNetworkEvent? item = value switch
        {
            EgressShutdownReason.ProtocolViolation =>
                SandboxNetworkEvent.ProtocolViolation,
            EgressShutdownReason.RelayExited or
                EgressShutdownReason.StdoutEnded or
                EgressShutdownReason.StreamFault or
                EgressShutdownReason.RelayStalled =>
                SandboxNetworkEvent.RelayFailed,
            EgressShutdownReason.StartFailed or
                EgressShutdownReason.StartTimeout =>
                SandboxNetworkEvent.RelayUnavailable,
            _ => null
        };
        if (item is null ||
            (item == SandboxNetworkEvent.ProtocolViolation &&
             current?.Broker?.Failure ==
                SandboxEgressFailure.ProtocolViolation))
        {
            return;
        }

        try
        {
            services.Reporter?.Report(
                item.Value,
                current?.ErrorCode);
        }
        catch
        {
        }
    }

    private ushort NewPort()
    {
        int value;
        do
        {
            value = RandomNumberGenerator.GetInt32(20_000, 60_000);
        }
        while (value == lastPort);

        lastPort = value;
        return checked((ushort)value);
    }

    private static Task<int> RefuseKill(
        uint pid,
        CancellationToken token) =>
        Task.FromException<int>(
            new SandboxCapabilityUnavailableException(
                "In-container kill is not supported by this container."));

    public ValueTask DisposeAsync() =>
        new(ShutdownAsync(EgressShutdownReason.LeaseDisposed));
}
