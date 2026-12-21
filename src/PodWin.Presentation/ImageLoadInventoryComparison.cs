using PodWin.Core;

namespace PodWin.Presentation;

public enum ImageTagComparisonKind { Unverified, NoChange, Changed }

public readonly record struct ImageTagComparison(ImageTagComparisonKind Kind, int Count)
{
    public static ImageTagComparison Unverified => new(ImageTagComparisonKind.Unverified, 0);
}

/// <summary>
/// Observational only: lists tags that are new or now point at a different image since the previous snapshot.
/// It never claims the load caused a change, and ambiguous or unordered snapshots stay unverified.
/// </summary>
public static class ImageLoadInventoryComparison
{
    public static ImageTagComparison Compare(Inventory? before, Inventory? after)
    {
        if (before is null || after is null || after.CapturedAt <= before.CapturedAt ||
            Tags(before) is not { } previous || Tags(after) is not { } current)
            return ImageTagComparison.Unverified;
        var changed = current.Count(tag => !previous.TryGetValue(tag.Key, out var id) || id != tag.Value);
        return changed == 0
            ? new(ImageTagComparisonKind.NoChange, 0)
            : new(ImageTagComparisonKind.Changed, changed);
    }

    // Null when a tag or image id is missing or maps to two images: that snapshot cannot be compared reliably.
    private static Dictionary<string, string>? Tags(Inventory snapshot)
    {
        Dictionary<string, string> tags = new(StringComparer.Ordinal);
        foreach (var image in snapshot.Images)
        {
            if (image.IsDangling || image.Repository is "" or "<none>" || image.Tag is "" or "<none>")
                continue;
            if (string.IsNullOrEmpty(image.Id))
                return null;
            var reference = image.Repository + ":" + image.Tag;
            if (tags.TryGetValue(reference, out var existing) && existing != image.Id)
                return null;
            tags[reference] = image.Id;
        }
        return tags;
    }
}
