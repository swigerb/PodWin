using System.Globalization;
using PodWin.Core.Archives;

namespace PodWin.Presentation;

/// <summary>
/// The sentence for each reason that PodWin does not load an archive, from the fixed texts of the resources. A reason has its own
/// text in every language, and the numbers in it come from the limit that was reached: its detail is a digit string or a short
/// token that the check made. The one text that comes from the archive is the list of platforms that an OCI index names when
/// none of them is this PC (<see cref="ImageArchiveRefusal.NoPlatformForThisPc"/>): each platform is a short token that the
/// check validated, such as <c>linux/arm64</c>. No member name, tag or free text of the archive is ever shown.
/// </summary>
public static class ImageArchiveRefusalText
{
    public static string For(IUiStrings strings, ImageArchiveRefusalInfo refusal)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(refusal);
        var culture = CultureInfo.CurrentCulture;
        string Plain() => strings.GetString(Key(refusal.Reason));
        string With(string argument) => string.Format(culture, strings.GetString(Key(refusal.Reason)), argument);
        var text = refusal.Reason switch
        {
            ImageArchiveRefusal.None => strings.GetString("ImageLoadUnsupportedFormat"),
            ImageArchiveRefusal.UnsupportedCompression or ImageArchiveRefusal.NoPlatformForThisPc => With(refusal.Detail ?? ""),
            ImageArchiveRefusal.ExpansionTooLarge or ImageArchiveRefusal.TooManyMembers or ImageArchiveRefusal.TooManyLayers or
                ImageArchiveRefusal.TooManyEntries or ImageArchiveRefusal.TooManyTags => With(Count(refusal.Detail, culture)),
            ImageArchiveRefusal.FileTooLarge or ImageArchiveRefusal.UnpackedTooLarge or ImageArchiveRefusal.LayerTooLarge =>
                With(Size(refusal.Detail, culture)),
            _ => Plain()
        };
        return refusal.Layer is { } layer
            ? string.Format(culture, strings.GetString("ImageLoadRefusalInLayer"), layer, text)
            : text;
    }

    /// <summary>The key of the text of a reason. Every reason has one, in every language.</summary>
    public static string Key(ImageArchiveRefusal reason) => "ImageLoadRefusal" + reason;

    private static string Count(string? detail, CultureInfo culture) =>
        long.TryParse(detail, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("N0", culture)
            : detail ?? "";

    private static string Size(string? detail, CultureInfo culture) =>
        long.TryParse(detail, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            ? BinarySizeFormatter.Format(bytes, culture)
            : detail ?? "";
}
