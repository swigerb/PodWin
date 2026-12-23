using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

// Wording for session-scoped consent dialogs.
public static class SessionConsentText
{
    public static ConsentContent Connect(IUiStrings strings, RuntimeSession session) => new(
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ShellConnectTitle"), session.Name),
        Fields(strings, session),
        strings.GetString("ShellConnectMessage"),
        strings.GetString("ShellConnectConfirm"),
        strings.GetString("ShellDialogCancel"));

    public static ConsentContent Switch(
        IUiStrings strings, RuntimeSession session, RuntimeSession connectedSession, ShellCounts shells = default)
    {
        var content = Connect(strings, session);
        return content with
        {
            Explanation = OpenShellText.Append(string.Concat(
                string.Format(
                    CultureInfo.CurrentCulture,
                    strings.GetString("ShellSwitchConnectMessage"),
                    connectedSession.Name),
                " ",
                content.Explanation), OpenShellText.Disconnect(strings, shells))
        };
    }

    /// <summary>
    /// The review for connecting to a session. While another session is connected it is a Switch, and it names the shells of
    /// the session that closes: they stay open there, or may not open. Shells of any other session don't change it.
    /// </summary>
    public static ConsentContent ConnectOrSwitch(
        IUiStrings strings, RuntimeSession selected, RuntimeSession? connected, OpenShellList shells)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(shells);
        return connected is not null && connected != selected
            ? Switch(strings, selected, connected, shells.CountsIn(connected))
            : Connect(strings, selected);
    }

    public static ConsentContent NetworkRead(IUiStrings strings, RuntimeSession target) => new(
        strings.GetString("NetworksConfirmTitle"),
        Fields(strings, target),
        strings.GetString("NetworksConfirmExplanation"),
        strings.GetString("NetworksConfirmRead"),
        strings.GetString("NetworksConfirmCancel"));

    private static ImmutableArray<ConsentField> Fields(IUiStrings strings, RuntimeSession session) =>
    [
        new(strings.GetString("ConsentFieldSession"), session.Name),
        new(strings.GetString("ConsentFieldSessionId"), session.Id.ToString(CultureInfo.CurrentCulture), Monospace: true)
    ];

    public static ConsentContent Create(
        IUiStrings strings, SessionCreationRequest request, RuntimeChannel channel) => Launch(
        strings, request, "SessionLaunchCreateConnectTitle", channel switch
        {
            RuntimeChannel.Direct => "SessionLaunchCreateConnectExplanation",
            RuntimeChannel.Store => "SessionLaunchCreateConnectExplanationStore",
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        }, "SessionLaunchCreateConnectConfirm");

    public static ConsentContent Reconnect(IUiStrings strings, SessionCreationRequest request) => Launch(
        strings, request, "SessionLaunchReconnectConnectTitle",
        "SessionLaunchReconnectConnectExplanation", "SessionLaunchReconnectConnectConfirm");

    public static ConsentContent Observe(IUiStrings strings, RuntimeSession session) => Owned(
        strings, session, "OwnedSessionObserveTitle", "OwnedSessionObserveMessage", "OwnedSessionObserveConfirm");

    /// <summary>One consent for the state check and the connection, like Create &amp; connect.</summary>
    public static ConsentContent CheckAndConnect(IUiStrings strings, RuntimeSession session) => Owned(
        strings, session, "SessionLaunchCheckConnectTitle", "SessionLaunchCheckConnectExplanation",
        "SessionLaunchCheckConnectConfirm");

    /// <summary>
    /// The one review for Switch to PodWin session. It names the connection that closes, the PodWin session, and the
    /// settings when a session is created or reopened. Creating and reopening keep the facts of their own consent.
    /// </summary>
    public static ConsentContent SwitchToPodWinSession(
        IUiStrings strings, RuntimeChannel channel, SessionSwitchReview review)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(review);
        List<ConsentField> fields =
        [
            new(strings.GetString("SessionSwitchFieldConnection"), review.Connection.Name),
            new(strings.GetString("SessionSwitchFieldConnectionId"),
                review.Connection.Id.ToString(CultureInfo.CurrentCulture), Monospace: true),
            new(strings.GetString("SessionSwitchFieldPodWinSession"), review.PodWinSessionName)
        ];
        if (review.PodWinSession is { } held)
            fields.Add(new(strings.GetString("SessionSwitchFieldPodWinSessionId"),
                held.Id.ToString(CultureInfo.CurrentCulture), Monospace: true));
        if (review.Settings is { } settings)
            fields.AddRange(RequestFields(strings, settings));
        var body = review.Plan switch
        {
            SessionSwitchPlan.Create => strings.GetString(channel switch
            {
                RuntimeChannel.Direct => "SessionLaunchCreateConnectExplanation",
                RuntimeChannel.Store => "SessionLaunchCreateConnectExplanationStore",
                _ => throw new ArgumentOutOfRangeException(nameof(channel))
            }),
            SessionSwitchPlan.Reopen => strings.GetString("SessionLaunchReconnectConnectExplanation"),
            SessionSwitchPlan.Check => strings.GetString("SessionSwitchCheckExplanation"),
            SessionSwitchPlan.UseRunning => strings.GetString("SessionSwitchUseRunningExplanation"),
            _ => throw new ArgumentOutOfRangeException(nameof(review))
        };
        return new(
            strings.GetString("SessionSwitchTitle"),
            [.. fields],
            string.Concat(
                string.Format(CultureInfo.CurrentCulture, strings.GetString("SessionSwitchLead"),
                    review.Connection.Name),
                "\n\n",
                body),
            strings.GetString("SessionSwitchConfirm"),
            strings.GetString("OwnedSessionObserveCancel"));
    }

    /// <param name="shells">The shells that are open or opening in this session. They end with it, and the question says so.</param>
    public static ConsentContent Terminate(IUiStrings strings, RuntimeSession session, ShellCounts shells = default)
    {
        var content = Owned(
            strings, session, "SessionLaunchTerminateTitle", "SessionLaunchTerminateExplanation",
            "SessionLaunchTerminateConfirm", ConsentTone.Caution);
        return content with { Explanation = OpenShellText.Append(content.Explanation, OpenShellText.Terminate(strings, shells)) };
    }

    /// <summary>
    /// What Load and Run show when the connection can't serve them. The text names the real cause, the primary button is
    /// the same action as the Images bar and the Pull dialog offer, and Cancel is the default and changes nothing.
    /// </summary>
    public static ConsentContent SessionNeeded(IUiStrings strings, string titleKey, SessionSwitchViewModel need)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentException.ThrowIfNullOrEmpty(titleKey);
        ArgumentNullException.ThrowIfNull(need);
        return new(
            strings.GetString(titleKey), [], need.Reason, need.ActionText, strings.GetString("ShellDialogCancel"));
    }

    public static ConsentContent Exit(IUiStrings strings, RuntimeSession session) =>
        Exit(strings, session, SessionState.Unknown);

    /// <summary>
    /// The question when PodWin closes. With shells open it keeps every sentence that it has and adds the one about the
    /// shells. Keeping PodWin open is the default, and its button says so.
    /// </summary>
    public static ConsentContent Exit(
        IUiStrings strings, RuntimeSession session, SessionState state, ShellCounts shells = default)
    {
        var content = Owned(
            strings,
            session,
            "OwnedSessionExitTitle",
            state == SessionState.Stopped
                ? "OwnedSessionExitStoppedExplanation"
                : "OwnedSessionExitExplanation",
            "OwnedSessionExitConfirm",
            ConsentTone.Caution);
        return shells.IsNone
            ? content
            : content with
            {
                Explanation = OpenShellText.Append(content.Explanation, OpenShellText.Exit(strings, shells)),
                CloseButton = strings.GetString("ContainerShellExitKeepOpen")
            };
    }

    /// <summary>The question when PodWin closes with shells open but no session of its own to release.</summary>
    public static ConsentContent ExitWithShells(IUiStrings strings, ShellCounts shells) => new(
        strings.GetString("ContainerShellExitOnlyTitle"),
        [],
        OpenShellText.Exit(strings, shells),
        strings.GetString("ContainerShellExitOnlyConfirm"),
        strings.GetString("ContainerShellExitKeepOpen"),
        ConsentTone.Caution);

    /// <summary>
    /// Disconnecting has no question today. While a shell is open or opening it gets one: an open shell stays open and keeps
    /// the session running, and a shell that is still opening may not open.
    /// </summary>
    public static ConsentContent Disconnect(IUiStrings strings, RuntimeSession session, ShellCounts shells) => new(
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerShellDisconnectTitle"), session.Name),
        Fields(strings, session),
        OpenShellText.Disconnect(strings, shells),
        strings.GetString("ContainerShellDisconnectConfirm"),
        strings.GetString("ShellDialogCancel"));

    /// <summary>
    /// The question that Disconnect asks, or null when it asks nothing: only a shell of the session that closes, open or still
    /// opening, makes it ask. Shells of any other session don't, and neither does a missing session.
    /// </summary>
    public static ConsentContent? DisconnectQuestion(IUiStrings strings, RuntimeSession? session, OpenShellList shells)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(shells);
        return session is not null && shells.CountsIn(session) is { IsNone: false } counts
            ? Disconnect(strings, session, counts)
            : null;
    }

    /// <param name="shells">The shells that are open or opening. The question says what closing PodWin does to them.</param>
    public static ConsentContent UnknownExit(
        IUiStrings strings, SessionCreationRequest request, ShellCounts shells = default)
    {
        var content = new ConsentContent(
            strings.GetString("OwnedSessionUnknownExitTitle"),
            [
                new(strings.GetString("ConsentFieldSession"), request.Name),
                new(strings.GetString("ConsentFieldSessionId"), strings.GetString("ConsentValueNotConfirmed")),
                .. RequestFields(strings, request)
            ],
            strings.GetString("OwnedSessionUnknownExitExplanation"),
            strings.GetString("OwnedSessionExitConfirm"),
            strings.GetString("OwnedSessionObserveCancel"),
            ConsentTone.Caution);
        return shells.IsNone
            ? content
            : content with
            {
                Explanation = OpenShellText.Append(content.Explanation, OpenShellText.Exit(strings, shells)),
                CloseButton = strings.GetString("ContainerShellExitKeepOpen")
            };
    }

    public static ConsentContent RepairStorage(
        IUiStrings strings, string path, string userName) => new(
        strings.GetString("SessionStorageRepairTitle"),
        [
            new(strings.GetString("ConsentFieldPath"), path, Monospace: true),
            new(strings.GetString("ConsentFieldAccount"), userName)
        ],
        string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString("SessionStorageRepairExplanation"),
            path,
            userName),
        strings.GetString("SessionStorageRepairConfirm"),
        strings.GetString("ShellDialogCancel"));

    public static ConsentContent RemoveEmptySessionRoot(IUiStrings strings, string path) => new(
        strings.GetString("SessionStorageRemoveEmptyTitle"),
        [new(strings.GetString("ConsentFieldPath"), path, Monospace: true)],
        string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString("SessionStorageRemoveEmptyExplanation"),
            path),
        strings.GetString("SessionStorageRemoveEmptyConfirm"),
        strings.GetString("ShellDialogCancel"),
        ConsentTone.Caution);

    private static ConsentContent Launch(
        IUiStrings strings, SessionCreationRequest request, string title, string explanation, string confirm) => new(
        string.Format(CultureInfo.CurrentCulture, strings.GetString(title), request.Name),
        [new(strings.GetString("ConsentFieldSession"), request.Name), .. RequestFields(strings, request)],
        strings.GetString(explanation),
        strings.GetString(confirm),
        strings.GetString("OwnedSessionObserveCancel"));

    private static ConsentContent Owned(
        IUiStrings strings, RuntimeSession session, string title, string explanation, string confirm,
        ConsentTone tone = ConsentTone.Informational) => new(
        string.Format(CultureInfo.CurrentCulture, strings.GetString(title), session.Name, session.Id),
        Fields(strings, session),
        strings.GetString(explanation),
        strings.GetString(confirm),
        strings.GetString("OwnedSessionObserveCancel"),
        tone);

    private static ImmutableArray<ConsentField> RequestFields(IUiStrings strings, SessionCreationRequest request) =>
    [
        new(strings.GetString("ConsentFieldCpus"), request.CpuCount.ToString(CultureInfo.CurrentCulture)),
        new(strings.GetString("ConsentFieldMemory"),
            string.Format(CultureInfo.CurrentCulture, strings.GetString("ConsentValueMemory"), request.MemorySizeInMB))
    ];
}
