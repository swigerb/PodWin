using PodWin.Core;

namespace PodWin.Presentation;

public enum InventoryEmptyKind
{
    None,
    NotConnected,
    Loading,
    Unavailable,
    Stale,
    NoItems,
    NoMatches
}

public static class InventoryEmptyKinds
{
    // Only Ready with a zero-row snapshot means "no items"; every other state keeps the inventory unknown.
    public static InventoryEmptyKind Resolve(ContainerInventoryState state, int? snapshotCount, int visibleCount)
    {
        if (visibleCount > 0)
            return InventoryEmptyKind.None;
        return state switch
        {
            ContainerInventoryState.Unknown => InventoryEmptyKind.NotConnected,
            ContainerInventoryState.Loading => InventoryEmptyKind.Loading,
            ContainerInventoryState.Failed => InventoryEmptyKind.Unavailable,
            ContainerInventoryState.Stale => InventoryEmptyKind.Stale,
            _ => snapshotCount is > 0 ? InventoryEmptyKind.NoMatches : InventoryEmptyKind.NoItems
        };
    }

    // Segments are resource key suffixes: "{prefix}EmptyTitle{Kind}" and "{prefix}EmptySubtitle{Kind}".
    public static string TitleKey(string prefix, InventoryEmptyKind kind) => prefix + "EmptyTitle" + kind;
    public static string SubtitleKey(string prefix, InventoryEmptyKind kind, bool hasSnapshotRows) =>
        prefix + "EmptySubtitle" + kind + (kind is InventoryEmptyKind.Stale && hasSnapshotRows ? "Filtered" : "");
}
