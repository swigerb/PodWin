using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The two decisions of step 1 of "Pull &amp; run" that decide whether anything goes on. They live here and not in the window, so
/// that tests reach them: the window can only be read as text.
/// </summary>
public static class StarterPullRules
{
    /// <summary>
    /// Whether the environment that the person chose is still the running one that the window is connected to. The consent of
    /// step 1 is for exactly that environment, so the pull, the read of the list and step 2 each ask again, and a session that
    /// stopped, was replaced or is no longer the connected one is not the one that was reviewed.
    /// </summary>
    public static bool IsChosenOwnerRunning(SessionLifecycle? lifecycle, RuntimeSession chosen, RuntimeSession? connected)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        return lifecycle is { State: SessionState.Running } owner && owner.Target == chosen && chosen == connected;
    }

    /// <summary>
    /// What step 1 leaves behind once the pull has ended. Only a pull that succeeded goes on, to the one read of the list and so
    /// to step 2. A pull that failed, was canceled, has an unknown outcome or needs attention showed its own result and leaves
    /// nothing to run: an older image of the same tag may be in the list, and it is not the image that this pull was meant to make.
    /// </summary>
    /// <param name="pull">What the pull did.</param>
    /// <param name="readList">The one read of the list. It is called only after a pull that succeeded.</param>
    public static Task<StarterPullResult> AfterPullAsync(OperationResult pull, Func<Task<StarterPullResult>> readList)
    {
        ArgumentNullException.ThrowIfNull(readList);
        return pull == OperationResult.Succeeded ? readList() : Task.FromResult(StarterPullResult.NotCompleted);
    }
}
