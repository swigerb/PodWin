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
    Observing, Terminating, Running, Stopped, OutcomeUnknown, Failed, Canceled, Busy,

    /// <summary>
    /// PodWin compacts the disk of its session, or can't tell whether Windows still works on it, so Create session and
    /// Reconnect were refused before anything was asked or opened. This is only ever the answer of one request: it never
    /// replaces the state that the flow is in.
    /// </summary>
    DiskCompacting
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

/// <summary>
/// One read of the kept-session folder. <see cref="After"/> is null when no read completed or it couldn't answer, for
/// example because another program held a file.
/// </summary>
public readonly record struct FolderRead(
    RetainedSessionProbeResult Before, RetainedSessionProbeResult? After);

/// <summary>What <b>Check again</b> reads. None of it starts a VM, creates, or changes anything.</summary>
public interface ISetupCheckPorts
{
    bool IsClosing { get; }

    /// <summary>The sessions of the last successful discovery, or null. Each successful discovery makes a new list.</summary>
    IReadOnlyList<RuntimeSession>? DiscoveredSessions();

    /// <summary>Runs discovery, which lists the registered sessions.</summary>
    Task DiscoverAsync();

    /// <summary>Reads the kept-session folder once more, and says whether that read completed.</summary>
    Task<FolderRead> ReadFoldersAsync(CancellationToken cancellationToken);
}

public interface ISessionLaunchFlowActions
{
    event Action<SessionState>? StateChanged;
    RuntimeSession? Target { get; }
    SessionState State { get; }

    /// <summary>
    /// PodWin still holds the storage or the owner of a create or reopen that produced no session. Only closing PodWin
    /// lets go, so a read of the kept-session folder can't answer and a second create or reopen can't work.
    /// </summary>
    bool HoldsUnfinishedAttempt { get; }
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
    public bool HoldsUnfinishedAttempt => ownedSession.HoldsUnfinishedAttempt;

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
    private readonly OpenShellList? openShells;
    private readonly StorageOperationGate? storageGate;
    private readonly SynchronizationContext? synchronizationContext;
    private SessionState state;
    private bool startBlocked;
    private bool diskUnknown;
    private bool stateUncertain;
    private SessionLaunchFlowState? unresolvedFlow;
    private bool sessionVmUnavailable;
    private WslcSdkFailure launchFailureCause;
    private string? storageFailureMessage;
    private string? repairableStoragePath;
    private bool consolidatedConnectAuthorized;
    private bool canUseRuntime = true;
    private SessionSetupStep setupStep;
    private SessionSetupFailedStep failedStep;
    private SessionSetupHold setupHold;
    private string? setupHoldName;
    private long setupHoldCheck;
    private SetupCheckReport setupCheckReport;
    private int setupCheckSerial;
    private IReadOnlyList<RuntimeSession> discoveredSessions = [];
    private IReadOnlyList<RuntimeSession> externalSessions = [];
    private SessionDiscoveryState sessionDiscoveryState = SessionDiscoveryState.NotStarted;
    private int disposed;

    public SessionLaunchFlowViewModel(
        ISessionLaunchFlowActions actions, IUiStrings strings, PodWinChannelCapabilities channelCapabilities,
        LocalDiagnostics? diagnostics = null, Func<bool>? isHostQualifiedForCreate = null,
        OpenShellList? openShells = null, StorageOperationGate? storageGate = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(channelCapabilities);
        this.actions = actions;
        this.strings = strings;
        this.channelCapabilities = channelCapabilities;
        this.diagnostics = diagnostics;
        this.isHostQualifiedForCreate = isHostQualifiedForCreate;
        this.openShells = openShells;
        this.storageGate = storageGate;
        synchronizationContext = SynchronizationContext.Current;
        actions.StateChanged += OnActionsStateChanged;
        if (storageGate is not null)
        {
            startBlocked = storageGate.IsSessionDiskBeingCompacted;
            diskUnknown = storageGate.IsSessionDiskUnknown;
            storageGate.Changed += OnStorageGateChanged;
        }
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

    /// <summary>The step of the confirmed action that is working now. Step 3 runs after the flow itself is idle.</summary>
    public SessionSetupStep SetupStep => setupStep;

    /// <summary>The step that failed while PodWin keeps the session.</summary>
    public SessionSetupFailedStep FailedStep => failedStep;

    /// <summary>
    /// An unknown result or a taken name keeps Create session and Reconnect away until
    /// <see cref="CompleteSetupHoldCheck"/> proves that nothing is left behind.
    /// </summary>
    public SessionSetupHold SetupHold => setupHold;

    /// <summary>The name that the held attempt asked for.</summary>
    public string? SetupHoldName => setupHoldName;

    /// <summary>
    /// True while the held result comes from an attempt that PodWin itself still holds. PodWin keeps the storage locked
    /// until it closes, so a check can't answer, and the way forward is to close and reopen PodWin.
    /// </summary>
    public bool SetupHoldHeldByPodWin => setupHold != SessionSetupHold.None && actions.HoldsUnfinishedAttempt;

    /// <summary>What the last <b>Check again</b> found, so the card can say it also when nothing changed.</summary>
    public SetupCheckReport SetupCheckReport => setupCheckReport;

    /// <summary>
    /// Counts the checks that reported. A finding that repeats is still news to the person who asked again, so
    /// whoever announces it counts this too.
    /// </summary>
    public int SetupCheckSerial => setupCheckSerial;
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
        ? strings.GetString(SetupHoldHeldByPodWin
            ? "SessionLaunchOutcomeUnknownRecoveryHeld" : "SessionLaunchOutcomeUnknownRecovery")
        : null;
    private string? LaunchFailureText =>
        WslcSdkFailureText.MessageKey(launchFailureCause) is { } key ? strings.GetString(key) : null;

    /// <summary>
    /// WSLc refused the last attempt to create or reopen the session because the organization turned off WSL containers.
    /// That is WSLc's own answer: the shell passes it to the policy, so the setup card says it at once and offers no
    /// session action, and does not keep an older "accepted" until the person chooses Check again. Only the call that got
    /// the refusal says so. A declined consent, a cancel or a busy call learns nothing about WSLc, so an older refusal is
    /// not heard again, for instance when the person cancels a new Create session after Check again heard WSLc accept.
    /// <see cref="FlowState"/> can't tell, because it keeps showing the earlier failure after such a call.
    /// </summary>
    public bool RefusedByPolicy { get; private set; }

    /// <summary>
    /// What the last action or check says. While a result is held, the finding of the last <b>Check again</b> comes
    /// first, so the person hears it also when the check changed nothing.
    /// </summary>
    public string StatusText => setupHold != SessionSetupHold.None &&
        FlowState is SessionLaunchFlowState.OutcomeUnknown or SessionLaunchFlowState.Failed
            ? SetupCheckReportText.Compose(strings, setupCheckReport, LaunchStatusText)
            : LaunchStatusText;

    private string LaunchStatusText
    {
        get
        {
            var text = LaunchStatusBase;
            // The text of a held name says that PodWin holds the attempt. An unknown result gets that sentence here.
            return SetupHoldHeldByPodWin && FlowState == SessionLaunchFlowState.OutcomeUnknown
                ? string.Concat(text, " ", strings.GetString("SessionAttemptHeldHint"))
                : text;
        }
    }

    private string LaunchStatusBase =>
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
        SessionLaunchFlowState.DiskCompacting => SessionStartBlockText.Key(IsSessionDiskUnknown),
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

    /// <summary>
    /// True while PodWin compacts the disk of its own session, and from an end of that compaction that PodWin couldn't tell
    /// until PodWin closes. Create session and Reconnect would open that disk, so each is refused meanwhile. The title bar,
    /// the setup card and the pages turn their buttons off.
    /// </summary>
    public bool IsStartBlocked => storageGate?.IsSessionDiskBeingCompacted == true;

    /// <summary>
    /// True when <see cref="IsStartBlocked"/> holds because PodWin doesn't know whether Windows still works on the disk, and
    /// not because PodWin compacts it. Nothing ends that before PodWin closes.
    /// </summary>
    public bool IsSessionDiskUnknown => storageGate?.IsSessionDiskUnknown == true;

    /// <summary>
    /// What the person reads while <see cref="IsStartBlocked"/> is true, and when a request is refused for it. There is one
    /// sentence for each reason. The unknown end wins while a later compaction of the same disk runs, because that
    /// compaction ends and the block stays.
    /// </summary>
    public string StartBlockedText => SessionStartBlockText.For(strings, IsSessionDiskUnknown);

    /// <summary>
    /// Refuses before anything is asked or opened: no dialog, no storage lease, no SDK call and no <c>wslc</c> call. A
    /// refusal changes nothing in the flow, so the session state, a failed step and a held result stay as they were.
    /// </summary>
    public SessionLaunchFlowState? RefuseWhileDiskIsCompacted() =>
        IsStartBlocked ? SessionLaunchFlowState.DiskCompacting : null;

    private void OnStorageGateChanged(object? sender, EventArgs e)
    {
        var blocked = IsStartBlocked;
        var unknown = IsSessionDiskUnknown;
        if (Volatile.Read(ref disposed) != 0 || (blocked == startBlocked && unknown == diskUnknown))
            return;
        var blockChanged = blocked != startBlocked;
        // The reason changes while the block stays when a compaction ends in a way that PodWin can't tell. The pages say it.
        var reasonChanged = unknown != diskUnknown;
        startBlocked = blocked;
        diskUnknown = unknown;
        if (blockChanged)
            OnPropertyChanged(nameof(IsStartBlocked));
        if (reasonChanged)
            OnPropertyChanged(nameof(IsSessionDiskUnknown));
    }

    public Task<SessionLaunchFlowState> ObserveAsync(
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken) =>
        RunConfirmedAsync(
            SessionLaunchAction.Observe, confirm, cancellationToken, TakeConsolidatedConnectAuthorization());

    public Task<SessionLaunchFlowState> TerminateAsync(
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken) =>
        RunConfirmedAsync(SessionLaunchAction.Terminate, confirm, cancellationToken);

    private async Task<SessionLaunchFlowState> LaunchAsync(
        SessionCreationRequest request, bool reconnect, bool verifyAndConnect,
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(confirm);
        // PodWin compacts the disk that this session would open, or can't tell whether Windows still works on it. Nothing is
        // asked and nothing is opened, so no dialog, no storage lease, no SDK call and no wslc call comes first.
        if (RefuseWhileDiskIsCompacted() is { } compacting)
            return compacting;
        // PodWin still holds an earlier attempt. A second create or reopen can't work, and no dialog should promise one.
        // The card and the flyout never offer it, so this only keeps a stale button from asking.
        if (!IsBusy && actions.HoldsUnfinishedAttempt)
        {
            if (setupHold == SessionSetupHold.None)
                SetHold(UnknownResultOf(reconnect), request.Name);
            return SetFlowState(unresolvedFlow ?? SessionLaunchFlowState.OutcomeUnknown);
        }
        if (!reconnect && RefuseUnqualifiedCreate() is { } refused)
            return refused;
        if (!TryBegin())
            return SetFlowState(SessionLaunchFlowState.Busy);

        var continuesToReading = false;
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
            BeginSetupAttempt();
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
                // PodWin can't tell whether a session was created. Nothing offers Create until a check proves it.
                SetHold(UnknownResultOf(reconnect), request.Name);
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
                    SetHold(UnknownResultOf(reconnect), request.Name);
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                stateUncertain = true;
                NotifyState();
                SetStep(SessionSetupStep.Checking);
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
                    SetFailedStep(SessionSetupFailedStep.Check);
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                if (Target != target || actions.State == SessionState.Stopped && observed != SessionState.Stopped)
                {
                    state = SessionState.Unknown;
                    stateUncertain = true;
                    NotifyState();
                    SetFailedStep(SessionSetupFailedStep.Check);
                    return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
                }
                state = observed;
                stateUncertain = observed == SessionState.Unknown;
                NotifyState();
                if (observed == SessionState.Running)
                {
                    // Step 3 follows at once, so the card never shows a Connect button in between.
                    continuesToReading = true;
                    SetStep(SessionSetupStep.Reading);
                    return SetFlowState(SessionLaunchFlowState.ReadyForObservation);
                }
                if (observed == SessionState.Unknown)
                    SetFailedStep(SessionSetupFailedStep.Check);
                return SetFlowState(observed == SessionState.Stopped
                    ? SessionLaunchFlowState.Stopped
                    : SessionLaunchFlowState.OutcomeUnknown);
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
            else if (outcome.FailureKind == SessionLaunchFailureKind.Failed &&
                outcome.SdkFailure == WslcSdkFailure.SessionNameInUse)
            {
                // A known result: WSLc refused the name and created nothing. Only a check lifts the hold.
                storageFailureMessage = NameInUseText(request.Name);
                repairableStoragePath = null;
                SetHold(SessionSetupHold.NameInUse, request.Name);
            }
            else if (outcome.FailureKind != SessionLaunchFailureKind.Canceled)
            {
                storageFailureMessage = WslcSdkFailureText.MessageKey(outcome.SdkFailure) is { } cause
                    ? strings.GetString(cause)
                    : null;
                // A refusal because of policy is WSLc's answer, and the shell passes it on to the setup card.
                launchFailureCause = outcome.SdkFailure;
                repairableStoragePath = null;
            }
            return SetFlowState(outcome.FailureKind == SessionLaunchFailureKind.Canceled
                ? SessionLaunchFlowState.Canceled : SessionLaunchFlowState.Failed);
        }
        catch (OperationCanceledException)
        {
            return SetFlowState(SessionLaunchFlowState.Canceled);
        }
        finally
        {
            if (!continuesToReading)
                SetStep(SessionSetupStep.None);
            End();
        }
    }

    private async Task<SessionLaunchFlowState> RunConfirmedAsync(
        SessionLaunchAction action,
        Func<SessionLaunchConfirmation, CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken,
        bool consolidated = false)
    {
        ArgumentNullException.ThrowIfNull(confirm);
        var target = Target;
        if (target is null)
            return SetFlowState(SessionLaunchFlowState.Failed);
        if (!TryBegin())
            return SetFlowState(SessionLaunchFlowState.Busy);

        var continuesToReading = false;
        try
        {
            if (cancellationToken.IsCancellationRequested)
                return SetFlowState(SessionLaunchFlowState.Canceled);
            SetFlowState(SessionLaunchFlowState.AwaitingConsent);
            bool accepted;
            try { accepted = await ConfirmAsync(confirm, CreateConfirmation(action, target, consolidated), cancellationToken); }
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
            if (action == SessionLaunchAction.Observe)
                BeginSetupAttempt(SessionSetupStep.Checking);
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
            if (action == SessionLaunchAction.Observe && state == SessionState.Running && consolidated)
            {
                // Step 3 follows at once, so the card never shows a Connect button in between.
                continuesToReading = true;
                SetStep(SessionSetupStep.Reading);
            }
            else if (action == SessionLaunchAction.Observe && state == SessionState.Unknown)
                SetFailedStep(SessionSetupFailedStep.Check);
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
            if (action == SessionLaunchAction.Observe)
                SetFailedStep(SessionSetupFailedStep.Check);
            return SetFlowState(SessionLaunchFlowState.OutcomeUnknown);
        }
        finally
        {
            if (!continuesToReading)
                SetStep(SessionSetupStep.None);
            End();
        }
    }

    /// <summary>The one review for Switch to PodWin session, in the channel's own words for the facts it keeps.</summary>
    public ConsentContent SwitchReview(SessionSwitchReview review) =>
        SessionConsentText.SwitchToPodWinSession(strings, channelCapabilities.Channel, review);

    private SessionLaunchConfirmation CreateConfirmation(SessionCreationRequest request, bool reconnect) =>
        reconnect
            ? new(SessionLaunchAction.Reconnect, SessionConsentText.Reconnect(strings, request), request, null)
            : new(SessionLaunchAction.Create,
                SessionConsentText.Create(strings, request, channelCapabilities.Channel), request, null);

    private SessionLaunchConfirmation CreateConfirmation(
        SessionLaunchAction action, RuntimeSession target, bool consolidated) =>
        new(action, action switch
        {
            SessionLaunchAction.Observe when consolidated => SessionConsentText.CheckAndConnect(strings, target),
            SessionLaunchAction.Observe => SessionConsentText.Observe(strings, target),
            SessionLaunchAction.Terminate => SessionConsentText.Terminate(
                strings, target, openShells?.CountsIn(target) ?? ShellCounts.None),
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
        SetFailedStep(SessionSetupFailedStep.Check);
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
                SetHold(SessionSetupHold.None, null);
                break;
        }

        // Only a call that ends in a failure or an unknown result can carry WSLc's refusal. FlowState can't say: after a
        // declined consent it still shows the earlier failure.
        RefusedByPolicy = value is SessionLaunchFlowState.Failed or SessionLaunchFlowState.OutcomeUnknown &&
            launchFailureCause == WslcSdkFailure.ContainersBlockedByPolicy;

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
        EndReadingLists(failed: false);
    }

    /// <summary>Step 3 of 3 begins: PodWin reads the lists of the session it just proved to run.</summary>
    public void BeginReadingLists()
    {
        SetFailedStep(SessionSetupFailedStep.None);
        SetStep(SessionSetupStep.Reading);
    }

    /// <summary>Step 3 ends. A failed read keeps the running session and offers <b>Connect</b>.</summary>
    public void EndReadingLists(bool failed)
    {
        SetStep(SessionSetupStep.None);
        SetFailedStep(failed ? SessionSetupFailedStep.Read : SessionSetupFailedStep.None);
    }

    /// <summary>
    /// A connection succeeded, whichever button asked for it: the card, the notice, the flyout, a switch, or the
    /// consolidated actions. A step that failed while PodWin kept the PodWin session is over once that session is
    /// connected, so a later Disconnect never shows a step that failed before. A connection to another session says
    /// nothing about it.
    /// </summary>
    public void ConnectionSucceeded(RuntimeSession connected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        if (Target == connected)
            SetFailedStep(SessionSetupFailedStep.None);
    }

    /// <summary>
    /// Starts the check that can lift an unknown result or a taken name. A check counts only when it started after the
    /// result and is still the latest one when it finishes.
    /// </summary>
    public long BeginSetupHoldCheck() => ++setupHoldCheck;

    /// <summary>
    /// Finishes the check. Pass null for what the check couldn't read. The hold lifts only when PodWin no longer holds
    /// the attempt, the folder check found no problem, and no registered session has the requested name. A registered
    /// session with that name is a taken name. While PodWin holds the attempt, its own lock keeps the folder
    /// unreadable, so no answer lifts the hold. Nothing here starts a VM.
    /// </summary>
    public SetupHoldCheckOutcome CompleteSetupHoldCheck(
        long check, RetainedSessionProbeResult? keptSession, IReadOnlyCollection<string>? registeredNames)
    {
        if (setupHold == SessionSetupHold.None || check != setupHoldCheck)
            return SetupHoldCheckOutcome.NotCurrent;
        // A folder that PodWin itself keeps locked can't say anything, and a probe that claims otherwise is wrong.
        if (actions.HoldsUnfinishedAttempt)
            return SetupHoldCheckOutcome.HeldByPodWin;
        if (keptSession is null or RetainedSessionProbeResult.Unknown || registeredNames is null)
            return SetupHoldCheckOutcome.Inconclusive;
        var name = setupHoldName ?? string.Empty;
        if (registeredNames.Any(registered => string.Equals(registered, name, StringComparison.OrdinalIgnoreCase)))
        {
            storageFailureMessage = NameInUseText(name);
            unresolvedFlow = SessionLaunchFlowState.Failed;
            SetHold(SessionSetupHold.NameInUse, name);
            SetFlowState(SessionLaunchFlowState.Failed);
            return SetupHoldCheckOutcome.NameInUse;
        }

        // Nothing is registered under the name. What the folder check found decides the next offer.
        state = SessionState.Unknown;
        stateUncertain = false;
        storageFailureMessage = null;
        launchFailureCause = WslcSdkFailure.None;
        unresolvedFlow = null;
        SetHold(SessionSetupHold.None, null);
        SetFlowState(SessionLaunchFlowState.Ready);
        NotifyState();
        return SetupHoldCheckOutcome.Cleared;
    }

    /// <summary>
    /// The card's and the flyout's <b>Check again</b>. It reads the kept-session folder. While an unknown result or a
    /// taken name holds Create session back, it also runs discovery and only then decides whether the hold lifts.
    /// Neither read starts a VM. Every check that finishes reports what it found, so the person gets an answer also
    /// when nothing changed.
    /// </summary>
    public async Task CheckAgainAsync(ISetupCheckPorts ports, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var kindBefore = setupHold;
        // The check starts before anything it reads. A result that arrives while it runs then makes the check stale.
        var check = kindBefore == SessionSetupHold.None ? 0 : BeginSetupHoldCheck();
        var listBefore = kindBefore == SessionSetupHold.None ? null : ports.DiscoveredSessions();
        if (kindBefore != SessionSetupHold.None)
            await ports.DiscoverAsync();
        if (ports.IsClosing)
            return;
        var folders = await ports.ReadFoldersAsync(cancellationToken);
        if (ports.IsClosing)
            return;

        if (kindBefore == SessionSetupHold.None)
        {
            ReportSetupCheck(folders.After is null
                ? SetupCheckReport.CouldNotRead
                : folders.After == folders.Before ? SetupCheckReport.NothingChanged : SetupCheckReport.Checked);
            return;
        }

        // What the check couldn't read stays null, and then the hold stays. A list that discovery didn't replace is not
        // a result of this check.
        var listAfter = ports.DiscoveredSessions();
        var names = ReferenceEquals(listBefore, listAfter)
            ? null
            : listAfter?.Select(session => session.Name).ToArray();
        var outcome = CompleteSetupHoldCheck(check, folders.After, names);
        if (outcome == SetupHoldCheckOutcome.NotCurrent)
            return;
        ReportSetupCheck(outcome switch
        {
            SetupHoldCheckOutcome.HeldByPodWin => SetupCheckReport.NothingChanged,
            SetupHoldCheckOutcome.NameInUse when kindBefore == SessionSetupHold.NameInUse =>
                SetupCheckReport.NothingChanged,
            SetupHoldCheckOutcome.Inconclusive => SetupCheckReport.CouldNotRead,
            _ => SetupCheckReport.Checked
        });
    }

    private void ReportSetupCheck(SetupCheckReport report)
    {
        setupCheckReport = report;
        setupCheckSerial++;
        OnPropertyChanged(nameof(SetupCheckReport));
        OnPropertyChanged(nameof(SetupCheckSerial));
        OnPropertyChanged(nameof(StatusText));
    }

    private string NameInUseText(string name) => string.Format(
        CultureInfo.CurrentCulture,
        strings.GetString(actions.HoldsUnfinishedAttempt
            ? WslcSdkFailureText.SessionNameInUseHeldKey
            : WslcSdkFailureText.SessionNameInUseKey),
        name);

    private void BeginSetupAttempt(SessionSetupStep step = SessionSetupStep.Starting)
    {
        SetFailedStep(SessionSetupFailedStep.None);
        SetStep(step);
        // A new attempt makes the last finding old news.
        if (setupCheckReport != SetupCheckReport.None)
        {
            setupCheckReport = SetupCheckReport.None;
            OnPropertyChanged(nameof(SetupCheckReport));
        }
    }

    private void SetStep(SessionSetupStep value)
    {
        if (setupStep == value)
            return;
        setupStep = value;
        OnPropertyChanged(nameof(SetupStep));
    }

    private void SetFailedStep(SessionSetupFailedStep value)
    {
        if (failedStep == value)
            return;
        failedStep = value;
        OnPropertyChanged(nameof(FailedStep));
    }

    // A reopen that ends without a result asks whether the session was opened, not whether one was created.
    private static SessionSetupHold UnknownResultOf(bool reconnect) =>
        reconnect ? SessionSetupHold.ReopenResultUnknown : SessionSetupHold.ResultUnknown;

    private void SetHold(SessionSetupHold value, string? name)
    {
        if (setupHold == value && string.Equals(setupHoldName, name, StringComparison.Ordinal))
            return;
        // A check that started before the result says nothing about it, so every new hold supersedes earlier checks.
        if (value != SessionSetupHold.None)
            setupHoldCheck++;
        setupHold = value;
        setupHoldName = value == SessionSetupHold.None ? null : name;
        // What an earlier check found belongs to the earlier hold.
        setupCheckReport = SetupCheckReport.None;
        OnPropertyChanged(nameof(SetupHold));
        OnPropertyChanged(nameof(SetupHoldName));
        OnPropertyChanged(nameof(SetupHoldHeldByPodWin));
        OnPropertyChanged(nameof(SetupCheckReport));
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
        if (storageGate is not null)
            storageGate.Changed -= OnStorageGateChanged;
    }
}
