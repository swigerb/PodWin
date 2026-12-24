using PodWin.Core;

namespace PodWin.Presentation;

internal enum HumanSandboxTrialLaunchOutcome
{
    Presented,
    NotPresented,
    BlockedByDialog
}

internal sealed class HumanSandboxTrialEntryPoint
{
    private int inProgress;

    internal async Task<bool> TryRunAsync(Func<Task> run)
    {
        if (Interlocked.Exchange(ref inProgress, 1) != 0)
            return false;
        try
        {
            await run();
            return true;
        }
        finally
        {
            Volatile.Write(ref inProgress, 0);
        }
    }
}

internal sealed class HumanSandboxTrialResultState
{
    private HumanSandboxTrialViewModel? viewModel;
    private string? reference;

    internal bool HasTrial => viewModel is not null;
    internal bool CanStop => viewModel?.CanStop == true;

    /// <summary>True when the last trial's sandbox is observed running now. Stopping and stopped sandboxes are not running.</summary>
    internal bool IsRunning => viewModel?.IsSandboxRunning == true;

    /// <summary>
    /// Asks the registry again about the last trial's sandbox. It may have stopped by itself when its lifetime ended, and the
    /// result that the page keeps was not told.
    /// </summary>
    internal Task RefreshAsync(CancellationToken token) => viewModel?.RefreshSandboxAsync(token) ?? Task.CompletedTask;

    internal void Retain(HumanSandboxTrialViewModel trial, string trialReference)
    {
        if (viewModel is not null && !ReferenceEquals(viewModel, trial))
            viewModel.DeactivateAvailability();
        viewModel = trial;
        reference = trialReference;
    }

    internal bool Contains(HumanSandboxTrialViewModel trial) =>
        ReferenceEquals(viewModel, trial);

    internal Task<bool> OpenAsync(
        Func<HumanSandboxTrialViewModel, string, Task<bool>> show)
    {
        var current = viewModel;
        var currentReference = reference;
        return current is null || currentReference is null
            ? Task.FromResult(false)
            : show(current, currentReference);
    }
}

public static class HumanSandboxTrialLaunchFlow
{
    // Refuses before any image inspection when the trial is not qualified, and before any review when the image is not built
    // for this PC.
    internal static async Task<(string? UnavailableText, HumanSandboxTrialImage? Image)> InspectIfQualifiedAsync(
        IUiStrings strings,
        IHumanSandboxTrialAvailability? availability,
        ImageSummary summary,
        Action onQualified,
        Func<CancellationToken, Task<ImageInspect>> inspect,
        CancellationToken cancellationToken)
    {
        if (HumanSandboxTrialQualification.UnavailableText(strings, availability) is { } unavailable)
            return (unavailable, null);
        onQualified();
        var image = HumanSandboxTrialImage.From(summary, await inspect(cancellationToken));
        if (HumanSandboxTrialText.ArchitectureNotice(
                strings, image, availability?.Pc?.Architecture ?? RuntimeArchitecture.Unknown) is { } notice)
            return (notice, null);
        return (null, image);
    }

    internal static bool TrySelectReference(HumanSandboxTrialImage image, out string? reference) =>
        image.TrySelectReference(out reference);

    internal static bool WasPresented(bool presenterAccepted, bool dialogOpened) =>
        presenterAccepted && dialogOpened;

    internal static string InlineStatusKey(HumanSandboxTrialLaunchOutcome outcome) => outcome switch
    {
        HumanSandboxTrialLaunchOutcome.NotPresented => "ImagesTrialResultNotPresented",
        HumanSandboxTrialLaunchOutcome.BlockedByDialog => "ImagesTrialDialogOpen",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
    };

    /// <summary>
    /// The result dialog showed the trial status, and people who listen heard it there. The status line on the page
    /// shows the same text afterwards, so it must not say it again. Any other outcome has only the line to say it.
    /// </summary>
    internal static bool DialogGaveTheStatus(HumanSandboxTrialLaunchOutcome outcome) =>
        outcome == HumanSandboxTrialLaunchOutcome.Presented;

    internal static async Task<HumanSandboxTrialLaunchOutcome> RunAndShowResultAsync(
        HumanSandboxTrialViewModel trial,
        string reference,
        HumanSandboxTrialResultState resultState,
        Func<bool> isDialogOpen,
        Func<HumanSandboxTrialViewModel, string, Task<bool>> showResult,
        CancellationToken lifetimeToken)
    {
        lifetimeToken.ThrowIfCancellationRequested();
        if (isDialogOpen())
            return HumanSandboxTrialLaunchOutcome.BlockedByDialog;

        trial.ActivateAvailability();
        try
        {
            await trial.RunCommand.ExecuteAsync(null);
            lifetimeToken.ThrowIfCancellationRequested();
            resultState.Retain(trial, reference);
        }
        finally
        {
            if (!resultState.Contains(trial))
                trial.DeactivateAvailability();
        }
        return await showResult(trial, reference)
            ? HumanSandboxTrialLaunchOutcome.Presented
            : HumanSandboxTrialLaunchOutcome.NotPresented;
    }
}
