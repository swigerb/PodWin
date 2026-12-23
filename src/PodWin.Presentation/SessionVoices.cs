namespace PodWin.Presentation;

/// <summary>
/// One voice per moment while PodWin sets up its session. The title-bar status, the setup card, and the notice are all
/// live regions, so a screen reader would say the same thing two or three times. This decides who speaks:
/// <list type="bullet">
/// <item>While the setup card is on screen, it speaks for the session and the title-bar status stays silent.
/// Otherwise the title-bar status speaks.</item>
/// <item>A failure is spoken once. The notice that an operation ends with says it, so the title bar and the card stay
/// silent about it while an operation works and while that notice is shown.</item>
/// </list>
/// A voice that stays silent for these reasons has still read what it shows, so it does not speak again later when the
/// other voice is gone.
/// </summary>
public static class SessionVoices
{
    /// <summary>
    /// A flow that failed, left its result unknown, or a discovery that failed: the states that a notice reports.
    /// </summary>
    public static bool IsFailure(SessionStatusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.OwnedFlowFailed || input.OwnedOutcomeUnknown || input.DiscoveryFailed;
    }

    /// <summary>
    /// The notice of the operation says a failure. While the operation works, that notice is not shown yet, so the
    /// failure is covered then as well.
    /// </summary>
    public static bool FailureIsCovered(bool operationWorks, bool failureNoticeIsShown) =>
        operationWorks || failureNoticeIsShown;

    /// <summary>The title-bar status speaks only when the card does not, and never for a failure that the notice says.</summary>
    public static bool TitleBarSpeaks(bool setupCardIsShown, bool isFailure, bool failureIsCovered) =>
        !setupCardIsShown && !(isFailure && failureIsCovered);

    /// <summary>The card speaks for the session only while it is on screen, and never for a failure that the notice says.</summary>
    public static bool CardSpeaks(bool setupCardIsShown, bool isFailure, bool failureIsCovered) =>
        setupCardIsShown && !(isFailure && failureIsCovered);
}
