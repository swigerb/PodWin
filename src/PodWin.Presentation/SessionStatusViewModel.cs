using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum SessionStatusTone { Neutral, Success, Caution, Critical }

public enum SessionStatusPrimaryAction {
    None, Discover, Connect, Switch, Create, RemoveEmptyRoot, Reconnect, CheckState
}

public enum SessionStatusOperation { None, Starting, Checking, Terminating }

public sealed record SessionStatusInput(
    string? ConnectedSessionName,
    bool ConnectedIsOwned,
    ContainerInventoryState Inventory,
    string? SelectedSessionName,
    bool HasOwnedTarget,
    SessionState OwnedState,
    SessionStatusOperation OwnedOperation,
    bool OwnedOutcomeUnknown,
    bool OwnedFlowFailed,
    bool DiscoveryInProgress,
    bool DiscoveryFailed,
    bool RuntimeReady,
    bool HasSuccessfulDiscovery,
    bool OwnedSessionsSupported,
    RetainedSessionProbeResult RetainedSession = RetainedSessionProbeResult.None,
    bool HasPendingSessionSwitch = false,
    bool RetainedSessionProbeInFlight = false,
    bool RetainedSessionProbeFailed = false,
    SessionSetupHold SetupHold = SessionSetupHold.None,
    bool SetupHoldHeldByPodWin = false,
    bool SessionDiskCompacting = false,
    bool SessionDiskUnknown = false);

public sealed record RetainedSessionProbeOutcome(
    RetainedSessionProbeResult State,
    string? RepairPath);

public interface IRetainedSessionProbeProvider
{
    RetainedSessionProbeOutcome ProbeRetainedSessionWithRepairPath(
        SessionCreationRequest request);
}

public static class RetainedSessionProbePolicy
{
    private static readonly TimeSpan[] retryBackoff =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500)];

    public static bool ShouldProbe(bool operationBusy, bool hasOwnedTarget) =>
        !operationBusy && !hasOwnedTarget;

    public static bool ShouldApplyStatusAfterCancellation(bool isClosing) => !isClosing;

    public static bool IsUnknown(RetainedSessionProbeOutcome result) =>
        result.State == RetainedSessionProbeResult.Unknown;

    public static RetainedSessionProbeOutcome Probe(
        ISessionStorage storage,
        SessionCreationRequest request) =>
        storage is IRetainedSessionProbeProvider provider
            ? provider.ProbeRetainedSessionWithRepairPath(request)
            : new(storage.ProbeRetainedSession(request), null);

    public static RetainedSessionProbeResult KeepLastOnUnknown(
        RetainedSessionProbeResult last, RetainedSessionProbeResult probe) =>
        probe == RetainedSessionProbeResult.Unknown ? last : probe;

    public static async Task<RetainedSessionProbeResult> ProbeWithBackoffAsync(
        Func<CancellationToken, Task<RetainedSessionProbeResult>> probe,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
        => await ProbeWithBackoffAsync(
            probe, result => result == RetainedSessionProbeResult.Unknown,
            cancellationToken, delay).ConfigureAwait(false);

    public static async Task<RetainedSessionProbeOutcome> ProbeWithBackoffAsync(
        Func<CancellationToken, Task<RetainedSessionProbeOutcome>> probe,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
        => await ProbeWithBackoffAsync(
            probe, IsUnknown, cancellationToken, delay).ConfigureAwait(false);

    public static async Task<T> ProbeWithBackoffAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> isUnknown,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(isUnknown);
        delay ??= Task.Delay;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await probe(cancellationToken).ConfigureAwait(false);
            if (!isUnknown(result) || attempt >= retryBackoff.Length)
                return result;
            await delay(retryBackoff[attempt], cancellationToken).ConfigureAwait(false);
        }
    }
}

public sealed record SessionStatusSummary(
    string Text,
    string AutomationName,
    SessionStatusTone Tone,
    string Glyph,
    SessionStatusPrimaryAction PrimaryAction);

public sealed partial class SessionStatusViewModel(IUiStrings strings) : ObservableObject
{
    private const string neutralGlyph = "\uE703";
    private const string busyGlyph = "\uE895";
    private const string successGlyph = "\uE73E";
    private const string cautionGlyph = "\uE7BA";
    private const string criticalGlyph = "\uE783";

    public SessionStatusSummary Summary { get; private set; } = new(
        string.Empty, string.Empty, SessionStatusTone.Neutral, neutralGlyph, SessionStatusPrimaryAction.None);

    public void Update(SessionStatusInput input)
    {
        Summary = Calculate(input, strings);
        OnPropertyChanged(nameof(Summary));
    }

    // Projects what the shell actually knows. Success requires a connection and a successful inventory read;
    // an unknown or unobserved owned state is never reported as "no active session".
    public static SessionStatusSummary Calculate(SessionStatusInput input, IUiStrings strings)
    {
        var connected = input.ConnectedSessionName;
        var owned = connected is not null && input.ConnectedIsOwned;
        var ownedStateUnknown = input.OwnedOutcomeUnknown ||
            (input.HasOwnedTarget && input.OwnedState == SessionState.Unknown);

        if (input.OwnedOperation != SessionStatusOperation.None)
            return Create(strings.GetString(input.OwnedOperation switch
            {
                SessionStatusOperation.Starting => "SessionStatusStarting",
                SessionStatusOperation.Checking => "SessionStatusChecking",
                _ => "SessionStatusTerminating"
            }), SessionStatusTone.Neutral, busyGlyph, SessionStatusPrimaryAction.None, strings);

        if (input.DiscoveryInProgress && connected is null)
            return Create(strings.GetString("SessionStatusCheckingWslc"), SessionStatusTone.Neutral, busyGlyph,
                SessionStatusPrimaryAction.None, strings);

        if (input.DiscoveryFailed || (input.HasSuccessfulDiscovery && !input.RuntimeReady && connected is null))
            return Create(strings.GetString("SessionStatusUnavailable"), SessionStatusTone.Critical, criticalGlyph,
                SessionStatusPrimaryAction.Discover, strings);

        if (connected is not null)
        {
            var name = owned ? strings.GetString("SessionStatusOwnedName") : connected;
            var connectedPrimaryAction = input.HasPendingSessionSwitch &&
                input.RuntimeReady && input.HasSuccessfulDiscovery && !input.DiscoveryFailed
                ? SessionStatusPrimaryAction.Switch
                : SessionStatusPrimaryAction.None;
            if (owned && input.OwnedState == SessionState.Stopped)
                return Create(strings.GetString("SessionStatusStoppedStale"), SessionStatusTone.Caution, cautionGlyph,
                    connectedPrimaryAction == SessionStatusPrimaryAction.Switch
                        ? connectedPrimaryAction
                        : SessionStatusPrimaryAction.None, strings);
            if (owned && ownedStateUnknown)
                return Create(Format(strings.GetString("SessionStatusConnectedUnknown"), name),
                    SessionStatusTone.Caution, cautionGlyph,
                    connectedPrimaryAction == SessionStatusPrimaryAction.Switch
                        ? connectedPrimaryAction
                        : SessionStatusPrimaryAction.CheckState, strings);

            var summary = input.Inventory switch
            {
                ContainerInventoryState.Stale or ContainerInventoryState.Failed => Create(
                    Format(strings.GetString("SessionStatusConnectedStale"), name),
                    SessionStatusTone.Caution, cautionGlyph, connectedPrimaryAction, strings),
                ContainerInventoryState.Ready => Create(
                    Format(strings.GetString("SessionStatusConnected"), name),
                    SessionStatusTone.Success, successGlyph, connectedPrimaryAction, strings),
                _ => Create(Format(strings.GetString("SessionStatusConnected"), name),
                    SessionStatusTone.Neutral, neutralGlyph, connectedPrimaryAction, strings,
                    Format(strings.GetString("SessionStatusInventoryUnknown"),
                        Format(strings.GetString("SessionStatusConnected"), name)))
            };
            return owned && input.OwnedFlowFailed
                ? summary with
                {
                    Tone = SessionStatusTone.Caution,
                    Glyph = cautionGlyph,
                    AutomationName = Format(strings.GetString("ShellSessionStatusOwnedAttention"), summary.AutomationName)
                }
                : summary;
        }

        if (CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Unknown)
            return input.RetainedSessionProbeInFlight || !input.RetainedSessionProbeFailed
                ? Create(strings.GetString("FirstRunSessionChecking"),
                    SessionStatusTone.Neutral, busyGlyph, SessionStatusPrimaryAction.None, strings)
                : Create(strings.GetString("FirstRunSessionCheckFailed"),
                    SessionStatusTone.Caution, cautionGlyph, SessionStatusPrimaryAction.None, strings);
        if (CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Reusable)
            return Create(strings.GetString("SessionStatusRetained"), SessionStatusTone.Caution, cautionGlyph,
                SessionStatusPrimaryAction.Reconnect, strings);
        if (CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Unusable)
            return Create(strings.GetString("SessionStatusRetainedUnusable"),
                SessionStatusTone.Caution, cautionGlyph, SessionStatusPrimaryAction.None, strings);
        if (CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.EmptyPrivateRoot)
            return Create(strings.GetString("SessionStatusEmptyPrivateRoot"),
                SessionStatusTone.Caution, cautionGlyph, SessionStatusPrimaryAction.RemoveEmptyRoot, strings);
        // Create and Check state need a session. After an unknown result or a taken name, neither is the next step.
        var heldWithoutSession = input.SetupHold != SessionSetupHold.None && !input.HasOwnedTarget;
        if (ownedStateUnknown)
            return Create(strings.GetString("ShellSessionStatusUnknown"), SessionStatusTone.Caution, cautionGlyph,
                heldWithoutSession ? SessionStatusPrimaryAction.None : SessionStatusPrimaryAction.CheckState, strings);
        if (input.OwnedFlowFailed)
            return Create(strings.GetString("ShellSessionStatusAttention"), SessionStatusTone.Caution, cautionGlyph,
                input.HasOwnedTarget
                    ? SessionStatusPrimaryAction.CheckState
                    : heldWithoutSession ? SessionStatusPrimaryAction.None : SessionStatusPrimaryAction.Create,
                strings);
        // Reconnect is disabled while the retained owner exists, so a running detached owner offers Connect instead.
        if (input.HasOwnedTarget && input.OwnedState == SessionState.Running)
            return Create(strings.GetString("SessionStatusRunningDetached"), SessionStatusTone.Caution, cautionGlyph,
                SessionStatusPrimaryAction.Connect, strings);
        if (input.HasOwnedTarget && input.OwnedState == SessionState.Stopped)
            return Create(strings.GetString("SessionStatusStopped"), SessionStatusTone.Neutral, neutralGlyph,
                SessionStatusPrimaryAction.None, strings);
        if (!input.HasSuccessfulDiscovery)
            return Create(strings.GetString("SessionStatusWslcUnknown"), SessionStatusTone.Neutral, neutralGlyph,
                SessionStatusPrimaryAction.Discover, strings);
        if (input.SelectedSessionName is not null)
            return Create(strings.GetString("ShellNotConnectedTitle"), SessionStatusTone.Neutral, neutralGlyph,
                SessionStatusPrimaryAction.Connect, strings);
        return Create(strings.GetString("SessionStatusNone"), SessionStatusTone.Neutral, neutralGlyph,
            input.OwnedSessionsSupported ? SessionStatusPrimaryAction.Create : SessionStatusPrimaryAction.Discover,
            strings);
    }

    public static bool CanPresentRetainedState(SessionStatusInput input) =>
        input.ConnectedSessionName is null && !input.HasOwnedTarget && !input.OwnedFlowFailed &&
        !input.DiscoveryInProgress && !input.DiscoveryFailed &&
        input.HasSuccessfulDiscovery && input.RuntimeReady;

    private static SessionStatusSummary Create(string text, SessionStatusTone tone, string glyph,
        SessionStatusPrimaryAction action, IUiStrings strings, string? accessibleText = null) =>
        new(text, Format(strings.GetString("ShellSessionStatusName"), accessibleText ?? text), tone, glyph, action);

    private static string Format(string format, string argument) =>
        string.Format(CultureInfo.CurrentCulture, format, argument);
}
