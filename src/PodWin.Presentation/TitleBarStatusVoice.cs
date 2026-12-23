namespace PodWin.Presentation;

/// <summary>
/// Whether the title-bar status speaks when the shell applies it. It remembers the last name and whether that status
/// showed a failure, so a failure that was already there when the status changed for another reason, such as a connection
/// to another session, is old news and does not take away the voice of that change. The name is set whether or not the
/// status speaks, and what stays silent counts as read. <see cref="VoiceOrder"/> holds the rule.
/// </summary>
public sealed class TitleBarStatusVoice
{
    private string name = string.Empty;
    private bool showedFailure;

    /// <summary>The shell applied this status. Returns true when the title bar raises its live-region event.</summary>
    public bool Speaks(
        SessionStatusInput status, string automationName, bool setupCardIsShown, bool operationRuns,
        bool noticeSaysFailure)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(automationName);
        var changed = !string.Equals(name, automationName, StringComparison.Ordinal);
        name = automationName;
        var showsFailure = VoiceOrder.StatusShowsAFailure(status);
        var failureIsNew = showsFailure && !showedFailure;
        showedFailure = showsFailure;
        return changed && VoiceOrder.TitleBarSessionStatusSpeaks(
            setupCardIsShown, failureIsNew, operationRuns, noticeSaysFailure);
    }
}
