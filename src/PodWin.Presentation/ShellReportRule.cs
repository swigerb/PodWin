using PodWin.Core.Shells;

namespace PodWin.Presentation;

/// <summary>
/// Which report of a shell may take the page's result banner. A shell reports that it opened some seconds after the person
/// asked, and that it ended, which can be hours later. Both come on their own, over whatever the banner shows by then. A
/// result that still needs the person is never lost to them: an error, a warning, or a result that offers Refresh stays. Every
/// other report of a shell still shows, because it may be the only word that the person gets: there may be no terminal window
/// to say that the connection to the shell was lost or that the shell wasn't opened.
/// </summary>
public static class ShellReportRule
{
    /// <param name="state">The report of the shell that has arrived.</param>
    /// <param name="open">What the banner shows now, or nothing when it is closed.</param>
    public static bool MayReplace(ShellLaunchState state, OutcomePresentation? open)
    {
        if (state is not (ShellLaunchState.Opened or ShellLaunchState.Ended) || open is null)
            return true;
        return (open.Severity is OutcomeSeverity.Informational or OutcomeSeverity.Success) && !open.OffersRefresh;
    }
}
