namespace PodWin.Presentation;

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
}
