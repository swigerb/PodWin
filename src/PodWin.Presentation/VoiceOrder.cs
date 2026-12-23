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
/// footer. A voice stays silent when one above it already speaks for the same thing, and what it shows then counts as
/// read, so it does not speak again when the louder voice is gone. Every place that decides this asks here.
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

    /// <summary>Whether a line of this subject is covered, by a dialog or by its page.</summary>
    public static bool IsCovered(string subject, IPageVoices? page, bool dialogIsOpen, bool lineIsInsideDialog)
    {
        if (DialogCovers(dialogIsOpen, lineIsInsideDialog))
            return true;
        if (page is null)
            return false;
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
    /// The footer says how many containers and images the last read found. It stays silent when a dialog is open, and
    /// when the page it sits under already says that read with a line, a transfer or a result.
    /// </summary>
    public static bool FooterIsCovered(IPageVoices? page, bool dialogIsOpen) =>
        dialogIsOpen ||
        page is not null && (page.IsReadLineShown || page.IsTransferRunning || page.Outcome.ReportsRead);
}
