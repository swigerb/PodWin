namespace PodWin.Core;

public enum SessionState { Unknown, Stopped, Running }

/// <summary>
/// A single, already-proven SDK owner lifetime, not a session selected by name.
/// Implementations must retain the owner, reject replacements, preserve disks, and never fall back
/// to the default session. Target identifies the consent subject; it is not ownership evidence.
/// </summary>
public interface IOwnedSessionRuntime
{
    /// <summary>Immutable, nonconnecting metadata for the retained owner.</summary>
    RuntimeSession Target { get; }

    /// <summary>Observe without connecting or starting a VM; registration presence is not Running.</summary>
    Task<SessionState> ObserveAsync(CancellationToken cancellationToken);
    /// <summary>Start only this owner, never create/recreate; return observed state, not requested state.</summary>
    Task<SessionState> StartAsync(CancellationToken cancellationToken);
    /// <summary>Terminate only this owner, retaining disks; return observed state or Unknown.</summary>
    Task<SessionState> TerminateAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Consent and state boundary for one owner lifetime. Constructing it performs no runtime work.
/// The UI supplies the exact target only after a specific Start action or termination confirmation.
/// This neither creates an owner nor authorizes inventory, adoption, creation, or deletion.
/// </summary>
public sealed class SessionLifecycle
{
    private readonly IOwnedSessionRuntime runtime;
    private readonly Func<SessionState>? ownerState;
    private readonly Action? invalidateStartEvidence;
    private int operationInProgress;
    private int state = (int)SessionState.Unknown;

    public SessionLifecycle(IOwnedSessionRuntime runtime) : this(runtime, null, null) { }

    internal SessionLifecycle(IOwnedSessionRuntime runtime, Func<SessionState>? ownerState, Action? invalidateStartEvidence)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var target = runtime.Target;
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Name);
        if (target.Id < 0 || target.Name.StartsWith('-'))
            throw new ArgumentException("An exact owned session target is required.", nameof(runtime));
        this.runtime = runtime;
        this.ownerState = ownerState;
        this.invalidateStartEvidence = invalidateStartEvidence;
        Target = target;
    }

    public RuntimeSession Target { get; }
    public SessionState State
    {
        get
        {
            var current = (SessionState)Volatile.Read(ref state);
            var owner = ownerState?.Invoke();
            if (owner == SessionState.Stopped)
                return SessionState.Stopped;
            return current == SessionState.Running && ownerState is not null && owner != SessionState.Running
                ? SessionState.Unknown : current;
        }
        private set => Volatile.Write(ref state, (int)value);
    }

    public Task<SessionState> ObserveAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(runtime.ObserveAsync, cancellationToken);

    /// <summary>
    /// The operation must invoke the supplied callback once its owner gate is acquired and before any read.
    /// A rejection before that point (Busy or already canceled) leaves the public state untouched.
    /// </summary>
    internal Task<SessionState> ObserveConsentedAsync(Func<Action, CancellationToken, Task<SessionState>> operation,
        CancellationToken cancellationToken) =>
        ExecuteAsync((admitted, _) => operation(admitted, cancellationToken), CancellationToken.None);

    public async Task<SessionState> StartAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
    {
        if (confirmedTarget != Target)
            throw new InvalidOperationException("Explicit consent for this exact session is required.");
        try { return await ExecuteAsync(runtime.StartAsync, cancellationToken).ConfigureAwait(false); }
        catch { invalidateStartEvidence?.Invoke(); throw; }
    }

    public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
        MutateAsync(confirmedTarget, runtime.TerminateAsync, cancellationToken);

    private Task<SessionState> MutateAsync(
        RuntimeSession? confirmedTarget, Func<CancellationToken, Task<SessionState>> operation,
        CancellationToken cancellationToken)
    {
        if (confirmedTarget != Target)
            throw new InvalidOperationException("Explicit consent for this exact session is required.");
        return ExecuteAsync(operation, cancellationToken);
    }

    private Task<SessionState> ExecuteAsync(
        Func<CancellationToken, Task<SessionState>> operation, CancellationToken cancellationToken) =>
        ExecuteAsync((admitted, token) =>
        {
            admitted();
            return operation(token);
        }, cancellationToken);

    private async Task<SessionState> ExecuteAsync(
        Func<Action, CancellationToken, Task<SessionState>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Reject overlap rather than queuing an action whose confirmation could become stale.
        if (Interlocked.CompareExchange(ref operationInProgress, 1, 0) != 0)
            throw new InvalidOperationException("A session operation is already in progress.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previousState = State;
            if (runtime.Target != Target)
            {
                State = SessionState.Unknown;
                throw new InvalidOperationException("The owned session target changed.");
            }
            SessionState observed;
            try
            {
                observed = await operation(() => State = SessionState.Unknown, cancellationToken).ConfigureAwait(false);
            }
            catch (SessionOperationBusyException)
            {
                State = previousState;
                throw;
            }
            // A cancellation after dispatch cannot prove that the remote operation did not happen.
            cancellationToken.ThrowIfCancellationRequested();
            if (runtime.Target != Target)
                throw new InvalidOperationException("The owned session target changed.");
            State = Enum.IsDefined(observed) ? observed : SessionState.Unknown;
            return State;
        }
        finally
        {
            Volatile.Write(ref operationInProgress, 0);
        }
    }
}
