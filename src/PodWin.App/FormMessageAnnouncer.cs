using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

/// <summary>
/// Reads a form's messages beside its fields out once, after the person stops typing. The Review hint is the form's one
/// live region and reads its own message through <c>controls:LiveText</c>. The messages beside the fields are announced as
/// one notification, without the one that the hint says, so nothing is read twice.
/// </summary>
internal sealed class FormMessageAnnouncer : IDisposable
{
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(700);
    private readonly DispatcherQueueTimer timer;
    private readonly SettledAnnouncement announcement;
    private readonly TextBlock reviewHint;
    private readonly Func<IReadOnlyList<string>> currentMessages;
    private readonly Func<string, bool> isInReviewHint;
    private readonly string activityId;

    public FormMessageAnnouncer(
        DispatcherQueue queue, TextBlock reviewHint, Func<IReadOnlyList<string>> currentMessages,
        Func<string, bool> isInReviewHint, string activityId)
    {
        this.reviewHint = reviewHint;
        this.currentMessages = currentMessages;
        this.isInReviewHint = isInReviewHint;
        this.activityId = activityId;
        announcement = new(currentMessages());
        timer = queue.CreateTimer();
        timer.Interval = typingPause;
        timer.IsRepeating = false;
        timer.Tick += Timer_Tick;
    }

    /// <summary>Call on every edit. Each edit restarts the wait, so a message is read after typing stops.</summary>
    public void Edited()
    {
        timer.Stop();
        timer.Start();
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Timer_Tick;
    }

    private void Timer_Tick(DispatcherQueueTimer sender, object args)
    {
        // A message that the hint shows is read by the hint, so it is counted as read here and never said again.
        var beside = announcement.NewAmong(currentMessages()).Where(message => !isInReviewHint(message)).ToArray();
        if (beside.Length == 0)
            return;
        var peer = FrameworkElementAutomationPeer.FromElement(reviewHint)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(reviewHint);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,
            string.Join(" ", beside), activityId);
    }
}
