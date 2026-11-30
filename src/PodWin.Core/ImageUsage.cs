using System.Buffers;

namespace PodWin.Core;

public static class ImageUsage
{
    private static readonly SearchValues<char> hexCharacters = SearchValues.Create("0123456789abcdef");

    public static bool IsFullDigest(string? value) => ImageIdentity.IsFullDigest(value);

    public static int? CountContainers(ImageSummary image, IReadOnlyList<ContainerSummary>? containers)
    {
        var counts = CountContainers([image], containers);
        return counts?.TryGetValue(image.Id, out var count) == true ? count : null;
    }

    public static IReadOnlyList<ContainerSummary>? FindContainersUsing(
        ImageSummary image,
        IReadOnlyList<ImageSummary>? images,
        IReadOnlyList<ContainerSummary>? containers)
    {
        if (images is null || containers is null || !images.Any(candidate => candidate.Id == image.Id))
            return null;

        var counts = CountContainers(images, containers);
        if (counts is null)
            return null;

        var imageIds = images.Select(candidate => candidate.Id).ToHashSet(StringComparer.Ordinal);
        var tags = CreateTagLookup(images);
        var matching = new List<ContainerSummary>();
        var seenContainerIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var container in containers)
        {
            if (ResolveReference(container.Image, imageIds, tags) == image.Id &&
                seenContainerIds.Add(container.Id))
                matching.Add(container);
        }
        return matching;
    }

    public static IReadOnlyDictionary<string, int>? CountContainers(
        IReadOnlyList<ImageSummary>? images,
        IReadOnlyList<ContainerSummary>? containers)
    {
        if (images is null || containers is null)
            return null;
        if (images.Count == 0)
            return new Dictionary<string, int>(StringComparer.Ordinal);
        if (images.Any(image => !IsFullDigest(image.Id)))
            return null;

        var imageIds = images.Select(image => image.Id).ToHashSet(StringComparer.Ordinal);
        var tags = CreateTagLookup(images);
        Dictionary<string, int> counts = imageIds.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        Dictionary<string, string> containerImages = new(StringComparer.Ordinal);
        foreach (var container in containers)
        {
            if (string.IsNullOrWhiteSpace(container.Id))
                return null;

            var resolved = ResolveReference(container.Image, imageIds, tags);
            if (resolved is null)
                return null;

            if (containerImages.TryGetValue(container.Id, out var previous))
            {
                if (!string.Equals(previous, resolved, StringComparison.Ordinal))
                    return null;
                continue;
            }

            containerImages.Add(container.Id, resolved);
            counts[resolved]++;
        }

        return counts;
    }

    private static Dictionary<string, HashSet<string>> CreateTagLookup(IReadOnlyList<ImageSummary> images)
    {
        var tags = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var image in images)
        {
            if (image.Repository is "<none>" or "" || image.Tag is "<none>" or "")
                continue;

            var reference = $"{image.Repository}:{image.Tag}";
            if (!tags.TryGetValue(reference, out var ids))
                tags.Add(reference, ids = new HashSet<string>(StringComparer.Ordinal));
            ids.Add(image.Id);
        }
        return tags;
    }

    private static string? ResolveReference(
        string? reference,
        HashSet<string> imageIds,
        Dictionary<string, HashSet<string>> tags)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return null;
        if (IsFullDigest(reference) && imageIds.Contains(reference))
            return reference;
        if (tags.TryGetValue(reference, out var taggedIds))
            return taggedIds.Count == 1 ? taggedIds.Single() : null;

        var identity = reference;
        var at = reference.LastIndexOf('@');
        if (at >= 0)
            identity = reference[(at + 1)..];

        if (IsFullDigest(identity) && imageIds.Contains(identity))
            return identity;

        if (identity.StartsWith("sha256:", StringComparison.Ordinal))
            identity = identity[7..];
        if (!IsHexPrefix(identity))
            return null;

        var matches = imageIds.Where(id => id.AsSpan(7).StartsWith(identity, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool IsHexPrefix(string value) =>
        value.Length is >= 12 and <= 32 &&
        value.AsSpan().IndexOfAnyExcept(hexCharacters) < 0;
}
