namespace PodWin.Presentation;

/// <summary>What a page that reads a list tells <see cref="VoiceOrder"/> about itself.</summary>
public interface IPageVoices
{
    /// <summary>The page's result banner. It reports an operation and the list read that followed it.</summary>
    OutcomeBannerViewModel Outcome { get; }

    /// <summary>A pull or a load runs. Its own status line is the voice of the page until it ends.</summary>
    bool IsTransferRunning { get; }

    /// <summary>The list is read and current.</summary>
    bool IsListCurrent { get; }

    /// <summary>The last read failed or was canceled, so the list on screen is out of date.</summary>
    bool IsListOutOfDate { get; }

    /// <summary>A line on the page says how the last read went.</summary>
    bool IsReadLineShown { get; }

    /// <summary>
    /// The count that the page's count line shows last changed because the person filtered or sorted the list, and no
    /// read came since. A result banner reports reads, so it says nothing about this count, and the line speaks.
    /// </summary>
    bool CountFollowsFilter => false;
}

/// <summary>The kinds of line that a page's state can cover. A line of any other kind is covered only by a dialog.</summary>
public static class VoiceSubject
{
    /// <summary>Loading, stale, failed or the snapshot: what a read did.</summary>
    public const string Read = "Read";

    /// <summary>The count of a list that was read. It speaks only while the list is current.</summary>
    public const string Count = "Count";
}

/// <summary>
/// One voice speaks at a time. In this order: an open dialog, then a result banner, then a status line, then the
/// footer. A voice stays silent when one above it already says the same thing, and what it shows then counts as read, so
/// it does not speak again when the louder voice is gone. A dialog says nothing about the page behind it unless it gives
/// the result of what finished there, so what changed behind it is said when the dialog closes. Every place that
/// decides this asks here.
/// </summary>
public static class VoiceOrder
{
    /// <summary>
    /// A dialog speaks for everything behind it. The lines inside it speak for the dialog.
    /// </summary>
    public static bool DialogCovers(bool dialogIsOpen, bool lineIsInsideDialog) =>
        dialogIsOpen && !lineIsInsideDialog;

    /// <summary>
    /// The page's read lines stay silent while a pull or a load runs, because its status line speaks. They also stay
    /// silent while the result banner reports the read: it says that the list was read again, or that it needs a
    /// read. A banner that no longer offers the refresh has said what it had to say, so a later failed read is news
    /// again, and only the read line can say it.
    /// </summary>
    public static bool ReadLinesAreCovered(IPageVoices page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.IsTransferRunning ||
            page.Outcome.ReportsRead && (page.Outcome.OffersRefresh || !page.IsListOutOfDate);
    }

    /// <summary>
    /// What the voices above a line do for it. A result or a transfer on its page says what a read line shows. An open
    /// dialog hides every line behind it and says nothing, so the line keeps what it has to say until the dialog closes,
    /// unless the dialog gives the result of what finished behind it. The lines inside the dialog speak for the dialog.
    /// </summary>
    public static StatusLineCover Cover(
        string subject, IPageVoices? page, bool dialogIsOpen, bool dialogGivesResult, bool lineIsInsideDialog)
    {
        if (page is not null && ResultOrTransferSays(subject, page))
            return StatusLineCover.Said;
        if (!DialogCovers(dialogIsOpen, lineIsInsideDialog))
            return StatusLineCover.None;
        return dialogGivesResult ? StatusLineCover.Said : StatusLineCover.Dialog;
    }

    private static bool ResultOrTransferSays(string subject, IPageVoices page)
    {
        // A result reports a read. A count that changed because the person filtered the list is no read, so a result
        // that is still open does not cover it.
        var coveredByResult = ReadLinesAreCovered(page) && !page.CountFollowsFilter;
        return subject switch
        {
            VoiceSubject.Read => coveredByResult,
            VoiceSubject.Count => coveredByResult || !page.IsListCurrent,
            _ => false
        };
    }

    /// <summary>
    /// The count caption of Containers is not a live line, and the footer says a read. A count that changes while the
    /// snapshot stays the same changed because the person filtered the list, and only the page says that. A count
    /// that arrives with a new snapshot is a read, and saying it here as well would be two voices.
    /// </summary>
    public static bool PageSpeaksForCount(DateTimeOffset? announcedSnapshot, DateTimeOffset? snapshot) =>
        announcedSnapshot == snapshot;

    /// <summary>
    /// The status shows what a failure leaves behind: a flow that failed or ended unknown, or a discovery that failed. The
    /// notice that the operation ends with says these results.
    /// </summary>
    public static bool StatusShowsAFailure(SessionStatusInput status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.OwnedFlowFailed || status.OwnedOutcomeUnknown || status.DiscoveryFailed;
    }

    /// <summary>
    /// The title-bar status says the state of the PodWin session in a short line, and the setup card says it in full while
    /// it is on screen. The title bar sits below the card, so it stays silent while the card is shown. A failure that the
    /// notice says is covered too: the notice is the result banner, so it speaks for the title bar as it speaks for the
    /// card's line. The notice opens when the operation ends, so a new failure that shows while an operation still runs is
    /// covered before the notice is open, and one that shows after the notice opened is covered by it. What stays silent
    /// counts as read, so it is not said again later. Everything else is spoken, such as a step on its way and a success
    /// that has no notice, also while the card is gone because PodWin is connected or another page is open.
    /// </summary>
    /// <param name="setupCardIsShown">The setup card is on screen.</param>
    /// <param name="failureIsNew">The status shows a failure that the last status did not show.</param>
    /// <param name="operationRuns">An operation of the shell or of the session runs, so its notice is still to come.</param>
    /// <param name="noticeSaysFailure">The notice is open as a warning or an error.</param>
    public static bool TitleBarSessionStatusSpeaks(
        bool setupCardIsShown, bool failureIsNew, bool operationRuns, bool noticeSaysFailure) =>
        !setupCardIsShown && !(failureIsNew && (operationRuns || noticeSaysFailure));

    /// <summary>
    /// The footer says how many containers and images the last read found. It stays silent when the page it sits under
    /// already says that read with a line, a transfer or a result, and when a dialog gives the result. Any other dialog
    /// hides the footer, which then waits for the dialog to close.
    /// </summary>
    public static StatusLineCover FooterCover(IPageVoices? page, bool dialogIsOpen, bool dialogGivesResult)
    {
        if (page is not null && (page.IsReadLineShown || page.IsTransferRunning || page.Outcome.ReportsRead))
            return StatusLineCover.Said;
        if (!dialogIsOpen)
            return StatusLineCover.None;
        return dialogGivesResult ? StatusLineCover.Said : StatusLineCover.Dialog;
    }
}
