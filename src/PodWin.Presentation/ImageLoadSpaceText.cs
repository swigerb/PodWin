using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>What the person is told about the disk space of a load, in the dialog and in the result.</summary>
internal static class ImageLoadSpaceText
{
    /// <summary>
    /// What each drive that is short needs and has, so that a person knows how much to free up and where. Without a result
    /// the text only says that there is not enough.
    /// </summary>
    public static string NotEnough(IUiStrings strings, ImageLoadDiskSpace? space)
    {
        var text = strings.GetString("ImageLoadNotEnoughSpace");
        if (space is null)
            return text;
        var drives = space.Volumes.Where(volume => !volume.IsEnough).Select(volume => Drive(strings, volume));
        return string.Join(" ", [text, .. drives]);
    }

    /// <summary>One drive: what loading needs on it and what it has free.</summary>
    public static string Drive(IUiStrings strings, VolumeRequirement volume)
    {
        var culture = CultureInfo.CurrentCulture;
        return string.Format(
            culture, strings.GetString("ImageLoadNotEnoughSpaceDrive"), volume.Root,
            BinarySizeFormatter.Format(volume.NeededBytes, culture), BinarySizeFormatter.Format(volume.FreeBytes, culture));
    }
}
