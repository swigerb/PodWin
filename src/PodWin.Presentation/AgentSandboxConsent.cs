using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public interface IAgentSandboxDispatcher
{
    bool TryEnqueue(Action action);
}

public interface IAgentSandboxDialogs
{
    Task<bool> ConfirmEnableAsync(CancellationToken token);
    Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
        ImmutableArray<string> argv, CancellationToken token);
}

public interface IAgentMcpController
{
    event EventHandler? Changed;
    bool IsEnabled { get; }
    string Status { get; }
    string ClientConfiguration { get; }
    AgentMcpState State { get; }
    Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token);
    Task DisableAsync(CancellationToken token);
}

// Each enable/disable transition invalidates pending dialogs. No persisted preference is authority.
public sealed class AgentSandboxSession
{
    private long revision;
    private long createFailureRevision;
    private int createFailureCause;
    private int enabled;
    public long Revision => Interlocked.Read(ref revision);
    public long CreateFailureRevision => Interlocked.Read(ref createFailureRevision);
    /// <summary>The user-fixable cause of the latest create failure, or None.</summary>
    public WslcSdkFailure CreateFailureCause => (WslcSdkFailure)Volatile.Read(ref createFailureCause);
    public bool IsEnabled => Volatile.Read(ref enabled) != 0;
    public event EventHandler? CreateFailureChanged;

    public void SetEnabled(bool value)
    {
        Interlocked.Increment(ref revision);
        Volatile.Write(ref enabled, value ? 1 : 0);
    }

    public void ReportCreateFailure() => ReportCreateFailure(WslcSdkFailure.None);

    public void ReportCreateFailure(WslcSdkFailure cause)
    {
        Volatile.Write(ref createFailureCause, (int)cause);
        Interlocked.Increment(ref createFailureRevision);
        if (CreateFailureChanged is not { } changed)
            return;
        List<Exception>? failures = null;
        foreach (EventHandler observer in changed.GetInvocationList())
        {
            try { observer(this, EventArgs.Empty); }
            catch (Exception ex) { (failures ??= []).Add(ex); }
        }
        if (failures is null)
            return;
        if (failures.Count == 1)
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        throw new AggregateException(failures);
    }
}

// allowedNow, when it is given, answers which hosts the person allows at the moment of the question. A Create that names a host
// that is no longer allowed is refused before its dialog is shown and again after the person approved it, so that a host that
// was removed in Settings meanwhile is never enforced. It is not given while approved destinations are unavailable, where a
// request is read as it was in 1.6.0.
public sealed class AgentSandboxConsent(
    AgentSandboxSession session, IAgentSandboxDialogs dialogs, IAgentSandboxDispatcher dispatcher,
    Func<NetworkPolicy?>? allowedNow = null) : ISandboxAuthorizer
{
    private readonly AsyncLocal<KillAuthority?> killAuthority = new();
    internal AgentSandboxSession Session => session;

    public async Task KillFromUserActionAsync(ISandboxManager manager, Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var previous = killAuthority.Value;
        var authority = new KillAuthority(id, token);
        killAuthority.Value = authority;
        try { await manager.KillAsync(id, token); }
        finally
        {
            Interlocked.Exchange(ref authority.Consumed, 1);
            killAuthority.Value = previous;
        }
    }

    public async Task<ISandboxAuthorizationLease?> AuthorizeAsync(SandboxOperation operation, SandboxConfig config,
        Guid id, ImmutableArray<string> argv, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Local emergency stop authority is independent of MCP listener admission.
        if (operation == SandboxOperation.Kill)
        {
            var authority = killAuthority.Value;
            if (authority is null || authority.Id != id ||
                Interlocked.Exchange(ref authority.Consumed, 1) != 0)
                throw new SandboxConsentRequiredException("Kill requires a fresh click on this exact sandbox row.");
            authority.Token.ThrowIfCancellationRequested();
            token.ThrowIfCancellationRequested();
            return new Lease();
        }
        var revision = session.Revision;
        if (!session.IsEnabled)
            throw new SandboxConsentRequiredException("Enable the listener for this launch before authorizing a request.");
        RefuseAHostThatIsNoLongerAllowed(operation, config);
        if (!await OnDispatcherAsync(dispatcher,
            () => dialogs.ConfirmOperationAsync(operation, config, id, argv, token), token))
            throw new SandboxConsentRequiredException("The operation was not authorized.");
        token.ThrowIfCancellationRequested();
        if (!session.IsEnabled || session.Revision != revision)
            throw new SandboxConsentRequiredException("The listener changed while consent was pending; request refused.");
        RefuseAHostThatIsNoLongerAllowed(operation, config);
        return new Lease();
    }

    // The dialog marked these hosts as allowed by the person when it was built. The person may have removed one in Settings
    // before the dialog appeared or while it was open, and an approval does not bring it back.
    private void RefuseAHostThatIsNoLongerAllowed(SandboxOperation operation, SandboxConfig config)
    {
        if (operation != SandboxOperation.Create || allowedNow?.Invoke() is not { } allowed)
            return;
        var hosts = config.NetworkPolicy.AllowedHosts;
        if (!hosts.IsDefaultOrEmpty && hosts.Any(host => !allowed.Covers(host)))
            throw new SandboxConsentRequiredException(
                "A destination of this request is no longer allowed in Settings; request refused.");
    }

    internal static Task<T> OnDispatcherAsync<T>(IAgentSandboxDispatcher dispatcher,
        Func<Task<T>> action, CancellationToken token)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dispatcher.TryEnqueue(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(await action());
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(token); }
            catch (Exception ex) { completion.TrySetException(ex); }
        }))
            completion.TrySetException(new SandboxConsentRequiredException("The UI dispatcher is unavailable."));
        return completion.Task.WaitAsync(token);
    }

    private sealed class KillAuthority(Guid id, CancellationToken token)
    {
        public Guid Id { get; } = id;
        public CancellationToken Token { get; } = token;
        public int Consumed;
    }

    private sealed class Lease : ISandboxAuthorizationLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
