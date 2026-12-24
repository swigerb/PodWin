using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace PodWin.App.Controls;

/// <summary>
/// How an InfoBar is heard when its result can change while it is open. WinUI makes the bar say its severity, title and
/// message when it opens, but only if its automation peer already exists, and it says nothing when an open bar shows a
/// new result. Closing the bar and opening it again would say it, but WinUI says "dismissed" in between. So every such
/// bar gets its peer, which makes a result that opens it heard, and a result that replaces an open one is said through
/// that peer. The result banner, the three notices of Agent Sandboxes and the shell's notice all use this one way.
/// </summary>
/// <remarks>
/// The peer comes when the bar has loaded, not when it is built. A page that is opened again shows the result that it
/// still has: the bar opens while the page is being built, before WinUI applies its template, and WinUI then says that
/// the bar opened as soon as it applies the template if the peer exists by then. A peer from the constructor would read
/// that old result aloud on every visit. Loaded comes after the template, and a result that opens later is news.
/// </remarks>
internal static class InfoBarVoice
{
    // Narrator tells one kind of notification from another by this id, so each bar has its own.
    public const string OperationOutcome = "PodWinOperationOutcome";
    public const string AgentSandboxesAction = "PodWinAgentSandboxesAction";
    public const string RetainedStorageNotice = "PodWinRetainedStorageNotice";
    public const string EarlierConfigurationsNotice = "PodWinEarlierConfigurationsNotice";
    public const string ShellNotice = "PodWinShellNotice";

    /// <summary>
    /// Gives the bar its peer once it has loaded, so that what the bar already shows when its page opens is not read, and
    /// what it shows afterwards is. Call it where the bar is built.
    /// </summary>
    public static void Prepare(InfoBar bar)
    {
        bar.Loaded += (_, _) => CreatePeer(bar);
        if (bar.IsLoaded)
            CreatePeer(bar);
    }

    private static void CreatePeer(InfoBar bar) =>
        AppShutdown.Run(bar, () => FrameworkElementAutomationPeer.CreatePeerForElement(bar));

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
