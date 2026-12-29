namespace PodWin.Core.Cleanup;

public enum CleanupKind
{
    Container,
    Image,
    Volume
}

/// <summary>One thing that nothing uses, as the list showed it. Its kind and its ID are what a removal names.</summary>
/// <param name="Id">The full ID of a container or an image, or the name of a volume, which has no other identity.</param>
/// <param name="Name">What the person knows it by. It may be empty for an image without a name.</param>
/// <param name="Size">The size that WSLc gave, in its own words, or null when it gave none.</param>
/// <param name="Source">The image of a container or the driver of a volume. Empty for an image.</param>
/// <param name="NameCount">
/// How many names an image has. WSLc removes an image with more than one only with force, which a cleanup never uses.
/// </param>
public sealed record CleanupItem(CleanupKind Kind, string Id, string Name, string? Size, string Source, int NameCount = 1)
{
    public bool CanRemove => NameCount <= 1;
}

/// <summary>Finds what nothing uses. A list that leaves the use of its items open throws, so that it never looks empty.</summary>
public static class CleanupCandidates
{
    /// <summary>The containers that don't run, without the ones that an agent sandbox owns.</summary>
    public static IReadOnlyList<CleanupItem> Containers(Inventory inventory, IReadOnlySet<string> protectedIds)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(protectedIds);
        if (inventory.Containers.Any(container => string.IsNullOrWhiteSpace(container.Id)) ||
            inventory.Containers.DistinctBy(container => container.Id, StringComparer.Ordinal).Count() != inventory.Containers.Count)
            throw new FormatException("WSLc returned ambiguous or invalid container identities.");
        return [.. inventory.Containers
            .Where(container => IsAtRest(container) && !protectedIds.Contains(container.Id))
            .Select(container => new CleanupItem(CleanupKind.Container, container.Id, container.Name, null, container.Image))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)];
    }

    /// <summary>The images that no container uses. A stopped container uses its image too.</summary>
    public static IReadOnlyList<CleanupItem> Images(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var usage = ImageUsage.CountContainers(inventory.Images, inventory.Containers) ?? throw new CleanupUsageUnknownException();
        return [.. inventory.Images
            .GroupBy(image => image.Id, StringComparer.Ordinal)
            .Where(group => usage[group.Key] == 0)
            .Select(group => ToItem(group.Key, [.. group]))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)];
    }

    /// <summary>The volumes that no container uses, running or not.</summary>
    public static IReadOnlyList<CleanupItem> Volumes(VolumeInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (inventory.UsageUnavailableReason is not null || inventory.Items.Any(item => item.ReferencingContainerCount is null))
            throw new CleanupUsageUnknownException();
        return [.. inventory.Items
            .Where(item => item.ReferencingContainerCount == 0)
            .Select(item => new CleanupItem(
                CleanupKind.Volume, item.Volume.Name, item.Volume.Name, KnownSize(item.Volume.Size), item.Volume.Driver))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.Ordinal)];
    }

    // A container that was made and never started doesn't run either, and it keeps its image in use.
    internal static bool IsAtRest(ContainerSummary container) =>
        string.Equals(container.State, "exited", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(container.State, "created", StringComparison.OrdinalIgnoreCase);

    internal static CleanupItem ToItem(string id, IReadOnlyList<ImageSummary> rows)
    {
        string[] names = [.. rows.Where(row => !row.IsDangling).Select(row => $"{row.Repository}:{row.Tag}")
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        return new(CleanupKind.Image, id, string.Join(", ", names), KnownSize(rows[0].Size), "", Math.Max(1, names.Length));
    }

    private static string? KnownSize(string? size) =>
        string.IsNullOrWhiteSpace(size) || string.Equals(size.Trim(), "N/A", StringComparison.OrdinalIgnoreCase) ? null : size.Trim();
}

/// <summary>The list was read, and it doesn't say whether its items are used. Nothing of it can be offered.</summary>
public sealed class CleanupUsageUnknownException()
    : InvalidOperationException("The list was read, but the use of its items is unknown.");
