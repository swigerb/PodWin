using System.Globalization;

namespace PodWin.Presentation;

/// <summary>
/// What a stacked row needs to know about its item. <see cref="Key"/> is the item's full identity, so an open row stays
/// open after a refresh only when the same item is still there.
/// </summary>
public sealed record InventoryRowIdentity(string Key, string MoreName, string MoreAutomationId)
{
    // Tags can share an image ID, so the reference is part of the key.
    public static string KeyOf(ImageListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return $"{item.Id}|{item.Reference}";
    }

    public static string KeyOf(NetworkListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Id;
    }

    // A volume has no ID. Its name identifies it.
    public static string KeyOf(VolumeListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Name;
    }

    public static InventoryRowIdentity For(ImageListItem item, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(KeyOf(item),
            Name(strings, item.IsDangling ? item.ShortId : item.Reference), item.MoreAutomationId);
    }

    public static InventoryRowIdentity For(NetworkListItem item, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(KeyOf(item), Name(strings, item.Name), item.MoreAutomationId);
    }

    public static InventoryRowIdentity For(VolumeListItem item, IUiStrings strings)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(KeyOf(item), Name(strings, item.Name), item.MoreAutomationId);
    }

    private static string Name(IUiStrings strings, string item)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("InventoryRowMore"), item);
    }
}
