using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The words of the Storage card, decided without WinUI so that tests can hold them. Sizes use the one shared format of
/// retained sandbox data, and every size is read out together with its unit.
/// </summary>
public static class StorageInsightsText
{
    public static string Title(IUiStrings strings, StorageItem item) => item.Kind == StorageItemKind.Session
        ? strings.GetString("StorageSessionTitle")
        : Format(strings, "StorageSandboxTitle", AgentSandboxItemViewModel.ShortId(item.SandboxId ?? Guid.Empty));

    /// <summary>The size, or the plain statement that there is none. A folder that can't be read is never shown as 0.</summary>
    public static string Size(IUiStrings strings, StorageItem item) => item.HasSize
        ? RetainedSandboxStorageText.FormatSize(strings, item.AllocatedBytes!.Value)
        : item.State == StorageItemState.NotPresent
            ? RetainedSandboxStorageText.FormatSize(strings, 0)
            : strings.GetString("StorageSizeUnknown");

    /// <summary>What a screen reader says for the size: the item, the number and its unit.</summary>
    public static string SizeName(IUiStrings strings, StorageItem item)
    {
        var title = Title(strings, item);
        return item.HasSize || item.State == StorageItemState.NotPresent
            ? Format(strings, "StorageSizeName", title, Size(strings, item))
            : Format(strings, "StorageSizeNameUnknown", title);
    }

    /// <summary>Why an item has no size, or what its folder holds. Empty when there is nothing to explain.</summary>
    public static string Detail(IUiStrings strings, StorageItem item) => item.State switch
    {
        StorageItemState.Measured => item.IsPartial ? strings.GetString("StoragePartial") : "",
        StorageItemState.NotPresent => strings.GetString("StorageSessionNotPresent"),
        StorageItemState.Unavailable => strings.GetString("StorageReasonUnavailable"),
        StorageItemState.InUse => strings.GetString("StorageReasonInUse"),
        StorageItemState.Unverifiable => strings.GetString(item.Issue switch
        {
            RetainedSandboxStorageIssue.Link => "StorageReasonLink",
            RetainedSandboxStorageIssue.Permissions => "StorageReasonPermissions",
            RetainedSandboxStorageIssue.UnexpectedContent => "StorageReasonUnexpectedContent",
            RetainedSandboxStorageIssue.DiskIdentity => "StorageReasonDiskIdentity",
            _ => "StorageReasonOwnershipRecord"
        }),
        _ => Format(strings, "StorageReasonUnreadable", item.ErrorCode ?? 0)
    };

    /// <summary>The last use and the largest size, when they are known.</summary>
    public static string Caption(IUiStrings strings, StorageItem item, TimeZoneInfo zone)
    {
        List<string> parts = [];
        if (item.LastUsed is { } lastUsed)
            parts.Add(Format(strings, "RetainedSandboxCaptionLastUsed",
                TimeZoneInfo.ConvertTime(lastUsed, zone).ToString("g", CultureInfo.CurrentCulture)));
        if (item.MaximumBytes is { } maximum)
            parts.Add(Format(strings, "StorageCaptionMaximum", RetainedSandboxStorageText.FormatSize(strings, maximum)));
        return string.Join(strings.GetString("AgentSandboxCaptionSeparator"), parts);
    }

    /// <summary>The total of every size that was read. It says so when some items couldn't be read.</summary>
    public static string Total(IUiStrings strings, StorageSnapshot snapshot)
    {
        var size = RetainedSandboxStorageText.FormatSize(strings, snapshot.MeasuredBytes);
        var text = Format(strings, snapshot.UnmeasuredCount > 0 ? "StorageTotalAtLeast" : "StorageTotal", size);
        return snapshot.UnmeasuredCount > 0
            ? text + " " + CountText.Format(snapshot.UnmeasuredCount, "StorageNotMeasuredOne", "StorageNotMeasuredMany", strings)
            : text;
    }

    public static string Measured(IUiStrings strings, DateTimeOffset at, TimeZoneInfo zone) =>
        Format(strings, "StorageMeasured", TimeZoneInfo.ConvertTime(at, zone).ToString("g", CultureInfo.CurrentCulture));

    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}
