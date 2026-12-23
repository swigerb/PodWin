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
    AwaitingConsent
}

public enum FirstRunSetupAction
{
    None,
    CheckAgain,
    Repair,
    Create,
    RemoveEmptyRoot,
    Reconnect,
    CheckState,
    Connect,
    Guide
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
    bool PrerequisitePanelVisible = false);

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
        ConnectedStatus = projection.ConnectedStatus;
        IsVisible = projection.IsVisible;
        IsRuntimeUnavailableOnThisPc = projection.IsRuntimeUnavailableOnThisPc;
        BlockingStoragePath = projection.BlockingStoragePath;
        PrerequisiteActionEnabled = !input.IsBusy;
        StorageActionEnabled = !input.IsBusy;
        SessionActionEnabled = !input.IsBusy &&
            input.Prerequisites == FirstRunPrerequisiteState.Ready &&
            (input.Storage != FirstRunStorageState.NeedsRepair ||
             SessionAction == FirstRunSetupAction.CheckAgain);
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
            FirstRunSessionSetupState.Retained => (
                strings.GetString("FirstRunSessionRetained"), FirstRunSetupAction.Reconnect),
            FirstRunSessionSetupState.EmptyPrivateRoot => (
                strings.GetString("FirstRunSessionEmptyPrivateRoot"), FirstRunSetupAction.RemoveEmptyRoot),
            FirstRunSessionSetupState.Unusable => (
                strings.GetString("FirstRunSessionUnusable"), FirstRunSetupAction.None),
            FirstRunSessionSetupState.Started => (
                strings.GetString("FirstRunSessionStarted"), FirstRunSetupAction.CheckState),
            FirstRunSessionSetupState.Running => (
                strings.GetString("FirstRunSessionRunning"), FirstRunSetupAction.Connect),
            FirstRunSessionSetupState.Stopped => (
                strings.GetString("FirstRunSessionStopped"), FirstRunSetupAction.None),
            _ => (strings.GetString("FirstRunSessionCreate"), FirstRunSetupAction.Create)
        };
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
        return new(
            prerequisite.Item1, prerequisiteAction,
            storage.Item1, storageAction,
            session.Item1, sessionAction,
            connected, !unavailableOnThisPc && !input.Connected && canContinueSetup,
            unavailableOnThisPc,
            input.Session == FirstRunSessionSetupState.Unusable
                ? input.BlockingStoragePath
                : null);
    }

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
        if (input.IsBusy || input.IsLaunchingOrObserving)
            return FirstRunSessionSetupState.Creating;
        if (input.HasTarget)
        {
            return input.IsRunning
                ? FirstRunSessionSetupState.Running
                : input.IsStopped && !input.HasFailedOrUnknownOutcome
                    ? FirstRunSessionSetupState.Stopped
                    : FirstRunSessionSetupState.Started;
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
        FirstRunSetupAction.CheckState => strings.GetString("FirstRunActionCheckState"),
        FirstRunSetupAction.Connect => strings.GetString("FirstRunActionConnect"),
        FirstRunSetupAction.Guide => strings.GetString("FirstRunActionGuide"),
        _ => throw new InvalidOperationException("Unknown first-run setup action.")
    };
}
