using PodWin.Core;

namespace PodWin.Presentation;

public sealed record ImageListItem(
    ImageSummary Image,
    int? ContainerCount,
    string CreatedText,
    string Usage,
    string RowKey = "",
    string UsageHelp = "")
{
    public string Id => Image.Id;
    public string ShortId => ImageIdText.Shorten(Id);
    public string Repository => Image.Repository;
    public string Tag => Image.Tag;
    public string Size => Image.Size;
    public DateTimeOffset? CreatedAt => Image.CreatedAt;
    public bool IsDangling => Image.IsDangling;
    public bool IsUsageUnknown => ContainerCount is null;
    public string Reference => IsDangling ? "" : $"{Repository}:{Tag}";

    // Unique, stable automation identifiers for the repeated row, actions button and menu item.
    public string RowAutomationId => ImageRowKeys.Row(EffectiveKey);
    public string ActionsAutomationId => ImageRowKeys.Actions(EffectiveKey);
    public string MoreAutomationId => ImageRowKeys.More(EffectiveKey);
    public string DetailsAutomationId => ImageRowKeys.Details(EffectiveKey);
    public string CopyIdAutomationId => ImageRowKeys.CopyId(EffectiveKey);
    public string CopyReferenceAutomationId => ImageRowKeys.CopyReference(EffectiveKey);
    public string AddTagAutomationId => ImageRowKeys.Actions(EffectiveKey) + nameof(AddTagAutomationId);
    public string UsedByAutomationId => ImageRowKeys.UsedBy(EffectiveKey);
    public string RemoveAutomationId => ImageRowKeys.Remove(EffectiveKey);
    public string TryInSandboxAutomationId => ImageRowKeys.TryInSandbox(EffectiveKey);
    public string RunAutomationId => ImageRowKeys.Run(EffectiveKey);
    public string UsageAutomationId => ImageRowKeys.Usage(EffectiveKey);
    public string UsageCellAutomationId => ImageRowKeys.UsageCell(EffectiveKey);
    public string RepositoryCellAutomationId => ImageRowKeys.RepositoryCell(EffectiveKey);
    public string TagCellAutomationId => ImageRowKeys.TagCell(EffectiveKey);
    public string IdCellAutomationId => ImageRowKeys.IdCell(EffectiveKey);
    public string CreatedCellAutomationId => ImageRowKeys.CreatedCell(EffectiveKey);
    public string SizeCellAutomationId => ImageRowKeys.SizeCell(EffectiveKey);

    private string EffectiveKey => RowKey is { Length: > 0 } ? RowKey : ImageRowKeys.Fallback(Image.Id);
}
