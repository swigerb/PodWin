using PodWin.Core;

namespace PodWin.Presentation;

public sealed record VolumeListItem(VolumeSummary Volume, string RowKey = "")
{
    public int? ReferencingContainerCount { get; init; }
    public bool CanDelete { get; init; }
    public string DeleteUnavailableReason { get; init; } = "";
    public string Name => Volume.Name;
    public string Driver => Volume.Driver;
    public string Scope => Volume.Scope;
    public string Mountpoint => Volume.Mountpoint;
    public string Size => Volume.Size;
    public string DetailsAccessibleName { get; init; } = "";
    public string RowAutomationId => VolumeRowKeys.Row(
        RowKey is { Length: > 0 } ? RowKey : VolumeRowKeys.Fallback(Name));
    public string DetailsAutomationId => VolumeRowKeys.Details(
        RowKey is { Length: > 0 } ? RowKey : VolumeRowKeys.Fallback(Name));
    public string DeleteAutomationId => Actions(
        RowKey is { Length: > 0 } ? RowKey : VolumeRowKeys.Fallback(Name));
    public string ActionsAutomationId => VolumeRowKeys.ActionsPrefix +
        (RowKey is { Length: > 0 } ? RowKey : VolumeRowKeys.Fallback(Name));
    public string DeleteReasonAutomationId => DeleteAutomationId + "_Reason";
    public string ActionsCellAutomationId => VolumeRowKeys.ActionsCellPrefix +
        (RowKey is { Length: > 0 } ? RowKey : VolumeRowKeys.Fallback(Name));

    internal static string Actions(string rowKey) => VolumeRowKeys.DeletePrefix + rowKey;
}
