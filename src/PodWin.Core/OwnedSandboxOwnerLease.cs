using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

// Retains one sandbox owner lease for a single exact owned session. The lease
// exposes a typed owner proxy that tracks active operations; the native owner
// and storage cannot release until active create/execute/kill/destroy finish.
// A stale or disposed lease never dispatches. Disposal drains active operations
// and then releases the lease back to the owning service; it never deletes storage.
public sealed class OwnedSandboxOwnerLease : IAsyncDisposable
{
    private readonly Action<OwnedSandboxOwnerLease> release;
    private readonly object opLock = new();
    private readonly OperationTrackedOwner proxy;
    private readonly Func<bool> isShuttingDown;
    private int activeOperations;
    private TaskCompletionSource? drained;
    private bool disposed;
    private Task? disposalTask;

    internal OwnedSandboxOwnerLease(ISandboxSessionOwner owner, RuntimeSession target,
        Action<OwnedSandboxOwnerLease> release, Func<bool> isShuttingDown)
    {
        Target = target;
        this.release = release;
        this.isShuttingDown = isShuttingDown;
        proxy = new OperationTrackedOwner(owner, BeginOperation, EndOperation);
    }

    /// <summary>The typed sandbox owner proxy; the only owner surface exposed through Core.</summary>
    public ISandboxSessionOwner Owner => proxy;

    /// <summary>The exact owned session identity this lease is pinned to.</summary>
    public RuntimeSession Target { get; }

    public ValueTask DisposeAsync()
    {
        lock (opLock)
        {
            disposed = true;
            disposalTask ??= DrainAndReleaseAsync(activeOperations > 0 ? drained?.Task : null);
            return new ValueTask(disposalTask);
        }
    }

    private async Task DrainAndReleaseAsync(Task? drainTask)
    {
        if (drainTask is not null)
            await drainTask.ConfigureAwait(false);
        release(this);
    }

    private void BeginOperation()
    {
        lock (opLock)
        {
            ObjectDisposedException.ThrowIf(disposed || isShuttingDown(), this);
            if (activeOperations++ == 0)
                drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void EndOperation()
    {
        TaskCompletionSource? toComplete = null;
        lock (opLock)
        {
            activeOperations--;
            if (activeOperations == 0 && drained is not null)
            {
                toComplete = drained;
                drained = null;
            }
        }
        toComplete?.TrySetResult();
    }

    // Wraps the raw owner and tracks every operation so the owning service can
    // drain active work before releasing the native owner and storage. A disposed
    // lease never dispatches. Kill is not serialized behind normal work; only the
    // active-operation count is tracked, so the service shutdown can drain safely.
    private sealed class OperationTrackedOwner(
        ISandboxSessionOwner raw, Action begin, Action end)
        : ISandboxSessionOwner, ISandboxEgressOwner
    {
        public event Action? Terminated
        {
            add
            {
                begin();
                try { raw.Terminated += value; }
                finally { end(); }
            }
            remove
            {
                begin();
                try { raw.Terminated -= value; }
                finally { end(); }
            }
        }

        public void Start()
        {
            begin();
            try { raw.Start(); }
            finally { end(); }
        }

        public SessionState ObserveState()
        {
            begin();
            try { return raw.ObserveState(); }
            finally { end(); }
        }

        public void Terminate()
        {
            begin();
            try { raw.Terminate(); }
            finally { end(); }
        }

        public void Dispose()
        {
            // The raw owner is disposed by the owning service, never by the proxy.
        }

        public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token)
            => TrackAsync(() => raw.CreateContainerAsync(config, token));

        public Task<string> CreateContainerAsync(
            SandboxConfig config, SandboxEgressLease egress, CancellationToken token)
            => TrackAsync(()=>EgressOwner().CreateContainerAsync(config,egress,token));

        public Task AttachEgressAsync(
            string exactContainerId, SandboxEgressLease egress, CancellationToken token)
            => Track(()=>EgressOwner().AttachEgressAsync(exactContainerId,egress,token));

        public Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command, SandboxLimits limits, CancellationToken token)
            => TrackAsync(() => raw.ExecuteAsync(exactContainerId, command, limits, token));

        public Task KillAsync(string exactContainerId, CancellationToken token)
            => Track(() => raw.KillAsync(exactContainerId, token));

        public Task DestroyAsync(string exactContainerId, CancellationToken token)
            => Track(() => raw.DestroyAsync(exactContainerId, token));

        private ISandboxEgressOwner EgressOwner()=>raw as ISandboxEgressOwner??throw
            new SandboxCapabilityUnavailableException("Network destinations are not supported by this owner.");

        private async Task<T> TrackAsync<T>(Func<Task<T>> operation)
        {
            begin();
            try { return await operation().ConfigureAwait(false); }
            finally { end(); }
        }

        private async Task Track(Func<Task> operation)
        {
            begin();
            try { await operation().ConfigureAwait(false); }
            finally { end(); }
        }
    }
}
