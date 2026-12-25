using System.Runtime.CompilerServices;

namespace PodWin.Core;

/// <summary>Explicitly consented telemetry for one retained Running owner; construction never connects.</summary>
public sealed class OwnedRuntimeTelemetry(
    OwnedSessionService owner,
    string executable,
    IRuntimePrerequisites prerequisites,
    IReadOnlyList<string>? executablePrefixArguments = null,
    WslcJsonLineReaderOptions? readerOptions = null,
    int maxStandardErrorBytes = 65_536,
    TimeSpan? statsReadLimit = null,
    TimeProvider? timeProvider = null)
{
    /// <summary>
    /// How long one stats snapshot may take, like every other one-shot WSLc read. A hung process then ends as a
    /// failure instead of freezing a repeating read that says it is reading.
    /// </summary>
    public static readonly TimeSpan StatsReadLimit = TimeSpan.FromSeconds(30);

    private readonly TimeSpan statsLimit = statsReadLimit ?? StatsReadLimit;
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public RuntimeSession? Target =>
        owner.Lifecycle is { State: SessionState.Running } lifecycle ? lifecycle.Target : null;

    /// <summary>
    /// One finite snapshot of running containers, applied only after successful process exit. It never waits for an
    /// operation that holds the owner gate: it refuses with <see cref="SessionOperationBusyException"/>. A snapshot
    /// that has not finished after <see cref="StatsReadLimit"/> is stopped and fails with a <see cref="TimeoutException"/>.
    /// </summary>
    public async Task<IReadOnlyList<ContainerStatsSample>> ReadStatsSnapshotAsync(
        RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
    {
        List<ContainerStatsSample> samples = [];
        using var limit = new CancellationTokenSource(statsLimit, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            await foreach (var sample in ReadAsync(confirmedTarget, RuntimeOperation.JsonStats,
                ["container", "stats", "--no-trunc"], WslcJson.ParseStatsLine,
                skipWhenBusy: true, limit.Token, cancellationToken).ConfigureAwait(false))
                samples.Add(sample);
            linked.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"WSLc did not finish within {statsLimit.TotalSeconds:0} seconds.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return samples.AsReadOnly();
    }

    /// <summary>Bind specific event-read consent. Enumeration, not binding, acquires the helper and starts the process.</summary>
    public IRuntimeEventSource CreateEventSource(RuntimeSession? confirmedTarget) =>
        new EventSource(this, confirmedTarget);

    private async IAsyncEnumerable<T> ReadAsync<T>(
        RuntimeSession? confirmedTarget, RuntimeOperation operation, IReadOnlyList<string> arguments,
        Func<string, T> parseLine, bool skipWhenBusy, CancellationToken limit,
        [EnumeratorCancellation] CancellationToken cancellationToken) where T : class
    {
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit);
        bounded.Token.ThrowIfCancellationRequested();
        if (Target is not { } target || target != confirmedTarget)
            throw new InvalidOperationException("Explicit consent for this exact Running owner is required.");
        await using var helper = await owner.AcquireHelperLeaseAsync(confirmedTarget, bounded.Token).ConfigureAwait(false);
        await foreach (var value in helper.ReadTelemetryAsync(
            (started, token) => WslcProcessStreamReader.ReadCoreAsync(
                executable, helper.Target, confirmedTarget, prerequisites, operation, arguments, parseLine,
                executablePrefixArguments, maxStandardErrorBytes, readerOptions, started, token),
            skipWhenBusy, limit, cancellationToken).ConfigureAwait(false))
            yield return value;
    }

    private sealed class EventSource(OwnedRuntimeTelemetry telemetry, RuntimeSession? confirmedTarget) : IRuntimeEventSource
    {
        public IAsyncEnumerable<RuntimeEvent> SubscribeAsync(CancellationToken cancellationToken) =>
            telemetry.ReadAsync(confirmedTarget, RuntimeOperation.JsonEvents,
                ["system", "events"], WslcJson.ParseEvent, skipWhenBusy: false, CancellationToken.None, cancellationToken);
    }
}
