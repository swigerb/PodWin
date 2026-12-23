using PodWin.Core;

namespace PodWin.Presentation;

// Automation identifiers for the repeated image row controls. The key is derived from the image
// digest hex (the ID without "sha256:") so a row keeps its identifier across sorting, filtering
// and refreshes. Two tags of one digest, or an otherwise duplicated row, get a numeric suffix ranked
// by name, so those suffixes can shift when a tag of that digest is added or removed. Rows without
// a full digest are keyed by their snapshot position instead of by a guessed ID.
public static class ImageRowKeys
{
    public const string RowPrefix = "ImagesRow_";
    public const string ActionsPrefix = "ImagesRowActions_";
    public const string MorePrefix = "ImagesRowMore_";
    public const string DetailsPrefix = "ImageDetailsAction_";
    public const string CopyIdPrefix = "ImageCopyIdAction_";
    public const string CopyReferencePrefix = "ImageCopyReferenceAction_";
    public const string UsedByPrefix = "ImageUsedByAction_";
    public const string RemovePrefix = "ImageRemoveAction_";
    public const string TryInSandboxPrefix = "ImageTryInSandboxAction_";
    public const string RunPrefix = "ImageRunAction_";
    public const string UsagePrefix = "ImageUsage_";
    public const string UsageCellPrefix = "ImageUsageCell_";
    public const string RepositoryCellPrefix = "ImageRepositoryCell_";
    public const string TagCellPrefix = "ImageTagCell_";
    public const string IdCellPrefix = "ImageIdCell_";
    public const string CreatedCellPrefix = "ImageCreatedCell_";
    public const string SizeCellPrefix = "ImageSizeCell_";

    private const string digestPrefix = "sha256:";
    private const string unidentified = "unidentified";

    public static string Row(string key) => RowPrefix + key;
    public static string Actions(string key) => ActionsPrefix + key;
    public static string More(string key) => MorePrefix + key;
    public static string Details(string key) => DetailsPrefix + key;
    public static string CopyId(string key) => CopyIdPrefix + key;
    public static string CopyReference(string key) => CopyReferencePrefix + key;
    public static string UsedBy(string key) => UsedByPrefix + key;
    public static string Remove(string key) => RemovePrefix + key;
    public static string TryInSandbox(string key) => TryInSandboxPrefix + key;
    public static string Run(string key) => RunPrefix + key;
    public static string Usage(string key) => UsagePrefix + key;
    public static string UsageCell(string key) => UsageCellPrefix + key;
    public static string RepositoryCell(string key) => RepositoryCellPrefix + key;
    public static string TagCell(string key) => TagCellPrefix + key;
    public static string IdCell(string key) => IdCellPrefix + key;
    public static string CreatedCell(string key) => CreatedCellPrefix + key;
    public static string SizeCell(string key) => SizeCellPrefix + key;

    // Assigns one unique key per snapshot row, independent of how the rows are later sorted or filtered.
    public static string[] Assign(IReadOnlyList<ImageSummary> rows)
    {
        var keys = new string[rows.Count];
        var groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var index = 0; index < rows.Count; index++)
        {
            if (!ImageUsage.IsFullDigest(rows[index].Id))
            {
                keys[index] = unidentified + "-" + index;
                continue;
            }
            var hex = rows[index].Id[digestPrefix.Length..];
            if (!groups.TryGetValue(hex, out var members))
                groups[hex] = members = [];
            members.Add(index);
        }

        foreach (var (hex, members) in groups)
        {
            // Rank by name first so the suffix does not depend on the order the runtime listed the rows in.
            var ranked = members
                .OrderBy(index => rows[index].Repository, StringComparer.Ordinal)
                .ThenBy(index => rows[index].Tag, StringComparer.Ordinal)
                .ThenBy(index => index)
                .ToArray();
            for (var rank = 0; rank < ranked.Length; rank++)
                keys[ranked[rank]] = rank == 0 ? hex : hex + "-" + (rank + 1);
        }
        return keys;
    }

    // A row built outside the inventory snapshot has no assigned key; fall back to its own digest.
    internal static string Fallback(string? id) =>
        ImageUsage.IsFullDigest(id) ? id![digestPrefix.Length..] : unidentified;
}
