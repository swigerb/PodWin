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

    internal void Retain(HumanSandboxTrialViewModel trial, string trialReference)
    {
        viewModel = trial;
        reference = trialReference;
    }

    internal bool Contains(HumanSandboxTrialViewModel trial) =>
        ReferenceEquals(viewModel, trial);

    internal Task<bool> ShowAsync(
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
    internal static bool TrySelectReference(HumanSandboxTrialImage image, out string? reference) =>
        image.TrySelectReference(out reference);

    internal static async Task<bool> RunAndShowResultAsync(
        Func<Task> run,
        Func<bool> isDialogOpen,
        Func<Task> showResult,
        CancellationToken lifetimeToken)
    {
        lifetimeToken.ThrowIfCancellationRequested();
        if (isDialogOpen())
            return false;

        await run();
        lifetimeToken.ThrowIfCancellationRequested();

        await showResult();
        return true;
    }

    internal static bool WasPresented(bool presenterAccepted, bool dialogOpened) =>
        presenterAccepted && dialogOpened;

    internal static string InlineStatusKey(HumanSandboxTrialLaunchOutcome outcome) => outcome switch
    {
        HumanSandboxTrialLaunchOutcome.NotPresented => "ImagesTrialResultNotPresented",
        HumanSandboxTrialLaunchOutcome.BlockedByDialog => "ImagesTrialDialogOpen",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
    };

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

        await trial.RunCommand.ExecuteAsync(null);
        lifetimeToken.ThrowIfCancellationRequested();

        resultState.Retain(trial, reference);
        return await showResult(trial, reference)
            ? HumanSandboxTrialLaunchOutcome.Presented
            : HumanSandboxTrialLaunchOutcome.NotPresented;
    }
}
