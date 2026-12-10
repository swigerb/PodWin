namespace PodWin.Presentation;

public sealed class ContainersStaleRevealState
{
    private bool isSnapshotStale;

    public bool IsArmed { get; private set; }

    public void ObserveNavigation(bool snapshotStale)
    {
        isSnapshotStale = snapshotStale;
        IsArmed = snapshotStale;
    }

    public void ObserveSnapshotStale(bool snapshotStale)
    {
        if (!snapshotStale)
            IsArmed = false;
        else if (!isSnapshotStale)
            IsArmed = true;

        isSnapshotStale = snapshotStale;
    }

    public void MarkUserInteraction()
    {
        IsArmed = false;
    }

    public void MarkRevealSucceeded()
    {
        IsArmed = false;
    }

    public void ObservePolicyResult(double? targetOffset)
    {
        if (targetOffset is null)
            IsArmed = false;
    }
}
