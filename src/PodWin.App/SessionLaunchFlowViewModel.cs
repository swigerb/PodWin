using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

public enum SessionLaunchAction { Create, Reconnect, Observe, Terminate }
public enum SessionPickerConnectionTarget { External, Owned, Invalid }
public enum SessionDiscoveryState { NotStarted, Discovering, Failed, Succeeded }

internal static class RetainedSessionRequestResolver
{
    public static SessionCreationRequest Resolve(
        ISessionStorage storage, SettingsViewModel settings, SessionCreationRequest legacyRequest) =>
        ResolveWithStatus(storage, settings, legacyRequest).Request;

    public static RetainedSessionRequestResolution ResolveWithStatus(
        ISessionStorage storage, SettingsViewModel settings, SessionCreationRequest legacyRequest)
    {
        try
        {
            return new(
                storage.ReadRetainedSessionRequest() ?? settings.CurrentOwnedSession(legacyRequest),
                false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and
            not AccessViolationException and not StackOverflowException)
        {
            return new(settings.CurrentOwnedSession(legacyRequest), true);
        }
    }

    public static RetainedSessionProbeOutcome NormalizeProbeOutcome(
        RetainedSessionProbeOutcome outcome, bool storageReadFailed) =>
        outcome.State == RetainedSessionProbeResult.None && storageReadFailed
            ? new(RetainedSessionProbeResult.Unknown, null)
            : outcome;
}

internal readonly record struct RetainedSessionRequestResolution(
    SessionCreationRequest Request, bool StorageReadFailed);

public enum SessionLaunchFlowState
{
    Ready, AwaitingConsent, ConsentDeclined, Launching, ReadyForObservation,
    Observing, Terminating, Running, Stopped, OutcomeUnknown, Failed, Canceled, Busy
}

public readonly record struct OwnedSessionCreateCompletion(
    SessionLaunchFlowState State, Exception? ConnectionFailure);

public static class OwnedSessionCreateCompletionPolicy
{
    public static async Task<OwnedSessionCreateCompletion> CompleteAsync(
        SessionLaunchFlowState state,
        bool shouldConnect,
        Func<Task<bool>> persistOwnership,
        Func<Task> connect,
        Action connected,
        CancellationToken cancellationToken)
    {
        if (state is SessionLaunchFlowState.Running or SessionLaunchFlowState.ReadyForObservation or
                SessionLaunchFlowState.OutcomeUnknown or SessionLaunchFlowState.Stopped)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await persistOwnership())
                return new(state, null);
        }

        if (!shouldConnect)
            return new(state, null);

        try
        {
            await connect();
            connected();
            return new(SessionLaunchFlowState.Running, null);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new(state, failure);
        }
    }
}

public sealed record SessionLaunchConfirmation(
    SessionLaunchAction Action, ConsentContent Content,
    SessionCreationRequest? Request, RuntimeSession? Target)
{
    public string Title => Content.Title;
}

public interface ISessionLaunchFlowActions
{
    event Action<SessionState>? StateChanged;
    RuntimeSession? Target { get; }
    SessionState State { get; }
    Task<SessionLaunchOutcome> CreateAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken);
    Task<SessionLaunchOutcome> ReconnectAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken);
    Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken);
    Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken);
}

public sealed class OwnedSessionLaunchFlowActions(
    OwnedSessionService ownedSession, SessionLaunchCoordinator launch) : ISessionLaunchFlowActions
{
    public event Action<SessionState>? StateChanged
    {
        add => ownedSession.StateChanged += value;
        remove => ownedSession.StateChanged -= value;
    }

    public RuntimeSession? Target => ownedSession.Lifecycle?.Target;
    public SessionState State => ownedSession.Lifecycle?.State ?? SessionState.Unknown;

    public Task<SessionLaunchOutcome> CreateAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken) =>
        launch.CreateAsync(request, confirmedRequest, cancellationToken);

    public Task<SessionLaunchOutcome> ReconnectAsync(
        SessionCreationRequest request, SessionCreationRequest? confirmedRequest, CancellationToken cancellationToken) =>
        launch.ReconnectAsync(request, confirmedRequest, cancellationToken);

    public Task<SessionState> ObserveAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken) =>
        launch.ObserveAsync(confirmedTarget, cancellationToken);

    public Task<SessionState> TerminateAsync(RuntimeSession? confirmedTarget, CancellationToken cancellationToken)
    {
        var lifecycle = ownedSession.Lifecycle;
        if (lifecycle is null || confirmedTarget != lifecycle.Target)
            throw new InvalidOperationException("The exact owned session is no longer available.");
        return lifecycle.TerminateAsync(confirmedTarget, cancellationToken);
    }
}

public sealed partial class SessionLaunchFlowViewModel : ObservableObject, IDisposable
{
    private readonly ISessionLaunchFlowActions actions;
    private readonly IUiStrings strings;
    private readonly PodWinChannelCapabilities channelCapabilities;
    private readonly LocalDiagnostics? diagnostics;
    private readonly Func<bool>? isHostQualifiedForCreate;
    private readonly SynchronizationContext? synchronizationContext;
    private SessionState state;
    private bool stateUncertain;
    private SessionLaunchFlowState? unresolvedFlow;
    private bool sessionVmUnavailable;
    private WslcSdkFailure launchFailureCause;
    private string? storageFailureMessage;
    private string? repairableStoragePath;
    private bool consolidatedConnectAuthorized;
    private bool canUseRuntime = true;
    private IReadOnlyList<RuntimeSession> discoveredSessions = [];
    private IReadOnlyList<RuntimeSession> externalSessions = [];
    private SessionDiscoveryState sessionDiscoveryState = SessionDiscoveryState.NotStarted;
    private int disposed;

    public SessionLaunchFlowViewModel(
        ISessionLaunchFlowActions actions, IUiStrings strings, PodWinChannelCapabilities channelCapabilities,
        LocalDiagnostics? diagnostics = null, Func<bool>? isHostQualifiedForCreate = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(channelCapabilities);
        this.actions = actions;
        this.strings = strings;
        this.channelCapabilities = channelCapabilities;
        this.diagnostics = diagnostics;
        this.isHostQualifiedForCreate = isHostQualifiedForCreate;
        synchronizationContext = SynchronizationContext.Current;
        actions.StateChanged += OnActionsStateChanged;
        var initialState = actions.State;
        if (initialState == SessionState.Stopped)
            ApplyAuthoritativeStopped();
        else if (state != SessionState.Stopped)
        {
            state = initialState;
            FlowState = SessionLaunchFlowState.Ready;
        }
    }

    public RuntimeSession? Target => actions.Target;
    public IReadOnlyList<RuntimeSession> ExternalSessions => externalSessions;
    public bool HasExternalSessions => ExternalSessions.Count > 0;
    public bool CanUseRuntime => canUseRuntime;
    public SessionDiscoveryState SessionDiscoveryState => sessionDiscoveryState;
    public bool SessionPickerIsEnabled =>
        sessionDiscoveryState == SessionDiscoveryState.Succeeded && HasExternalSessions && CanUseRuntime;
    public bool SessionPickerShowsEmptyState => !SessionPickerIsEnabled;
    public string SessionPickerHeader => strings.GetString("SessionPickerHeaderText");
    public string SessionPickerName => strings.GetString(
        sessionDiscoveryState == SessionDiscoveryState.Succeeded && HasExternalSessions
            ? "SessionPickerExternalName"
            : SessionPickerTextKey);
    public string SessionPickerHelpText => strings.GetString(
        sessionDiscoveryState == SessionDiscoveryState.Succeeded && HasExternalSessions
            ? "SessionPickerExternalHelpText"
            : SessionPickerTextKey);
    public string SessionPickerPlaceholderText => strings.GetString(
        HasExternalSessions && sessionDiscoveryState == SessionDiscoveryState.Succeeded
            ? "ShellSessionsChoose"
            : SessionPickerTextKey);
    public string? RepairableStoragePath => repairableStoragePath;
    public SessionState State => stateUncertain ? SessionState.Unknown : state;
    public string? RecoveryText => FlowState == SessionLaunchFlowState.OutcomeUnknown && !sessionVmUnavailable
        ? strings.GetString("SessionLaunchOutcomeUnknownRecovery") : null;
    private string? LaunchFailureText =>
        WslcSdkFailureText.MessageKey(launchFailureCause) is { } key ? strings.GetString(key) : null;
    public string StatusText =>
        FlowState == SessionLaunchFlowState.OutcomeUnknown && sessionVmUnavailable
            ? strings.GetString("SessionLaunchVmUnavailable")
        : FlowState == SessionLaunchFlowState.OutcomeUnknown && LaunchFailureText is { } cause
            ? string.Concat(cause, " ", strings.GetString("SessionLaunchOutcomeUnknown"))
        : FlowState == SessionLaunchFlowState.Failed && storageFailureMessage is not null
            ? storageFailureMessage
        : strings.GetString(FlowState switch
    {
        SessionLaunchFlowState.Ready => "SessionLaunchFlowReady",
        SessionLaunchFlowState.AwaitingConsent => "SessionLaunchAwaitingConsent",
        SessionLaunchFlowState.ConsentDeclined => "SessionLaunchConsentDeclined",
        SessionLaunchFlowState.Launching => "SessionLaunchWorking",
        SessionLaunchFlowState.ReadyForObservation => "SessionLaunchReadyForObservation",
        SessionLaunchFlowState.Observing => "SessionLaunchObserving",
        SessionLaunchFlowState.Terminating => "SessionLaunchTerminating",
        SessionLaunchFlowState.Running => "OwnedSessionStateRunning",
        SessionLaunchFlowState.Stopped => "OwnedSessionStateStopped",
        SessionLaunchFlowState.OutcomeUnknown => "SessionLaunchOutcomeUnknown",
        SessionLaunchFlowState.Failed => "OwnedSessionUnavailable",
        SessionLaunchFlowState.Canceled => "SessionLaunchCanceled",
        SessionLaunchFlowState.Busy => "SessionLaunchBusy",
        _ => throw new InvalidOperationException("Unknown launch flow state.")
    });

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial bool IsAwaitingConsent { get; private set; }

    [ObservableProperty]
    public partial SessionLaunchFlowState FlowState { get; private set; }

    public void SetCanUseRuntime(bool value)
    {
        if (canUseRuntime == value)
            return;
        canUseRuntime = value;
        OnPropertyChanged(nameof(CanUseRuntime));
        OnPropertyChanged(nameof(SessionPickerIsEnabled));
    }

    public void BeginDiscovery()
    {
        sessionDiscoveryState = SessionDiscoveryState.Discovering;
        RefreshExternalSessions();
        NotifySessionPickerState();
    }

    public void ApplyDiscoveredSessions(IReadOnlyList<RuntimeSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        sessionDiscoveryState = SessionDiscoveryState.Succeeded;
        discoveredSessions = sessions.ToArray();
        RefreshExternalSessions();
        NotifySessionPickerState();
    }

    public void FailDiscovery()
    {
        sessionDiscoveryState = SessionDiscoveryState.Failed;
        RefreshExternalSessions();
        NotifySessionPickerState();
    }

    public void RefreshExternalSessions()
    {
        var refreshed = discoveredSessions.Where(session => session != Target).ToArray();
        if (externalSessions.SequenceEqual(refreshed))
            return;
        externalSessions = refreshed;
        OnPropertyChanged(nameof(ExternalSessions));
        OnPropertyChanged(nameof(HasExternalSessions));
        OnPropertyChanged(nameof(SessionPickerIsEnabled));
        OnPropertyChanged(nameof(SessionPickerShowsEmptyState));
        OnPropertyChanged(nameof(SessionPickerName));
        OnPropertyChanged(nameof(SessionPickerHelpText));
        OnPropertyChanged(nameof(SessionPickerPlaceholderText));
    }

    public SessionPickerConnectionTarget ResolveConnectionTarget(RuntimeSession requested)
    {
        if (IsBusy ||
            !CanUseRuntime ||
            sessionDiscoveryState != SessionDiscoveryState.Succeeded)
            return SessionPickerConnectionTarget.Invalid;
        if (Target == requested && State == SessionState.Running && !IsBusy)
            return SessionPickerConnectionTarget.Owned;
        return ExternalSessions.Contains(requested)
            ? SessionPickerConnectionTarget.External
            : SessionPickerConnectionTarget.Invalid;
    }

    private string SessionPickerTextKey => sessionDiscoveryState switch
    {
        SessionDiscoveryState.NotStarted => "SessionPickerDiscoveryNotStarted",
        SessionDiscoveryState.Discovering => "SessionPickerDiscoveryInProgress",
        SessionDiscoveryState.Failed => "SessionPickerDiscoveryFailed",
        SessionDiscoveryState.Succeeded => "SessionPickerNoExternalSessions",
        _ => throw new InvalidOperationException("Unknown session discovery state.")
    };

    private void NotifySessionPickerState()
    {
        OnPropertyChanged(nameof(SessionDiscoveryState));
        OnPropertyChanged(nameof(SessionPickerIsEnabled));
        OnPropertyChanged(nameof(SessionPickerShowsEmptyState));
        OnPropertyChanged(nameof(SessionPickerName));
        OnPropertyChanged(nameof(SessionPickerHelpText));
        OnPropertyChanged(nameof(SessionPickerPlaceholderText));
    }

    public Task<SessionLaunchFlowState> CreateAsync(
        SessionCreationRequest request, Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken) => LaunchAsync(
            request, false, TakeConsolidatedConnectAuthorization(), confirm, cancellationToken);

    public Task<SessionLaunchFlowState> ReconnectAsync(
        SessionCreationRequest request, Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken) => LaunchAsync(
            request, true, TakeConsolidatedConnectAuthorization(), confirm, cancellationToken);

    public void AuthorizeConsolidatedConnect() =>
        consolidatedConnectAuthorized = true;

    // Refuses before any setup dialog or consent when the host is already known not to qualify. The installed
    // runtime version is not known here; that part is still checked after consent by the owned-session service.
    public SessionLaunchFlowState? RefuseUnqualifiedCreate()
    {
        if (IsBusy || isHostQualifiedForCreate?.Invoke() != false)
            return null;
        state = SessionState.Unknown;
        stateUncertain = false;
        storageFailureMessage = strings.GetString("SessionLaunchNotQualified");
        repairableStoragePath = null;
        diagnostics?.Record(DiagnosticEvent.SessionCreateRefused);
        return SetFlowState(SessionLaunchFlowState.Failed);
    }

    private bool TakeConsolidatedConnectAuthorization()
    {
        var authorized = consolidatedConnectAuthorized;
        consolidatedConnectAuthorized = false;
        return authorized;
    }

    public Task<SessionLaunchFlowState> ObserveAsync(
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken) =>
        RunConfirmedAsync(SessionLaunchAction.Observe, confirm, cancellationToken);

    public Task<SessionLaunchFlowState> TerminateAsync(
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken) =>
        RunConfirmedAsync(SessionLaunchAction.Terminate, confirm, cancellationToken);

    private async Task<SessionLaunchFlowState> LaunchAsync(
        SessionCreationRequest request, bool reconnect, bool verifyAndConnect,
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(confirm);
        if (!reconnect && RefuseUnqualifiedCreate() is { } refused)
            return refused;
        if (!TryBegin())
            return SetFlowState(SessionLaunchFlowState.Busy);

        try
        {
            if (cancellationToken.IsCancellationRequested)
                return SetFlowState(SessionLaunchFlowState.Canceled);
            SetFlowState(SessionLaunchFlowState.AwaitingConsent);
            if (!await ConfirmAsync(confirm, CreateConfirmation(request, reconnect), cancellationToken))
                return SetFlowState(SessionLaunchFlowState.ConsentDeclined);
            if (cancellationToken.IsCancellationRequested)
                return SetFlowState(SessionLaunchFlowState.Canceled);

            stateUncertain = true;
            sessionVmUnavailable = false;
            launchFailureCause = WslcSdkFailure.None;
            NotifyState();
            SetFlowState(SessionLaunchFlowState.Launching);
            var outcome = reconnect
                ? await actions.ReconnectAsync(request, request, cancellationToken)
                : await actions.CreateAsync(request, request, cancellationToken);

            if (actions.State == SessionState.Stopped)
                return SetStopped();

            if (outcome.FailureKind == SessionLaunchFailureKind.OutcomeUnknown ||
                outcome.Succeeded && (outcome.Target is null || outcome.Target != Target))
            {
                launchFailureCause = outcome.SdkFailure;
                state = SessionState.Unknown;
                stateUncertain = true;
                return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
            }

            if (outcome.Succeeded)
            {
                if (!verifyAndConnect)
                {
                    state = SessionState.Unknown;
                    stateUncertain = false;
                    NotifyState();
                    return SetFlowState(SessionLaunchFlowState.ReadyForObservation);
                }
                var target = Target;
                if (target is null || target != outcome.Target)
                {
                    state = SessionState.Unknown;
                    stateUncertain = true;
                    NotifyState();
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                stateUncertain = true;
                NotifyState();
                SetFlowState(SessionLaunchFlowState.Observing);
                SessionState observed;
                try
                {
                    observed = await actions.ObserveAsync(target, cancellationToken);
                }
                catch (WslcCommandException exception) when (
                    exception.FailureKind == WslcCommandFailureKind.SessionVirtualMachineUnavailable)
                {
                    return SetSessionVmUnavailable();
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or IOException)
                {
                    launchFailureCause = WslcSdkFailures.Classify(exception);
                    state = SessionState.Unknown;
                    stateUncertain = true;
                    NotifyState();
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                if (Target != target || actions.State == SessionState.Stopped && observed != SessionState.Stopped)
                {
                    state = SessionState.Unknown;
                    stateUncertain = true;
                    NotifyState();
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                state = observed;
                stateUncertain = observed == SessionState.Unknown;
                NotifyState();
                return SetFlowState(observed switch
                {
                    SessionState.Running => SessionLaunchFlowState.ReadyForObservation,
                    SessionState.Stopped => SessionLaunchFlowState.Stopped,
                    _ => SessionLaunchFlowState.OutcomeUnknown
                });
            }

            state = SessionState.Unknown;
            stateUncertain = false;
            if (outcome.FailureKind is SessionLaunchFailureKind.StorageUnavailable or
                SessionLaunchFailureKind.RetainedSessionExists or
                SessionLaunchFailureKind.RetainedSessionUnusable or
                SessionLaunchFailureKind.CapabilityUnavailable)
            {
                storageFailureMessage = outcome.FailureKind switch
                {
                    SessionLaunchFailureKind.StorageUnavailable when string.IsNullOrEmpty(outcome.Message) =>
                        strings.GetString("SessionStorageUnavailable"),
                    SessionLaunchFailureKind.RetainedSessionUnusable =>
                        strings.GetString("SessionStorageRetainedSessionUnusable"),
                    SessionLaunchFailureKind.CapabilityUnavailable =>
                        strings.GetString("SessionLaunchNotQualified"),
                    _ => outcome.Message
                };
                repairableStoragePath = outcome.RepairableStoragePath;
                if (outcome.FailureKind == SessionLaunchFailureKind.CapabilityUnavailable)
                    diagnostics?.Record(DiagnosticEvent.SessionCreateRefused);
            }
            else if (outcome.FailureKind != SessionLaunchFailureKind.Canceled)
            {
                storageFailureMessage = WslcSdkFailureText.MessageKey(outcome.SdkFailure) is { } cause
                    ? strings.GetString(cause)
                    : null;
                repairableStoragePath = null;
            }
            return SetFlowState(outcome.FailureKind == SessionLaunchFailureKind.Canceled
                ? SessionLaunchFlowState.Canceled : SessionLaunchFlowState.Failed);
        }
        catch (OperationCanceledException)
        {
            return SetFlowState(SessionLaunchFlowState.Canceled);
        }
        finally { End(); }
    }

    private async Task<SessionLaunchFlowState> RunConfirmedAsync(
        SessionLaunchAction action,
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        var target = Target;
        if (target is null)
            return SetFlowState(SessionLaunchFlowState.Failed);
        if (!TryBegin())
            return SetFlowState(SessionLaunchFlowState.Busy);

        try
        {
            if (cancellationToken.IsCancellationRequested)
                return SetFlowState(SessionLaunchFlowState.Canceled);
            SetFlowState(SessionLaunchFlowState.AwaitingConsent);
            bool accepted;
            try { accepted = await ConfirmAsync(confirm, CreateConfirmation(action, target), cancellationToken); }
            catch (OperationCanceledException) { return SetFlowState(SessionLaunchFlowState.Canceled); }
            if (!accepted)
                return SetFlowState(SessionLaunchFlowState.ConsentDeclined);
            if (cancellationToken.IsCancellationRequested)
                return SetFlowState(SessionLaunchFlowState.Canceled);
            sessionVmUnavailable = false;
            launchFailureCause = WslcSdkFailure.None;
            if (Target != target)
            {
                state = SessionState.Unknown;
                stateUncertain = true;
                NotifyState();
                return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
            }

            stateUncertain = true;
            NotifyState();
            SetFlowState(action == SessionLaunchAction.Observe
                ? SessionLaunchFlowState.Observing : SessionLaunchFlowState.Terminating);
            var result = action == SessionLaunchAction.Observe
                ? await actions.ObserveAsync(target, cancellationToken)
                : await actions.TerminateAsync(target, cancellationToken);

            state = actions.State == SessionState.Stopped
                ? SessionState.Stopped
                : action == SessionLaunchAction.Observe
                    ? Enum.IsDefined(result) ? result : SessionState.Unknown
                    : result == SessionState.Stopped ? SessionState.Stopped : SessionState.Unknown;
            stateUncertain = false;
            NotifyState();
            return SetFlowState(state switch
            {
                SessionState.Running => SessionLaunchFlowState.Running,
                SessionState.Stopped => SessionLaunchFlowState.Stopped,
                _ => SessionLaunchFlowState.OutcomeUnknown
            });
        }
        catch (WslcCommandException exception) when (
            action == SessionLaunchAction.Observe &&
            exception.FailureKind == WslcCommandFailureKind.SessionVirtualMachineUnavailable)
        {
            if (actions.State == SessionState.Stopped)
                return SetStopped();
            return SetSessionVmUnavailable();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or OperationCanceledException)
        {
            if (actions.State == SessionState.Stopped)
                return SetStopped();
            state = SessionState.Unknown;
            stateUncertain = true;
            NotifyState();
            return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
        }
        finally { End(); }
    }

    private SessionLaunchConfirmation CreateConfirmation(SessionCreationRequest request, bool reconnect) =>
        reconnect
            ? new(SessionLaunchAction.Reconnect, SessionConsentText.Reconnect(strings, request), request, null)
            : new(SessionLaunchAction.Create,
                SessionConsentText.Create(strings, request, channelCapabilities.Channel), request, null);

    private SessionLaunchConfirmation CreateConfirmation(SessionLaunchAction action, RuntimeSession target) =>
        new(action, action switch
        {
            SessionLaunchAction.Observe => SessionConsentText.Observe(strings, target),
            SessionLaunchAction.Terminate => SessionConsentText.Terminate(strings, target),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        }, null, target);

    private async Task<bool> ConfirmAsync(
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm,
        SessionLaunchConfirmation confirmation,
        CancellationToken cancellationToken)
    {
        IsAwaitingConsent = true;
        try
        {
            return await confirm(confirmation, cancellationToken);
        }
        finally
        {
            IsAwaitingConsent = false;
        }
    }

    private void OnActionsStateChanged(SessionState changedState)
    {
        if (synchronizationContext is not null &&
            !ReferenceEquals(SynchronizationContext.Current, synchronizationContext))
        {
            synchronizationContext.Post(_ =>
            {
                RefreshExternalSessions();
                if (changedState == SessionState.Stopped)
                    ApplyAuthoritativeStopped();
            }, null);
            return;
        }
        RefreshExternalSessions();
        if (changedState == SessionState.Stopped)
            ApplyAuthoritativeStopped();
    }

    private void ApplyAuthoritativeStopped()
    {
        if (Volatile.Read(ref disposed) != 0 || Target is null)
            return;
        SetStopped();
    }

    private SessionLaunchFlowState SetStopped()
    {
        if (state == SessionState.Stopped &&
            !stateUncertain &&
            FlowState == SessionLaunchFlowState.Stopped)
            return SessionLaunchFlowState.Stopped;
        state = SessionState.Stopped;
        stateUncertain = false;
        var flowState = SetFlowState(SessionLaunchFlowState.Stopped);
        OnPropertyChanged(nameof(State));
        return flowState;
    }

    private bool TryBegin()
    {
        if (IsBusy)
            return false;
        IsBusy = true;
        OnPropertyChanged(nameof(StatusText));
        return true;
    }

    private SessionLaunchFlowState SetSessionVmUnavailable()
    {
        state = SessionState.Unknown;
        stateUncertain = true;
        sessionVmUnavailable = true;
        diagnostics?.Record(DiagnosticEvent.SessionVmUnavailable);
        NotifyState();
        return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
    }

    private SessionLaunchFlowState SetFlowState(SessionLaunchFlowState value)
    {
        switch (value)
        {
            case SessionLaunchFlowState.OutcomeUnknown or SessionLaunchFlowState.Failed:
                unresolvedFlow = value;
                break;
            // Only a definitive result clears it; a pending operation must not erase it.
            case SessionLaunchFlowState.Running or SessionLaunchFlowState.Stopped
                or SessionLaunchFlowState.ReadyForObservation:
                sessionVmUnavailable = false;
                launchFailureCause = WslcSdkFailure.None;
                storageFailureMessage = null;
                repairableStoragePath = null;
                unresolvedFlow = null;
                break;
        }

        // Awaiting consent, declined consent, cancellation, and busy no-ops learn nothing new,
        // so an unresolved outcome or authoritative stop stays visible.
        FlowState = value is SessionLaunchFlowState.AwaitingConsent or SessionLaunchFlowState.ConsentDeclined
            or SessionLaunchFlowState.Canceled or SessionLaunchFlowState.Busy
            ? unresolvedFlow ??
                (FlowState == SessionLaunchFlowState.Stopped ? SessionLaunchFlowState.Stopped : value)
            : value;
        RefreshExternalSessions();
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(RecoveryText));
        return value;
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StatusText));
    }

    public void StorageRepairSucceeded()
    {
        if (IsBusy || Target is not null)
            return;
        state = SessionState.Unknown;
        stateUncertain = false;
        storageFailureMessage = null;
        repairableStoragePath = null;
        launchFailureCause = WslcSdkFailure.None;
        unresolvedFlow = null;
        SetFlowState(SessionLaunchFlowState.Ready);
        NotifyState();
    }

    public void ConsentedConnectionCompleted(RuntimeSession target)
    {
        if (Target != target || State != SessionState.Running)
            throw new IOException(strings.GetString("OwnedSessionUnavailable"));
        SetFlowState(SessionLaunchFlowState.Running);
    }

    private void End()
    {
        IsBusy = false;
        OnPropertyChanged(nameof(StatusText));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        actions.StateChanged -= OnActionsStateChanged;
    }
}
