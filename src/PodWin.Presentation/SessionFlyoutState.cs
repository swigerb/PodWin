using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public enum SessionFlyoutAction {
    Discover, Connect, Switch, Disconnect, CheckState, Create, RemoveEmptyRoot, Reconnect, CheckAgain, Terminate
}

// Which lifecycle actions the session flyout shows. Primary actions are listed in display order; Terminate is the only
// secondary (destructive) action and always gets its own row. Hidden actions are collapsed, never merely disabled.
// Enabled state (busy, closing, consent in flight) stays in the window; this type only decides applicability.
public sealed record SessionFlyoutActions(
    IReadOnlyList<SessionFlyoutAction> Primary, IReadOnlyList<SessionFlyoutAction> Secondary)
{
    public bool IsVisible(SessionFlyoutAction action) => Primary.Contains(action) || Secondary.Contains(action);

    public static SessionFlyoutActions For(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var connected = input.ConnectedSessionName is not null;
        List<SessionFlyoutAction> primary = [];

        if (connected)
        {
            if (input.HasPendingSessionSwitch && input.RuntimeReady &&
                input.HasSuccessfulDiscovery && !input.DiscoveryFailed)
                primary.Add(SessionFlyoutAction.Switch);
            // Check state reads only the PodWin-owned session; an external connection has nothing to check.
            if (input.HasOwnedTarget)
                primary.Add(SessionFlyoutAction.CheckState);
            primary.Add(SessionFlyoutAction.Disconnect);
            // Rediscovery retains the connection, so retry discovery remains available to recover from a failed check.
            if (input.DiscoveryFailed)
                primary.Add(SessionFlyoutAction.Discover);
        }
        else
        {
            var ready = input.RuntimeReady && input.HasSuccessfulDiscovery;
            // After an unknown result or a taken name, a kept or registered session may exist. Only a check
            // clears that, so neither Create session nor Reconnect is offered until it does.
            var held = input.SetupHold != SessionSetupHold.None;
            // Mirrors the shell rule: only a retained owner that a consented check proved Running can be connected
            // without picking a session.
            var ownerProvenRunning = ready && !input.DiscoveryFailed && input.HasOwnedTarget &&
                input.OwnedState == SessionState.Running && !input.OwnedOutcomeUnknown && !input.OwnedFlowFailed;
            if (ready && (input.SelectedSessionName is not null || ownerProvenRunning))
                primary.Add(SessionFlyoutAction.Connect);
            if (input.HasOwnedTarget)
                primary.Add(SessionFlyoutAction.CheckState);
            else if (ready && input.OwnedSessionsSupported && !held)
            {
                if (input.RetainedSession == RetainedSessionProbeResult.EmptyPrivateRoot)
                {
                    primary.Add(SessionFlyoutAction.RemoveEmptyRoot);
                    return new(primary, []);
                }
                if (input.RetainedSession is not (
                    RetainedSessionProbeResult.Unusable or RetainedSessionProbeResult.Unknown))
                {
                    if (input.RetainedSession == RetainedSessionProbeResult.Reusable)
                        primary.Add(SessionFlyoutAction.Reconnect);
                    else if (input.RetainedSession == RetainedSessionProbeResult.None)
                        primary.Add(SessionFlyoutAction.Create);
                }
            }
            if (ready && !input.HasOwnedTarget &&
                (held ||
                    input.RetainedSession == RetainedSessionProbeResult.Unknown &&
                    input.RetainedSessionProbeFailed && !input.RetainedSessionProbeInFlight))
                primary.Add(SessionFlyoutAction.CheckAgain);
            primary.Add(SessionFlyoutAction.Discover);
        }

        return new(primary, input.HasOwnedTarget && input.OwnedState != SessionState.Stopped
            ? [SessionFlyoutAction.Terminate]
            : []);
    }
}

public sealed record SessionFlyoutBadge(string Text, SessionStatusTone Tone, string Glyph);

public enum SessionCapability { None, External, Owned }

public sealed record SessionFlyoutState(
    SessionFlyoutBadge Badge,
    SessionFlyoutActions Actions,
    string? StatusText,
    SessionCapability Capability,
    string? CapabilityText,
    string? Guidance,
    string BadgeAutomationName,
    SessionSwitchPlan SwitchPlan = SessionSwitchPlan.None)
{
    private const string neutralGlyph = "\uE703";
    private const string busyGlyph = "\uE895";
    private const string successGlyph = "\uE73E";
    private const string cautionGlyph = "\uE7BA";
    private const string criticalGlyph = "\uE783";

    public static SessionFlyoutState Calculate(SessionStatusInput input, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strings);
        var retainedStatus = SessionStatusViewModel.CanPresentRetainedState(input)
            ? input.RetainedSession switch
            {
                RetainedSessionProbeResult.Reusable =>
                    strings.GetString("SessionFlyoutRetainedSession"),
                RetainedSessionProbeResult.Unusable =>
                    strings.GetString("SessionStorageRetainedSessionUnusable"),
                RetainedSessionProbeResult.EmptyPrivateRoot =>
                    strings.GetString("SessionStorageEmptyPrivateRoot"),
                RetainedSessionProbeResult.Unknown =>
                    strings.GetString(input.RetainedSessionProbeInFlight ||
                        !input.RetainedSessionProbeFailed
                            ? "FirstRunSessionChecking"
                            : "FirstRunSessionCheckFailed"),
                _ => null
            }
            : null;
        var badge = CalculateBadge(input, strings);
        var capability = CalculateCapability(input);
        var capabilityText = capability switch
        {
            SessionCapability.External => strings.GetString("SessionCapabilityExternal"),
            SessionCapability.Owned => strings.GetString("SessionCapabilityOwned"),
            _ => null
        };
        var badgeAutomationName = capabilityText is null
            ? badge.Text
            : Format(strings.GetString("SessionCapabilityBadgeName"), badge.Text, capabilityText);
        return new(
            badge,
            SessionFlyoutActions.For(input),
            retainedStatus,
            capability,
            capabilityText,
            CalculateGuidance(input, strings),
            badgeAutomationName,
            SessionSwitchPlanner.For(input));
    }

    public static SessionCapability CalculateCapability(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.ConnectedSessionName is null
            ? SessionCapability.None
            : input.ConnectedIsOwned
                ? SessionCapability.Owned
                : SessionCapability.External;
    }

    public static string? CalculateGuidance(SessionStatusInput input, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(strings);
        // While PodWin compacts the disk of its session, or can't tell whether Windows still works on it, Create session,
        // Reconnect and Switch to PodWin session are off. The text says why, and what to do, whatever the connection is.
        if (input.SessionDiskCompacting)
            return SessionStartBlockText.For(strings, input.SessionDiskUnknown);
        if (CalculateCapability(input) != SessionCapability.External)
            return null;
        return strings.GetString(GuidanceKey(input));
    }

    // Create session never appears in text while a kept session may exist: an unknown result, a taken name, and a
    // kept-session check that has not finished or failed all send the person to Check again. While PodWin itself holds
    // the attempt, Check again can't help, so the text says to close and reopen PodWin instead.
    internal static string GuidanceKey(SessionStatusInput input)
    {
        if (input.HasOwnedTarget)
            return input.OwnedState == SessionState.Stopped
                ? "OwnedSessionStoppedGuidance"
                : "SessionFlyoutGuidanceOwned";
        if (input.SetupHold != SessionSetupHold.None && input.SetupHoldHeldByPodWin)
            return input.SetupHold == SessionSetupHold.ReopenResultUnknown
                ? "SessionFlyoutGuidanceExternalHeldReopen"
                : "SessionFlyoutGuidanceExternalHeld";
        if (input.SetupHold != SessionSetupHold.None ||
            input.RetainedSession == RetainedSessionProbeResult.Unknown ||
            input.RetainedSessionProbeFailed || input.RetainedSessionProbeInFlight)
            return "SessionFlyoutGuidanceExternalCheck";
        return input.RetainedSession switch
        {
            RetainedSessionProbeResult.Reusable => "SessionFlyoutGuidanceExternalReconnect",
            RetainedSessionProbeResult.Unusable => "SessionFlyoutGuidanceExternalUnusable",
            RetainedSessionProbeResult.EmptyPrivateRoot => "SessionFlyoutGuidanceExternalEmptyPrivateRoot",
            _ => "SessionFlyoutGuidanceExternalCreate"
        };
    }

    public static bool ShowsOwnedStatusLine(
        bool flowIdle, string? statusText, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return !flowIdle &&
            !string.IsNullOrEmpty(statusText) &&
            !string.Equals(
                statusText, strings.GetString("OwnedSessionStateRunning"), StringComparison.Ordinal) &&
            !string.Equals(
                statusText, strings.GetString("OwnedSessionStateStopped"), StringComparison.Ordinal);
    }

    public static string? OwnedStatusLine(
        bool flowIdle, SessionState ownedState, string? statusText, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        if (ownedState == SessionState.Stopped &&
            string.Equals(
                statusText,
                strings.GetString("OwnedSessionStateStopped"),
                StringComparison.Ordinal))
            return strings.GetString("OwnedSessionStoppedGuidance");
        return ShowsOwnedStatusLine(flowIdle, statusText, strings) ? statusText : null;
    }

    // The badge states only what is proven. Running comes solely from a consented check of the retained owner; an
    // owner that was started or reconnected but never read is "not checked", and an unconfirmed outcome is "unknown".
    public static SessionFlyoutBadge CalculateBadge(SessionStatusInput input, IUiStrings strings)
    {
        var connected = input.ConnectedSessionName;
        var owned = connected is not null && input.ConnectedIsOwned;
        var ownedUnconfirmed = input.OwnedOutcomeUnknown ||
            (input.HasOwnedTarget && input.OwnedState == SessionState.Unknown);

        if (input.OwnedOperation != SessionStatusOperation.None)
            return new(strings.GetString(input.OwnedOperation switch
            {
                SessionStatusOperation.Starting => "SessionStatusStarting",
                SessionStatusOperation.Checking => "SessionStatusChecking",
                _ => "SessionStatusTerminating"
            }), SessionStatusTone.Neutral, busyGlyph);

        if (input.DiscoveryInProgress && connected is null)
            return new(strings.GetString("SessionStatusCheckingWslc"), SessionStatusTone.Neutral, busyGlyph);

        if (input.DiscoveryFailed || (input.HasSuccessfulDiscovery && !input.RuntimeReady && connected is null))
            return new(strings.GetString("SessionStatusUnavailable"), SessionStatusTone.Critical, criticalGlyph);

        if (connected is not null)
        {
            var name = owned ? strings.GetString("SessionStatusOwnedName") : connected;
            if (owned && input.OwnedState == SessionState.Stopped)
                return new(strings.GetString("SessionStatusStoppedStale"), SessionStatusTone.Caution, cautionGlyph);
            if (owned && ownedUnconfirmed)
                return new(Format(strings.GetString("SessionStatusConnectedUnknown"), name),
                    SessionStatusTone.Caution, cautionGlyph);

            var badge = input.Inventory switch
            {
                ContainerInventoryState.Stale or ContainerInventoryState.Failed => new SessionFlyoutBadge(
                    Format(strings.GetString("SessionStatusConnectedStale"), name),
                    SessionStatusTone.Caution, cautionGlyph),
                ContainerInventoryState.Ready => new SessionFlyoutBadge(
                    Format(strings.GetString("SessionStatusConnected"), name),
                    SessionStatusTone.Success, successGlyph),
                _ => new SessionFlyoutBadge(
                    Format(strings.GetString("SessionStatusConnected"), name),
                    SessionStatusTone.Neutral, neutralGlyph)
            };
            return owned && input.OwnedFlowFailed
                ? badge with { Tone = SessionStatusTone.Caution, Glyph = cautionGlyph }
                : badge;
        }

        if (SessionStatusViewModel.CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Unknown)
            return input.RetainedSessionProbeInFlight || !input.RetainedSessionProbeFailed
                ? new(strings.GetString("FirstRunSessionChecking"),
                    SessionStatusTone.Neutral, busyGlyph)
                : new(strings.GetString("FirstRunSessionCheckFailed"),
                    SessionStatusTone.Caution, cautionGlyph);
        if (SessionStatusViewModel.CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Reusable)
            return new(strings.GetString("SessionStatusRetained"), SessionStatusTone.Caution, cautionGlyph);
        if (SessionStatusViewModel.CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.Unusable)
            return new(strings.GetString("SessionStatusRetainedUnusable"),
                SessionStatusTone.Caution, cautionGlyph);
        if (SessionStatusViewModel.CanPresentRetainedState(input) &&
            input.RetainedSession == RetainedSessionProbeResult.EmptyPrivateRoot)
            return new(strings.GetString("SessionStatusEmptyPrivateRoot"),
                SessionStatusTone.Caution, cautionGlyph);
        if (input.HasOwnedTarget && ownedUnconfirmed)
            return new(strings.GetString(input.OwnedOutcomeUnknown
                ? "SessionFlyoutBadgeDetachedUnknown" : "SessionFlyoutBadgeDetachedNotChecked"),
                SessionStatusTone.Caution, cautionGlyph);
        if (ownedUnconfirmed)
            return new(strings.GetString("ShellSessionStatusUnknown"), SessionStatusTone.Caution, cautionGlyph);
        if (input.OwnedFlowFailed)
            return new(strings.GetString("ShellSessionStatusAttention"), SessionStatusTone.Caution, cautionGlyph);
        if (input.HasOwnedTarget && input.OwnedState == SessionState.Running)
            return new(strings.GetString("SessionFlyoutBadgeDetachedRunning"), SessionStatusTone.Caution, cautionGlyph);
        if (input.HasOwnedTarget && input.OwnedState == SessionState.Stopped)
            return new(strings.GetString("SessionFlyoutBadgeDetachedStopped"), SessionStatusTone.Neutral, neutralGlyph);
        if (!input.HasSuccessfulDiscovery)
            return new(strings.GetString("SessionStatusWslcUnknown"), SessionStatusTone.Neutral, neutralGlyph);
        return new(strings.GetString("SessionFlyoutBadgeDisconnected"), SessionStatusTone.Neutral, neutralGlyph);
    }

    private static string Format(string format, string argument) =>
        string.Format(CultureInfo.CurrentCulture, format, argument);

    private static string Format(string format, string argument1, string argument2) =>
        string.Format(CultureInfo.CurrentCulture, format, argument1, argument2);
}
