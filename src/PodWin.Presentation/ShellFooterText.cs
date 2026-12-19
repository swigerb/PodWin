using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class ShellFooterText
{
    public static string Compose(
        SessionStatusSummary status,
        Inventory? inventory,
        ContainerInventoryState state,
        IUiStrings strings,
        InventoryStaleReason? staleReason = null)
    {
        if (inventory is null)
            return string.Empty;
        var detail = SnapshotDetail(inventory, state, strings, staleReason);
        if (status.Tone == SessionStatusTone.Success && state == ContainerInventoryState.Ready)
            return detail;
        return status.Text + strings.GetString("ShellStatusSeparator") + detail;
    }

    private static string SnapshotDetail(
        Inventory inventory,
        ContainerInventoryState state,
        IUiStrings strings,
        InventoryStaleReason? staleReason) => (inventory, state) switch
    {
        ({ } snapshot, ContainerInventoryState.Stale or ContainerInventoryState.Failed)
            when staleReason == InventoryStaleReason.ImagePull =>
            string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ShellSnapshotStaleAfterPull"),
                snapshot.CapturedAt.ToLocalTime()),
        ({ } snapshot, ContainerInventoryState.Stale or ContainerInventoryState.Failed)
            when staleReason == InventoryStaleReason.ImageLoad =>
            string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ShellSnapshotStaleAfterLoad"),
                snapshot.CapturedAt.ToLocalTime()),
        ({ } snapshot, ContainerInventoryState.Stale or ContainerInventoryState.Failed) =>
            string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ShellSnapshotStale"),
                snapshot.CapturedAt.ToLocalTime()),
        ({ } snapshot, _) => string.Join(
            strings.GetString("ShellStatusSeparator"),
            CountText.Format(
                snapshot.Containers.Count,
                "ShellSnapshotContainersOne",
                "ShellSnapshotContainersMany",
                strings),
            CountText.Format(
                snapshot.Images.Count,
                "ShellSnapshotImagesOne",
                "ShellSnapshotImagesMany",
                strings),
            string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ShellSnapshotRead"),
                snapshot.CapturedAt.ToLocalTime()))
    };
}
