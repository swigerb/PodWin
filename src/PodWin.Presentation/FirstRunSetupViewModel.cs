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
    bool PrerequisitesCanRetry = true);

public static class FirstRunCardLayout
{
    public static double MaxCardHeight(double availableHeight) =>
        double.IsFinite(availableHeight) && availableHeight > 0
            ? availableHeight / 2
            : 0;
}

public sealed record FirstRunSetupProjection(
    string PrerequisiteStatus,
    FirstRunSetupAction PrerequisiteAction,
    string StorageStatus,
    FirstRunSetupAction StorageAction,
    string SessionStatus,
    FirstRunSetupAction SessionAction,
    string ConnectedStatus,
    bool IsVisible);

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
    public partial string PrerequisiteStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool PrerequisiteActionVisible { get; private set; }

    [ObservableProperty]
    public partial string PrerequisiteActionLabel { get; private set; } = "";

    [ObservableProperty]
    public partial string StorageStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StorageActionVisible))]
    public partial FirstRunSetupAction StorageAction { get; private set; }

    public bool StorageActionVisible => StorageAction != FirstRunSetupAction.None;

    [ObservableProperty]
    public partial string StorageActionLabel { get; private set; } = "";

    [ObservableProperty]
    public partial string SessionStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionActionVisible))]
    public partial FirstRunSetupAction SessionAction { get; private set; }

    public bool SessionActionVisible => SessionAction != FirstRunSetupAction.None;

    [ObservableProperty]
    public partial string SessionActionLabel { get; private set; } = "";

    [ObservableProperty]
    public partial string ConnectedStatus { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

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
        PrerequisiteActionVisible = projection.PrerequisiteAction != FirstRunSetupAction.None;
        PrerequisiteActionLabel = ActionLabel(projection.PrerequisiteAction);
        StorageStatus = projection.StorageStatus;
        StorageAction = projection.StorageAction;
        StorageActionLabel = ActionLabel(StorageAction);
        SessionStatus = projection.SessionStatus;
        SessionAction = projection.SessionAction;
        SessionActionLabel = ActionLabel(SessionAction);
        ConnectedStatus = projection.ConnectedStatus;
        IsVisible = projection.IsVisible;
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
                strings.GetString("FirstRunPrerequisitesReady"), FirstRunSetupAction.CheckAgain),
            FirstRunPrerequisiteState.Checking => (
                strings.GetString("FirstRunPrerequisitesChecking"), FirstRunSetupAction.CheckAgain),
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
            _ => (strings.GetString("FirstRunStorageChecking"), FirstRunSetupAction.None)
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
                strings.GetString("FirstRunSessionUnusable"), FirstRunSetupAction.Guide),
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
        var canContinueSetup = input.Prerequisites != FirstRunPrerequisiteState.NeedsAttention ||
            input.PrerequisitesCanRetry;
        return new(
            prerequisite.Item1, prerequisite.Item2,
            storage.Item1, storage.Item2,
            session.Item1, session.Item2,
            connected, !input.Connected && canContinueSetup);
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
