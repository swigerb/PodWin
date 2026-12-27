using System.Globalization;

namespace PodWin.Presentation;

/// <summary>What the page shows once a launch is over: the report that <see cref="OutcomeRule"/> turns into the banner, and the list read it rests on.</summary>
public sealed record StarterLaunchBanner(OperationReport Report, InventoryRefresh Refresh);

/// <summary>
/// The one banner that every way out of "Pull &amp; run" ends in after a pull. Its title says what happened to the image and to
/// the container, so a person who reads only the title has both facts. The severity and the words about the list come from
/// <see cref="OutcomeRule"/>, the same rule as every other result.
/// </summary>
public static class StarterLaunchOutcome
{
    /// <summary>
    /// The banner for a launch, or null when there is nothing to add: the person declined the pull, or the pull ended without an
    /// image and has already shown its own result.
    /// </summary>
    public static StarterLaunchBanner? For(IUiStrings strings, StarterLaunchResult result)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(result);

        switch (result.Exit)
        {
            case StarterLaunchExit.ImageNotIdentified:
                return BeforeRun(strings, result, OperationResult.NeedsAttention,
                    "StarterLaunchOutcomeNotIdentifiedTitle", "StarterLaunchOutcomeNotIdentifiedMessage");
            case StarterLaunchExit.SessionChanged:
                return BeforeRun(strings, result, OperationResult.NeedsAttention,
                    "StarterLaunchOutcomeChangedTitle", "StarterLaunchOutcomeChangedMessage");
            case StarterLaunchExit.RunFormCanceled:
            case StarterLaunchExit.RunReviewDeclined:
                return BeforeRun(strings, result, OperationResult.Succeeded,
                    "StarterLaunchOutcomeDeclinedTitle", "StarterLaunchOutcomeDeclinedMessage");
            case StarterLaunchExit.RunNotStarted:
            case StarterLaunchExit.RunUnknown:
            case StarterLaunchExit.ExitedQuickly:
            case StarterLaunchExit.Started:
                return AfterRun(strings, result);
            default:
                return null;
        }
    }

    // No container was asked for, so the list that the pull left is the list that matters.
    private static StarterLaunchBanner BeforeRun(
        IUiStrings strings, StarterLaunchResult result, OperationResult kind, string titleKey, string messageKey) =>
        new(new(kind, strings.GetString(titleKey), strings.GetString(messageKey)), result.PullRefresh);

    private static StarterLaunchBanner AfterRun(IUiStrings strings, StarterLaunchResult result)
    {
        var run = result.Run?.Result is { } ran ? ContainerRunOutcomePresenter.Report(strings, ran, result.Run.Trace) : null;
        // The list can show a container after a create that reported an error, so nobody knows whether the container is there.
        var exit = result.Exit == StarterLaunchExit.RunNotStarted && run?.Result == OperationResult.Unknown
            ? StarterLaunchExit.RunUnknown
            : result.Exit;
        var (kind, title, detail) = exit switch
        {
            StarterLaunchExit.Started => (OperationResult.Succeeded,
                Format(strings, "StarterLaunchOutcomeStartedTitle", result.ContainerName ?? ""), ""),
            StarterLaunchExit.ExitedQuickly => (OperationResult.NeedsAttention,
                strings.GetString("StarterLaunchOutcomeExitedTitle"),
                Format(strings, "StarterLaunchOutcomeExitedMessage", run?.Detail ?? "")),
            StarterLaunchExit.RunUnknown => (OperationResult.Unknown,
                strings.GetString("StarterLaunchOutcomeUnknownTitle"), run?.Detail ?? ""),
            _ => (OperationResult.Failed,
                strings.GetString("StarterLaunchOutcomeNotStartedTitle"),
                run is null ? result.Problem ?? "" : Format(strings, "StarterLaunchOutcomeReason", run.Title, run.Detail))
        };

        // The list that matters is the one after the run, when the run changed anything. Otherwise it is the one after the pull.
        var refresh = run is { MayHaveChanged: true }
            ? ContainerRunOutcomePresenter.Refresh(result.Run!.PostRun)
            : result.PullRefresh;
        return new(new(kind, title, detail), refresh);
    }

    private static string Format(IUiStrings strings, string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), arguments);
}
