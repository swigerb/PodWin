using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App.Controls;

/// <summary>
/// How an InfoBar is heard when its result can change while it is open. WinUI makes the bar say its severity, title and
/// message when it opens, but only if its automation peer already exists, and it says nothing when an open bar shows a
/// new result. Closing the bar and opening it again would say it, but WinUI says "dismissed" in between. So every such
/// bar creates its peer when it is built, which makes its first opening heard, and says a result that replaces an open
/// one through that peer. The result banner and the two notices of Agent Sandboxes all use this one way.
/// </summary>
internal static class InfoBarVoice
{
    // Narrator tells one kind of notification from another by this id, so each bar has its own.
    public const string OperationOutcome = "PodWinOperationOutcome";
    public const string AgentSandboxesAction = "PodWinAgentSandboxesAction";
    public const string RetainedStorageNotice = "PodWinRetainedStorageNotice";

    /// <summary>Creates the peer of the bar before it first opens.</summary>
    public static void Prepare(InfoBar bar) => FrameworkElementAutomationPeer.CreatePeerForElement(bar);

    /// <summary>
    /// Says the result that replaced the one an open bar shows, without closing the bar and without saying it twice. A
    /// bar that is not on screen stays silent, and so does a window that is closing.
    /// </summary>
    public static void SayChange(InfoBar bar, string title, string message, string activityId) =>
        AppShutdown.Run(bar, () =>
            (FrameworkElementAutomationPeer.FromElement(bar) ?? FrameworkElementAutomationPeer.CreatePeerForElement(bar))
                ?.RaiseNotificationEvent(
                    AutomationNotificationKind.ActionCompleted,
                    AutomationNotificationProcessing.ImportantMostRecent,
                    title.Length == 0 ? message : title + Environment.NewLine + message,
                    activityId));
}
