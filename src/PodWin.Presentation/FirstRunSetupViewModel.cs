using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum FirstRunPrerequisiteState
{
    Checking,
    Ready,
    NeedsAttention
}

public enum FirstRunStorageState
{
    Checking,
    Ready,
    NeedsRepair,
    CheckFailed
}

public enum FirstRunSessionSetupState
{
    Checking,
    CheckFailed,
    Creating,
    None,
    Retained,
    EmptyPrivateRoot,
    Unusable,
    Started,
    Running,
    Stopped,
    Connected,
    AwaitingConsent,

    /// <summary>Step 1 of 3: PodWin creates or reopens the session.</summary>
    StartingSession,

    /// <summary>Step 2 of 3: PodWin checks that the session runs.</summary>
    VerifyingSession,

    /// <summary>Step 3 of 3: PodWin reads the session's lists.</summary>
    ReadingLists,

    /// <summary>Step 2 failed. PodWin keeps the session.</summary>
    VerifyFailed,

    /// <summary>Step 3 failed. The session runs and PodWin keeps it.</summary>
    ReadFailed,

    /// <summary>PodWin can't tell whether a session was created.</summary>
    ResultUnknown,

    /// <summary>WSLc refused the name, because another program has the session open.</summary>
    NameInUse,

    /// <summary>PodWin can't tell whether a session was created, and it still holds that attempt. Only closing PodWin lets go.</summary>
    ResultUnknownHeld,

    /// <summary>WSLc refused the name, and PodWin still holds that attempt. Only closing PodWin lets go.</summary>
    NameInUseHeld,

    /// <summary>PodWin can't tell whether the session was opened, after Reconnect.</summary>
    ResultUnknownReopen,

    /// <summary>PodWin can't tell whether the session was opened, and it still holds that attempt. Only closing PodWin lets go.</summary>
    ResultUnknownReopenHeld
}

public enum FirstRunSetupAction
{
    None,
    CheckAgain,
    Repair,
    Create,
    RemoveEmptyRoot,
    Reconnect,
    Connect,
    Guide,

    /// <summary>One consent for the state check and the connection.</summary>
    CheckAndConnect
}

public sealed record FirstRunSetupInput(
    FirstRunPrerequisiteState Prerequisites,
    FirstRunStorageState Storage,
    FirstRunSessionSetupState Session,
    bool Connected,
    bool IsBusy,
    bool PrerequisitesCanRetry = true,
    RuntimeAvailability RuntimeAvailability = RuntimeAvailability.Available,
    string? BlockingStoragePath = null,
    bool PrerequisitePanelVisible = false,
    string? SessionName = null,
    SetupCheckReport CheckReport = SetupCheckReport.None,
    int CheckSerial = 0,
    bool SessionStartBlocked = false,
    bool SessionDiskUnknown = false);

public static class FirstRunCardLayout
{
    public const double ReservedFrameHeight = 48;

    public static double MaxCardHeight(double availableHeight)
    {
        if (!double.IsFinite(availableHeight) || availableHeight <= 0)
            return 0;

        var reservedFrameHeight = Math.Min(ReservedFrameHeight, availableHeight / 2);
        return availableHeight - reservedFrameHeight;
    }

    /// <summary>
    /// The smallest scroll that shows a whole step. A step that is taller than the viewport starts at its top.
    /// </summary>
    public static double OffsetToShow(double top, double bottom, double viewportHeight, double offset)
    {
        if (top < offset || bottom - top > viewportHeight)
            return Math.Max(0, top);
        return Math.Max(offset, bottom - viewportHeight);
    }
}

public sealed record FirstRunSetupProjection(
    string PrerequisiteStatus,
    FirstRunSetupAction PrerequisiteAction,
    string StorageStatus,
    FirstRunSetupAction StorageAction,
    string SessionStatus,
    FirstRunSetupAction SessionAction,
    string ConnectedStatus,
    bool IsVisible,
    bool IsRuntimeUnavailableOnThisPc,
    string? BlockingStoragePath);

public sealed record FirstRunSessionInput
{
    public required bool IsConnected { get; init; }
    public required bool IsAwaitingConsent { get; init; }
    public required bool IsBusy { get; init; }
    public required bool IsLaunchingOrObserving { get; init; }
    public required bool HasTarget { get; init; }
    public required bool IsRunning { get; init; }
    public required bool IsStopped { get; init; }
    public required bool HasFailedOrUnknownOutcome { get; init; }
    public required RetainedSessionProbeResult Retained { get; init; }
    public bool IsRetainedProbeInFlight { get; init; }
    public bool IsRetainedProbeExhausted { get; init; }

    /// <summary>The step of the confirmed action that is working now, or None.</summary>
    public SessionSetupStep Step { get; init; }

    /// <summary>The step that failed while PodWin kept the session.</summary>
    public SessionSetupFailedStep FailedStep { get; init; }

    /// <summary>A result that keeps Create session and Reconnect away until a check clears it.</summary>
    public SessionSetupHold Hold { get; init; }

    /// <summary>PodWin itself still holds the attempt that the hold comes from.</summary>
    public bool HoldHeldByPodWin { get; init; }
}

public sealed partial class FirstRunSetupViewModel(IUiStrings strings) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrerequisiteComplete))]
    [NotifyPropertyChangedFor(nameof(PrerequisitePending))]
    public partial string PrerequisiteStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool PrerequisiteActionVisible { get; private set; }

    [ObservableProperty]
    public partial bool SuppressPrerequisiteBlockedEmptyState { get; private set; }

    [ObservableProperty]
    public partial string PrerequisiteActionLabel { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StorageComplete))]
    [NotifyPropertyChangedFor(nameof(StoragePending))]
    public partial string StorageStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StorageActionVisible))]
    public partial FirstRunSetupAction StorageAction { get; private set; }

    public bool StorageActionVisible => StorageAction != FirstRunSetupAction.None;

    [ObservableProperty]
    public partial string StorageActionLabel { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionComplete))]
    [NotifyPropertyChangedFor(nameof(SessionPending))]
    public partial string SessionStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionActionVisible))]
    public partial FirstRunSetupAction SessionAction { get; private set; }

    public bool SessionActionVisible => SessionAction != FirstRunSetupAction.None;

    /// <summary>
    /// True while the confirmed action works through its steps. The session step has no button then, so the card
    /// brings the step itself into view.
    /// </summary>
    [ObservableProperty]
    public partial bool SessionStepWorking { get; private set; }

    /// <summary>
    /// The step or the finding that the session line is in: one phase per step, and one for each failure, so the line
    /// is read once when it enters its phase and not again when only its text changes. See <see cref="PhaseOf"/>.
    /// </summary>
    [ObservableProperty]
    public partial string SessionPhase { get; private set; } = "";

    [ObservableProperty]
    public partial string SessionActionLabel { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectedComplete))]
    [NotifyPropertyChangedFor(nameof(ConnectedPending))]
    public partial string ConnectedStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSetupCard))]
    [NotifyPropertyChangedFor(nameof(SuppressDisconnectedEmptyState))]
    public partial bool IsVisible { get; private set; }

    public bool ShowSetupCard => IsVisible;
    public bool SuppressDisconnectedEmptyState => IsVisible;

    [ObservableProperty]
    public partial bool IsRuntimeUnavailableOnThisPc { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlockingStoragePathVisible))]
    public partial string? BlockingStoragePath { get; private set; }

    public bool BlockingStoragePathVisible => BlockingStoragePath is not null;

    public bool PrerequisiteComplete => PrerequisiteStatus ==
        strings.GetString("FirstRunPrerequisitesReady");
    public bool PrerequisitePending => !PrerequisiteComplete;
    public bool StorageComplete => StorageStatus ==
        strings.GetString("FirstRunStorageReady");
    public bool StoragePending => !StorageComplete;
    public bool SessionComplete => SessionStatus ==
        strings.GetString("FirstRunSessionRunning") ||
        SessionStatus == strings.GetString("FirstRunSessionConnected");
    public bool SessionPending => !SessionComplete;
    public bool ConnectedComplete => ConnectedStatus ==
        strings.GetString("FirstRunConnected");
    public bool ConnectedPending => !ConnectedComplete;

    [ObservableProperty]
    public partial bool PrerequisiteActionEnabled { get; private set; }

    [ObservableProperty]
    public partial bool StorageActionEnabled { get; private set; }

    [ObservableProperty]
    public partial bool SessionActionEnabled { get; private set; }

    public void Update(FirstRunSetupInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var projection = Project(input, strings);
        PrerequisiteStatus = projection.PrerequisiteStatus;
        PrerequisiteActionVisible = projection.PrerequisiteAction != FirstRunSetupAction.None &&
            !input.PrerequisitePanelVisible;
        SuppressPrerequisiteBlockedEmptyState = input.PrerequisitePanelVisible;
        PrerequisiteActionLabel = ActionLabel(projection.PrerequisiteAction);
        StorageStatus = projection.StorageStatus;
        StorageAction = projection.StorageAction;
        StorageActionLabel = ActionLabel(StorageAction);
        SessionStatus = projection.SessionStatus;
        SessionAction = projection.SessionAction;
        SessionActionLabel = ActionLabel(SessionAction);
        SessionStepWorking = input.Session is FirstRunSessionSetupState.AwaitingConsent or
            FirstRunSessionSetupState.Creating or FirstRunSessionSetupState.StartingSession or
            FirstRunSessionSetupState.VerifyingSession or FirstRunSessionSetupState.ReadingLists;
        SessionPhase = PhaseOf(input);
        ConnectedStatus = projection.ConnectedStatus;
        IsVisible = projection.IsVisible;
        IsRuntimeUnavailableOnThisPc = projection.IsRuntimeUnavailableOnThisPc;
        BlockingStoragePath = projection.BlockingStoragePath;
        PrerequisiteActionEnabled = !input.IsBusy;
        StorageActionEnabled = !input.IsBusy;
        SessionActionEnabled = !input.IsBusy &&
            !BlocksSessionStart(input, SessionAction) &&
            input.Prerequisites == FirstRunPrerequisiteState.Ready &&
            (input.Storage != FirstRunStorageState.NeedsRepair ||
             SessionAction == FirstRunSetupAction.CheckAgain);
    }

    /// <summary>
    /// True when the action would start the PodWin session while PodWin compacts the disk of that session. Only Create
    /// session and Reconnect open that disk. Check &amp; connect needs a session that PodWin holds, and Connect and Check
    /// again only read what is registered or kept.
    /// </summary>
    public static bool BlocksSessionStart(FirstRunSetupInput input, FirstRunSetupAction action)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.SessionStartBlocked && action is FirstRunSetupAction.Create or FirstRunSetupAction.Reconnect;
    }

    public static FirstRunSetupProjection Project(
        FirstRunSetupInput input, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strings);
        var prerequisite = input.Prerequisites switch
        {
            FirstRunPrerequisiteState.Ready => (
                strings.GetString("FirstRunPrerequisitesReady"), FirstRunSetupAction.None),
            FirstRunPrerequisiteState.Checking => (
                strings.GetString("FirstRunPrerequisitesChecking"), FirstRunSetupAction.None),
            _ => (
                strings.GetString("FirstRunPrerequisitesBlocked"),
                input.PrerequisitesCanRetry
                    ? FirstRunSetupAction.CheckAgain
                    : FirstRunSetupAction.None)
        };
        var storage = input.Storage switch
        {
            FirstRunStorageState.Ready => (
                strings.GetString("FirstRunStorageReady"), FirstRunSetupAction.None),
            FirstRunStorageState.NeedsRepair => (
                strings.GetString("FirstRunStorageRepair"), FirstRunSetupAction.Repair),
            FirstRunStorageState.CheckFailed => (
                strings.GetString("FirstRunStorageCheckFailed"), FirstRunSetupAction.None),
            _ => (strings.GetString("FirstRunStorageChecking"), FirstRunSetupAction.CheckAgain)
        };
        var session = input.Session switch
        {
            FirstRunSessionSetupState.Connected => (
                strings.GetString("FirstRunSessionConnected"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.AwaitingConsent => (
                strings.GetString("FirstRunSessionAwaitingConsent"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.Checking => (
                strings.GetString("FirstRunSessionChecking"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.CheckFailed => (
                strings.GetString("FirstRunSessionCheckFailed"), FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.Creating => (
                strings.GetString("FirstRunSessionWorking"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.StartingSession => (
                strings.GetString("FirstRunSessionStep1"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.VerifyingSession => (
                strings.GetString("FirstRunSessionStep2"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.ReadingLists => (
                strings.GetString("FirstRunSessionStep3"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.Retained => (
                strings.GetString("FirstRunSessionRetained"), FirstRunSetupAction.Reconnect),
            FirstRunSessionSetupState.EmptyPrivateRoot => (
                strings.GetString("FirstRunSessionEmptyPrivateRoot"), FirstRunSetupAction.RemoveEmptyRoot),
            FirstRunSessionSetupState.Unusable => (
                strings.GetString("FirstRunSessionUnusable"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.Started => (
                strings.GetString("FirstRunSessionStarted"), FirstRunSetupAction.CheckAndConnect),
            FirstRunSessionSetupState.VerifyFailed => (
                strings.GetString("FirstRunSessionVerifyFailed"), FirstRunSetupAction.CheckAndConnect),
            FirstRunSessionSetupState.Running => (
                strings.GetString("FirstRunSessionRunning"), FirstRunSetupAction.Connect),
            FirstRunSessionSetupState.ReadFailed => (
                strings.GetString("FirstRunSessionReadFailed"), FirstRunSetupAction.Connect),
            FirstRunSessionSetupState.Stopped => (
                strings.GetString("FirstRunSessionStopped"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.ResultUnknown => (
                strings.GetString("FirstRunSessionResultUnknown"), FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.NameInUse => (
                string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString(WslcSdkFailureText.SessionNameInUseKey),
                    input.SessionName ?? string.Empty),
                FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.ResultUnknownHeld => (
                strings.GetString("FirstRunSessionResultUnknownHeld"), FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.ResultUnknownReopen => (
                strings.GetString("FirstRunSessionResultUnknownReopen"), FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.ResultUnknownReopenHeld => (
                strings.GetString("FirstRunSessionResultUnknownReopenHeld"), FirstRunSetupAction.CheckAgain),
            FirstRunSessionSetupState.NameInUseHeld => (
                string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString(WslcSdkFailureText.SessionNameInUseHeldKey),
                    input.SessionName ?? string.Empty),
                FirstRunSetupAction.CheckAgain),
            _ => (strings.GetString("FirstRunSessionCreate"), FirstRunSetupAction.Create)
        };
        // A check that finished says so before the text, also when the text is the same as before.
        if (ShowsCheckReport(input))
            session = (SetupCheckReportText.Compose(strings, input.CheckReport, session.Item1), session.Item2);
        var connected = input.Connected
            ? strings.GetString("FirstRunConnected")
            : strings.GetString("FirstRunConnectedPending");
        var prerequisiteAction = prerequisite.Item2;
        var storageAction = FirstRunSetupAction.None;
        var sessionAction = FirstRunSetupAction.None;
        if (input.Prerequisites == FirstRunPrerequisiteState.Ready)
        {
            storageAction = storage.Item2;
            if (input.Storage is FirstRunStorageState.Ready or FirstRunStorageState.CheckFailed)
                sessionAction = session.Item2;
        }
        var canContinueSetup = input.Prerequisites != FirstRunPrerequisiteState.NeedsAttention ||
            input.PrerequisitesCanRetry;
        var unavailableOnThisPc =
            input.RuntimeAvailability == RuntimeAvailability.UnavailableOnThisPc;
        // While PodWin compacts the disk of its session, or can't tell whether Windows still works on it, nothing can start
        // that session. Where the card offers Create session or Reconnect, it says why instead, and the button stays off.
        var sessionStatus = BlocksSessionStart(input, sessionAction)
            ? SessionStartBlockText.For(strings, input.SessionDiskUnknown)
            : session.Item1;
        return new(
            prerequisite.Item1, prerequisiteAction,
            storage.Item1, storageAction,
            sessionStatus, sessionAction,
            connected, !unavailableOnThisPc && !input.Connected && canContinueSetup,
            unavailableOnThisPc,
            input.Session == FirstRunSessionSetupState.Unusable
                ? input.BlockingStoragePath
                : null);
    }

    /// <summary>
    /// The phase of the session line. The line is read when its phase changes, not when its text does, so each step is
    /// read once whatever the text says, and the step that fails is a phase of its own. A finished check is a phase of
    /// its own too, numbered, so a check that finds the same again is still news to the person who asked. The states that
    /// only offer something, such as Create session, have no phase: the line is then read whenever its text changes,
    /// like any other status line. The phase is never shown or spoken, so it needs no translation.
    /// </summary>
    public static string PhaseOf(FirstRunSetupInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (ShowsCheckReport(input))
            return string.Create(CultureInfo.InvariantCulture, $"Check {input.CheckSerial}");
        return input.Session switch
        {
            FirstRunSessionSetupState.StartingSession => "Step 1",
            FirstRunSessionSetupState.VerifyingSession => "Step 2",
            FirstRunSessionSetupState.ReadingLists => "Step 3",
            FirstRunSessionSetupState.VerifyFailed => "Step 2 failed",
            FirstRunSessionSetupState.ReadFailed => "Step 3 failed",
            FirstRunSessionSetupState.ResultUnknown or FirstRunSessionSetupState.ResultUnknownHeld or
                FirstRunSessionSetupState.ResultUnknownReopen or FirstRunSessionSetupState.ResultUnknownReopenHeld =>
                "Unknown result",
            FirstRunSessionSetupState.NameInUse or FirstRunSessionSetupState.NameInUseHeld => "Name in use",
            _ => string.Empty
        };
    }

    /// <summary>The states that a check can end in, so a finding belongs before their text. Other states never carry it.</summary>
    private static bool ShowsCheckReport(FirstRunSetupInput input) =>
        input.CheckReport != SetupCheckReport.None &&
        input.Session is FirstRunSessionSetupState.ResultUnknown or FirstRunSessionSetupState.ResultUnknownHeld or
            FirstRunSessionSetupState.ResultUnknownReopen or FirstRunSessionSetupState.ResultUnknownReopenHeld or
            FirstRunSessionSetupState.NameInUse or FirstRunSessionSetupState.NameInUseHeld or
            FirstRunSessionSetupState.CheckFailed or FirstRunSessionSetupState.None or
            FirstRunSessionSetupState.Retained or FirstRunSessionSetupState.Unusable or
            FirstRunSessionSetupState.EmptyPrivateRoot;

    public static FirstRunSessionSetupState FromRetainedProbe(
        RetainedSessionProbeResult result, bool probeInFlight = false,
        bool retriesExhausted = false) =>
        probeInFlight
            ? FirstRunSessionSetupState.Checking
            : result switch
    {
        RetainedSessionProbeResult.Reusable => FirstRunSessionSetupState.Retained,
        RetainedSessionProbeResult.EmptyPrivateRoot => FirstRunSessionSetupState.EmptyPrivateRoot,
        RetainedSessionProbeResult.Unusable => FirstRunSessionSetupState.Unusable,
        RetainedSessionProbeResult.None => FirstRunSessionSetupState.None,
        _ => retriesExhausted
            ? FirstRunSessionSetupState.CheckFailed
            : FirstRunSessionSetupState.Checking
    };

    public static FirstRunSessionSetupState SessionStateFrom(FirstRunSessionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.IsConnected)
            return FirstRunSessionSetupState.Connected;
        if (input.IsAwaitingConsent)
            return FirstRunSessionSetupState.AwaitingConsent;
        // The steps come from the flow, because step 3 runs after the flow itself is idle.
        switch (input.Step)
        {
            case SessionSetupStep.Starting:
                return FirstRunSessionSetupState.StartingSession;
            case SessionSetupStep.Checking:
                return FirstRunSessionSetupState.VerifyingSession;
            case SessionSetupStep.Reading:
                return FirstRunSessionSetupState.ReadingLists;
        }
        if (input.IsBusy || input.IsLaunchingOrObserving)
            return FirstRunSessionSetupState.Creating;
        if (input.HasTarget)
        {
            if (input.IsRunning)
                return input.FailedStep == SessionSetupFailedStep.Read
                    ? FirstRunSessionSetupState.ReadFailed
                    : FirstRunSessionSetupState.Running;
            if (input.IsStopped && !input.HasFailedOrUnknownOutcome)
                return FirstRunSessionSetupState.Stopped;
            return input.FailedStep == SessionSetupFailedStep.Check
                ? FirstRunSessionSetupState.VerifyFailed
                : FirstRunSessionSetupState.Started;
        }
        // Until a check clears it, an unknown result or a taken name is the only thing the card says. A check that is
        // running shows its own progress. While PodWin itself holds the attempt, the card says so and says what to do.
        if (input.Hold != SessionSetupHold.None && !input.IsRetainedProbeInFlight)
        {
            if (input.Hold == SessionSetupHold.NameInUse)
                return input.HoldHeldByPodWin ? FirstRunSessionSetupState.NameInUseHeld : FirstRunSessionSetupState.NameInUse;
            if (input.Hold == SessionSetupHold.ReopenResultUnknown)
                return input.HoldHeldByPodWin
                    ? FirstRunSessionSetupState.ResultUnknownReopenHeld
                    : FirstRunSessionSetupState.ResultUnknownReopen;
            return input.HoldHeldByPodWin
                ? FirstRunSessionSetupState.ResultUnknownHeld
                : FirstRunSessionSetupState.ResultUnknown;
        }
        return FromRetainedProbe(
            input.Retained, input.IsRetainedProbeInFlight, input.IsRetainedProbeExhausted);
    }

    private string ActionLabel(FirstRunSetupAction action) => action switch
    {
        FirstRunSetupAction.None => string.Empty,
        FirstRunSetupAction.CheckAgain => strings.GetString("FirstRunActionCheckAgain"),
        FirstRunSetupAction.Repair => strings.GetString("SessionStorageRepairActionLabel"),
        FirstRunSetupAction.Create => strings.GetString("FirstRunActionCreate"),
        FirstRunSetupAction.RemoveEmptyRoot => strings.GetString("FirstRunActionRemoveEmptyRoot"),
        FirstRunSetupAction.Reconnect => strings.GetString("FirstRunActionReconnect"),
        FirstRunSetupAction.CheckAndConnect => strings.GetString("FirstRunActionCheckAndConnect"),
        FirstRunSetupAction.Connect => strings.GetString("FirstRunActionConnect"),
        FirstRunSetupAction.Guide => strings.GetString("FirstRunActionGuide"),
        _ => throw new InvalidOperationException("Unknown first-run setup action.")
    };
}
