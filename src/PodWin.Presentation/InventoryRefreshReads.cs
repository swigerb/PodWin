namespace PodWin.Presentation;

/// <summary>What several reads of the same list say together, when each read was made after the one before it.</summary>
public static class InventoryRefreshReads
{
    /// <summary>
    /// The state of the list once a later read has ended. A read that worked is the newest word, and settles it. A read that failed
    /// says nothing against one that worked, and otherwise it is what was learned. A read that was not run changes nothing.
    /// </summary>
    /// <param name="known">What the reads before this one said.</param>
    /// <param name="later">What the read that came after them said.</param>
    public static InventoryRefresh After(InventoryRefresh known, InventoryRefresh later) =>
        known == InventoryRefresh.Succeeded || later == InventoryRefresh.Succeeded ? InventoryRefresh.Succeeded
        : later == InventoryRefresh.Failed ? InventoryRefresh.Failed
        : known;
}
