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
    NameInUse
}

/// <summary>How a check for a held result ended.</summary>
public enum SetupHoldCheckOutcome
{
    /// <summary>Nothing is held, or a later check superseded this one.</summary>
    NotCurrent,

    /// <summary>The check couldn't read everything it needs, so the hold stays.</summary>
    Inconclusive,

    /// <summary>No session is registered under the name. The folder check decides the next offer.</summary>
    Cleared,

    /// <summary>A registered session has the name, so another program still has it open.</summary>
    NameInUse
}
