using System.Collections.Immutable;
using PodWin.Core.Contracts;

namespace PodWin.Core;

// Core implementation of the sandbox session owner built only on the native
// seam. The manager calls CreateContainerAsync, ExecuteAsync, and KillAsync while
// holding a lock, so every async method does only cheap validation synchronously
// and runs all native calls inside Task.Run, returning the task immediately.
// The window asks from its own thread, and that thread may not call WSLc: the container was created on a pool
// thread, and WSLc 3.1.0 answers any other kind of thread with RPC_E_WRONG_THREAD (0x8001010E), even for the ID.
public sealed class NativeSandboxOwner : ISandboxSessionOwner, ISandboxEgressOwner
{
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);

    private readonly object sync = new();
    private readonly ISandboxNativeSession session;
    private readonly Action onSessionTerminated;

    private ISandboxNativeContainer? container;
    // Read once, where the container was created, so that the check of a request never asks WSLc.
    private string? containerId;
    private SandboxEgressLease? egress;
    private bool creating;
    private bool terminated;
    private bool disposed;

    public event Action? Terminated;

    public NativeSandboxOwner(ISandboxNativeSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.session = session;
        onSessionTerminated = () =>
        { SandboxEgressLease? retained;lock(sync){terminated=true;retained=egress;}
            if(retained is not null)_=retained.ShutdownAsync(EgressShutdownReason.SessionTerminated);
            Terminated?.Invoke();
        };
        session.Terminated += onSessionTerminated;
    }

    public void Start()
    {
        session.Start();
        lock (sync)
        {
            terminated = false;
        }
    }

    public void Terminate()
    {
        session.Terminate();
    }

    public SessionState ObserveState()
    {
        ISandboxNativeContainer? observed;
        bool isTerminated;
        bool isDisposed;
        lock (sync)
        {
            observed = container;
            isTerminated = terminated;
            isDisposed = disposed;
        }
        if (isDisposed || isTerminated || observed is null)
            return SessionState.Unknown;
        // Only the Terminated event establishes Stopped; observation never does.
        return observed.IsRunning ? SessionState.Running : SessionState.Unknown;
    }

    private ISandboxNativeContainer RequireRetained(string exactContainerId)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (container is null || !string.Equals(containerId, exactContainerId, StringComparison.Ordinal))
                throw new InvalidOperationException("The container is not owned by this sandbox.");
            return container;
        }
    }

    public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token)
        => CreateContainerAsync(config, null, token);

    private Task<string> CreateContainerAsync(
        SandboxConfig config, SandboxEgressLease? network, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(config);
        token.ThrowIfCancellationRequested();
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (container is not null || creating)
                throw new InvalidOperationException("A sandbox container already exists.");
            creating = true;
        }

        return Task.Run(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                await session.PullImageAsync(config.Image, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var c = session.CreateContainer(config.Image, networkDisabled: true);
                try
                {
                    token.ThrowIfCancellationRequested();
                    c.Start();
                    var id = c.Id;
                    if (string.IsNullOrWhiteSpace(id) || !c.IsRunning)
                        throw new IOException("The sandbox container did not reach a confirmed running state.");
                    if(network is not null)await network.StartAsync(argv=>c.CreateRelayProcess(argv),
                        c.KillInContainerAsync,token).ConfigureAwait(false);
                    lock (sync)
                    {
                        ObjectDisposedException.ThrowIf(disposed, this);
                        container = c;
                        containerId = id;
                        egress = network;
                    }
                    return id;
                }
                catch
                {
                    if(network is not null)try{await network.ShutdownAsync(
                        EgressShutdownReason.StartFailed).ConfigureAwait(false);}catch{}
                    // A failed start or unconfirmed state must not leave a retained container behind.
                    try { c.Delete(force: true); } catch { }
                    c.Dispose();
                    throw;
                }
            }
            finally
            {
                lock (sync)
                {
                    creating = false;
                }
            }
        }, CancellationToken.None);
    }

    Task<string> ISandboxEgressOwner.CreateContainerAsync(
        SandboxConfig config,SandboxEgressLease egress,CancellationToken token)
    {ArgumentNullException.ThrowIfNull(egress);return CreateContainerAsync(config,egress,token);}

    public Task AttachEgressAsync(string exactContainerId,SandboxEgressLease egress,CancellationToken token)
    {ArgumentNullException.ThrowIfNull(egress);var c=RequireRetained(exactContainerId);lock(sync)
      {if(this.egress is not null&&!ReferenceEquals(this.egress,egress))throw new InvalidOperationException(
          "A sandbox egress lease already exists.");this.egress=egress;}
      return Task.Run(()=>egress.StartAsync(argv=>c.CreateRelayProcess(argv),c.KillInContainerAsync,token),
          CancellationToken.None);}

    public Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command, SandboxLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var c = RequireRetained(exactContainerId);
        return Task.Run(()=>SandboxCommandRunner.RunAsync(c,command,limits,token,
            environment:Volatile.Read(ref egress)?.ExecEnvironment),CancellationToken.None);
    }

    public Task KillAsync(string exactContainerId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var c = RequireRetained(exactContainerId);
        return Task.Run(async () =>
        { Task teardown=Volatile.Read(ref egress)?.ShutdownAsync(
              EgressShutdownReason.SandboxStopped)??Task.CompletedTask;
            try
            {
                try{c.Stop(SandboxNativeSignal.Kill,StopTimeout);}catch(Exception)when(!c.IsRunning){}
                if(c.IsRunning)throw new IOException("The sandbox container could not be confirmed stopped.");
            }
            finally{await teardown.ConfigureAwait(false);}
        }, CancellationToken.None);
    }

    public Task DestroyAsync(string exactContainerId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var c = RequireRetained(exactContainerId);
        return Task.Run(async () =>
        { await (Volatile.Read(ref egress)?.ShutdownAsync(EgressShutdownReason.SandboxDestroyed)
              ??Task.CompletedTask).ConfigureAwait(false);
            try
            {
                if (c.IsRunning)
                    c.Stop(SandboxNativeSignal.Kill, StopTimeout);
            }
            catch (Exception)
            {
                // A stop failure must not prevent deletion.
            }
            c.Delete(force: true);
            lock (sync)
            {
                if (ReferenceEquals(container, c))
                    (container, containerId) = (null, null);
            }
            c.Dispose();
        }, CancellationToken.None);
    }

    public void Dispose()
    {
        ISandboxNativeContainer? toDispose;
        SandboxEgressLease? retainedEgress;
        lock (sync)
        {
            if (disposed)
                return;
            disposed = true;
            toDispose = container;
            retainedEgress = egress;
            (container, containerId) = (null, null);
            egress = null;
        }
        session.Terminated -= onSessionTerminated;
        Terminated = null;
        if(retainedEgress is not null)_=retainedEgress.ShutdownAsync(
            EgressShutdownReason.OwnerDisposed,confirmExit:false);
        toDispose?.Dispose();
        session.Dispose();
    }
}
