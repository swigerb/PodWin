namespace PodWin.Presentation;

/// <summary>
/// The step of Create &amp; connect, Reconnect &amp; connect, or Check &amp; connect that is working now. Starting
/// creates or reopens the session, Checking proves that it runs, and Reading reads its lists.
/// </summary>
public enum SessionSetupStep
{
    None,
    Starting,
    Checking,
    Reading
}

/// <summary>The step that failed while PodWin keeps the session, so the next action can pick up there.</summary>
public enum SessionSetupFailedStep
{
    None,
    Check,
    Read
}

/// <summary>
/// A result that keeps <b>Create session</b> and <b>Reconnect</b> away until a check clears it. An unknown result may
/// have left a session behind. A taken name means that another program still has the session open.
/// </summary>
public enum SessionSetupHold
{
    None,
    ResultUnknown,
    NameInUse,

    /// <summary>
    /// The same as <see cref="ResultUnknown"/> after <b>Reconnect</b>, so that its texts ask whether the session was
    /// opened and not whether one was created. Everything else treats it as an unknown result.
    /// </summary>
    ReopenResultUnknown
}

/// <summary>How a check for a held result ended.</summary>
public enum SetupHoldCheckOutcome
{
    /// <summary>Nothing is held, or a later check superseded this one.</summary>
    NotCurrent,

    /// <summary>The check couldn't read everything it needs, so the hold stays.</summary>
    Inconclusive,

    /// <summary>
    /// PodWin still holds the attempt, so its own lock keeps the folder unreadable. Only closing PodWin lets go, and
    /// no check can lift the hold before that.
    /// </summary>
    HeldByPodWin,

    /// <summary>No session is registered under the name. The folder check decides the next offer.</summary>
    Cleared,

    /// <summary>A registered session has the name, so another program still has it open.</summary>
    NameInUse
}

/// <summary>
/// What the last <b>Check again</b> found, for the card to say next to its own text. A check always reports, also when
/// it changed nothing, so the person is never left with a button that did nothing.
/// </summary>
public enum SetupCheckReport
{
    /// <summary>No check has finished since the last attempt.</summary>
    None,

    /// <summary>The check finished and the card now shows what it found.</summary>
    Checked,

    /// <summary>The check finished and found the same as before.</summary>
    NothingChanged,

    /// <summary>The check couldn't read the folder or the session list, so it proved nothing.</summary>
    CouldNotRead
}

/// <summary>The one sentence that a check puts before the text of the card or the flyout.</summary>
public static class SetupCheckReportText
{
    public static string? Key(SetupCheckReport report) => report switch
    {
        SetupCheckReport.Checked => "SessionCheckDone",
        SetupCheckReport.NothingChanged => "SessionCheckNothingChanged",
        SetupCheckReport.CouldNotRead => "SessionCheckCouldNotRead",
        _ => null
    };

    public static string Compose(IUiStrings strings, SetupCheckReport report, string text)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return Key(report) is { } key ? string.Concat(strings.GetString(key), " ", text) : text;
    }
}
