using System.Runtime.CompilerServices;

namespace PodWin.Core;

public sealed class OwnedSessionHelperLease : IAsyncDisposable
{
    private readonly WslcClient client;
    private readonly Action<OwnedSessionHelperLease> release;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim ownerOperationGate;
    private readonly Func<SessionState> ownerState;
    private readonly Func<bool> ownerDisposed;
    private readonly Action invalidateObservation;
    private readonly Func<CancellationToken> runningObservationEnded;
    private bool disposed;

    internal OwnedSessionHelperLease(
        WslcClient client,
        RuntimeSession target,
        Action<OwnedSessionHelperLease> release,
        SemaphoreSlim ownerOperationGate,
        Func<SessionState> ownerState,
        Func<bool> ownerDisposed,
        Action invalidateObservation,
        Func<CancellationToken> runningObservationEnded)
    {
        this.client = client;
        Target = target;
        this.release = release;
        this.ownerOperationGate = ownerOperationGate;
        this.ownerState = ownerState;
        this.ownerDisposed = ownerDisposed;
        this.invalidateObservation = invalidateObservation;
        this.runningObservationEnded = runningObservationEnded;
    }

    public RuntimeSession Target { get; }

    public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken) =>
        RunAsync(async token => await client.ReadInventoryAsync(
                Target, () => ownerState() == SessionState.Running, token).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The owned session is no longer confirmed running."),
            cancellationToken);

    public Task<ContainerLogs> ReadLogsAsync(ContainerSummary container, CancellationToken cancellationToken) =>
        RunAsync(token => client.ReadLogsAsync(Target, container, token), cancellationToken);

    public Task<ContainerInspect> InspectContainerAsync(string container, CancellationToken cancellationToken) =>
        RunAsync(token => client.InspectContainerAsync(Target, container, token), cancellationToken);

    public Task<ImageInspect> InspectImageAsync(string image, CancellationToken cancellationToken) =>
        RunAsync(token => client.InspectImageAsync(Target, image, token), cancellationToken);

    public Task<IReadOnlyList<VolumeSummary>> ReadVolumesAsync(CancellationToken cancellationToken) =>
        RunAsync(token => client.ReadVolumesAsync(Target, token), cancellationToken);

    public Task<VolumeInspect> InspectVolumeAsync(string volume, CancellationToken cancellationToken) =>
        RunAsync(token => client.InspectVolumeAsync(Target, volume, token), cancellationToken);

    public Task<IReadOnlyList<NetworkSummary>> ReadNetworksAsync(
        RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
        RunAsync(token => client.ReadNetworksAsync(Target, context, token), cancellationToken);

    public Task<NetworkInspect> InspectNetworkAsync(
        string network, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
        RunAsync(token => client.InspectNetworkAsync(Target, network, context, token), cancellationToken);

    public Task<IReadOnlyList<NetworkInspect>> InspectNetworksAsync(
        IReadOnlyList<string> networkIds, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
        RunAsync(token => client.InspectNetworksAsync(Target, networkIds, context, token), cancellationToken);

    /// <param name="skipWhenBusy">
    /// Refuse with <see cref="SessionOperationBusyException"/> instead of waiting when another operation holds the
    /// owner gate. A repeating read uses it, so it never queues behind a long operation.
    /// </param>
    /// <param name="limit">
    /// The time limit of the read. A read that it ends has failed. A read that the caller cancels has not, and leaves the
    /// session confirmed running: closing the event dialog says nothing about the session.
    /// </param>
    internal async IAsyncEnumerable<T> ReadTelemetryAsync<T>(
        Func<Action, CancellationToken, IAsyncEnumerable<WslcJsonLineStreamItem<T>>> read,
        bool skipWhenBusy,
        CancellationToken limit,
        [EnumeratorCancellation] CancellationToken cancellationToken) where T : class
    {
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit);
        await gate.WaitAsync(bounded.Token).ConfigureAwait(false);
        var ownerGateHeld = false;
        void ReleaseOwnerGate()
        {
            if (!ownerGateHeld)
                return;
            ownerGateHeld = false;
            ownerOperationGate.Release();
        }
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (skipWhenBusy)
            {
                if (!await ownerOperationGate.WaitAsync(0, bounded.Token).ConfigureAwait(false))
                    throw new SessionOperationBusyException();
            }
            else
            {
                await ownerOperationGate.WaitAsync(bounded.Token).ConfigureAwait(false);
            }
            ownerGateHeld = true;
            ObjectDisposedException.ThrowIf(ownerDisposed(), this);
            if (ownerState() != SessionState.Running)
                throw new InvalidOperationException("The owned session must be confirmed running before reading.");
            var ownerEnded = runningObservationEnded();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(bounded.Token, ownerEnded);
            // Hold the owner gate through readiness and process start, not a blocking event read.
            await using var reader = read(ReleaseOwnerGate, linked.Token).GetAsyncEnumerator(linked.Token);
            while (true)
            {
                bool hasNext;
                T? value;
                try
                {
                    hasNext = await reader.MoveNextAsync().ConfigureAwait(false);
                    linked.Token.ThrowIfCancellationRequested();
                    value = hasNext ? reader.Current.Value : null;
                    if (hasNext && (reader.Current.Diagnostic is not null || value is null))
                        throw new InvalidDataException($"WSLc telemetry record {reader.Current.LineNumber} was malformed.");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && ownerEnded.IsCancellationRequested)
                {
                    throw new InvalidOperationException("The owned session is no longer confirmed running.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    invalidateObservation();
                    throw;
                }
                if (!hasNext)
                    break;
                yield return value!;
            }
        }
        finally
        {
            ReleaseOwnerGate();
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed)
                return;
            disposed = true;
            release(this);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            await ownerOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(ownerDisposed(), this);
                if (ownerState() != SessionState.Running)
                    throw new InvalidOperationException("The owned session must be confirmed running before reading.");
                try { return await operation(cancellationToken).ConfigureAwait(false); }
                // The caller stopped the read, which says nothing about the session.
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch { invalidateObservation(); throw; }
            }
            finally
            {
                ownerOperationGate.Release();
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
