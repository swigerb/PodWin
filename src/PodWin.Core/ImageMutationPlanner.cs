using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace PodWin.Core;

public static class ImageMutationPlanner
{
    public static ImageMutationPlan CreateRemovePlan(
        Inventory inventory,
        IEnumerable<string> imageIds,
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(imageIds);
        var snapshot = ValidateAndFingerprint(inventory);
        var requestedIds = imageIds.ToArray();
        if (requestedIds.Length == 0)
            throw new ArgumentException("Select at least one image.", nameof(imageIds));
        if (requestedIds.Any(string.IsNullOrWhiteSpace) ||
            requestedIds.Distinct(StringComparer.Ordinal).Count() != requestedIds.Length)
            throw new ArgumentException("Image identities must be nonempty and unique.", nameof(imageIds));

        var knownImageIds = inventory.Images.Select(image => image.Id).ToHashSet(StringComparer.Ordinal);
        if (requestedIds.Any(id => !knownImageIds.Contains(id)))
            throw new ArgumentException("Every target must be an exact image identity in the inventory.", nameof(imageIds));
        var usage = ImageUsage.CountContainers(inventory.Images, inventory.Containers);
        var targets = requestedIds.Select(id => new ImageMutationTarget(
            id, usage is null ? null : usage[id])).ToArray();

        return Create(ImageMutationKind.Remove, snapshot, targets, force, null);
    }

    public static ImageMutationPlan CreatePrunePreview(Inventory inventory)
    {
        var snapshot = ValidateAndFingerprint(inventory);
        var usage = ImageUsage.CountContainers(inventory.Images, inventory.Containers)
            ?? throw new InvalidOperationException("Image usage is unknown; an exact prune preview cannot be created.");
        var targets = inventory.Images
            .GroupBy(image => image.Id, StringComparer.Ordinal)
            .Where(group => group.All(image => image.IsDangling) && usage[group.Key] == 0)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ImageMutationTarget(group.Key, usage[group.Key]))
            .ToArray();

        return Create(ImageMutationKind.Prune, snapshot, targets, false, null);
    }

    public static ImageMutationPlan CreateTagPlan(
        Inventory inventory,
        string exactImageId,
        string targetReference)
    {
        var snapshot = ValidateAndFingerprint(inventory);
        if (string.IsNullOrWhiteSpace(exactImageId) ||
            !inventory.Images.Any(image => string.Equals(image.Id, exactImageId, StringComparison.Ordinal)))
            throw new ArgumentException("Select an exact image identity from the inventory.", nameof(exactImageId));
        if (!ImageReferenceValidator.IsValid(targetReference))
            throw new ArgumentException("Enter a valid image reference.", nameof(targetReference));
        if (targetReference.Contains('@'))
            throw new ArgumentException("Tag destinations cannot contain a digest.", nameof(targetReference));
        if (targetReference.LastIndexOf(':') <= targetReference.LastIndexOf('/'))
            throw new ArgumentException("Tag destinations must include an explicit tag.", nameof(targetReference));
        if (!ImageReferenceName.ListsAsItself(targetReference))
            throw new ArgumentException("The list would show this destination as the name of another registry.", nameof(targetReference));

        // The plan carries the name the way WSLc lists it, and that one text is what the review shows, what is sent and what the
        // list shows after it. Docker reads every spelling of a name as one name, so a spelling of a name that another image
        // has is refused too.
        var name = ImageReferenceName.Listed(targetReference);
        if (ImageTagHolder.Of(inventory, exactImageId, name) is not null)
            throw new ArgumentException("The target reference already identifies a different image.", nameof(targetReference));

        return Create(ImageMutationKind.Tag, snapshot,
            [new ImageMutationTarget(exactImageId, null)], false, name);
    }

    internal static string ComputeInventoryFingerprint(Inventory inventory) =>
        ValidateAndFingerprint(inventory);

    internal static string ComputePlanFingerprint(ImageMutationPlan plan)
    {
        var builder = new StringBuilder();
        Append(builder, plan.Kind.ToString());
        Append(builder, plan.InventoryFingerprint);
        Append(builder, plan.Force ? "force" : "no-force");
        Append(builder, plan.TargetReference ?? "");
        foreach (var target in plan.Targets)
        {
            Append(builder, target.ImageId);
            Append(builder, target.ReferencingContainerCount?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?");
        }
        return Hash(builder.ToString());
    }

    private static ImageMutationPlan Create(
        ImageMutationKind kind,
        string inventoryFingerprint,
        ImageMutationTarget[] targets,
        bool force,
        string? targetReference) =>
        new(Guid.NewGuid(), kind, inventoryFingerprint, Array.AsReadOnly(targets), force, targetReference);

    private static string ValidateAndFingerprint(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(inventory.Images);
        ArgumentNullException.ThrowIfNull(inventory.Containers);

        if (inventory.Images.Any(image => image is null ||
                !ImageIdentity.IsFullDigest(image.Id) ||
                image.Repository is null ||
                image.Tag is null))
            throw new ArgumentException("Inventory contains an invalid image identity or reference.", nameof(inventory));
        if (inventory.Images.Select(image => (image.Id, image.Repository, image.Tag)).Distinct().Count() != inventory.Images.Count)
            throw new ArgumentException("Inventory contains duplicate image references.", nameof(inventory));
        if (inventory.Containers.Any(container => container is null ||
                string.IsNullOrWhiteSpace(container.Id) ||
                string.IsNullOrWhiteSpace(container.Image)))
            throw new ArgumentException("Inventory contains an invalid container identity or image reference.", nameof(inventory));
        if (inventory.Containers.Select(container => container.Id).Distinct(StringComparer.Ordinal).Count() != inventory.Containers.Count)
            throw new ArgumentException("Inventory contains duplicate container identities.", nameof(inventory));

        var builder = new StringBuilder();
        foreach (var image in inventory.Images
                     .OrderBy(image => image.Id, StringComparer.Ordinal)
                     .ThenBy(image => image.Repository, StringComparer.Ordinal)
                     .ThenBy(image => image.Tag, StringComparer.Ordinal))
        {
            Append(builder, "image");
            Append(builder, image.Id);
            Append(builder, image.Repository);
            Append(builder, image.Tag);
        }
        foreach (var container in inventory.Containers.OrderBy(container => container.Id, StringComparer.Ordinal))
        {
            Append(builder, "container");
            Append(builder, container.Id);
            Append(builder, container.Image);
        }
        return Hash(builder.ToString());
    }

    private static void Append(StringBuilder builder, string value) =>
        builder.Append(value.Length).Append(':').Append(value);

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>
/// Finds the image that already has a name. A tag points to one image, and PodWin does not move it from an image that has it:
/// the person has to choose another name, and the check and the refusal both say which image holds this one. A name is
/// compared the way the list shows it (<see cref="ImageReferenceName"/>), because Docker moves a tag whichever way its name was
/// spelled.
/// </summary>
public static class ImageTagHolder
{
    /// <returns>The image that has <paramref name="reference"/> and is not <paramref name="exactImageId"/>, or null.</returns>
    public static ImageSummary? Of(Inventory inventory, string exactImageId, string reference)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var name = ImageReferenceName.Listed(reference);
        return inventory.Images.FirstOrDefault(image =>
            !string.Equals(image.Id, exactImageId, StringComparison.Ordinal) &&
            string.Equals(ImageReferenceName.Listed(image), name, StringComparison.Ordinal));
    }

    /// <summary>
    /// What else the image is called, so that a person can tell which image holds the name: its first other reference in
    /// order, or null when the name is the only one that it has.
    /// </summary>
    public static string? OtherNameOf(Inventory inventory, ImageSummary holder, string reference)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(holder);
        var name = ImageReferenceName.Listed(reference);
        return inventory.Images
            .Where(image => string.Equals(image.Id, holder.Id, StringComparison.Ordinal))
            .Select(image => ImageReferenceName.Listed(image))
            .OfType<string>()
            .Where(other => !string.Equals(other, name, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }
}

internal static class ImageIdentity
{
    private static readonly SearchValues<char> hexCharacters = SearchValues.Create("0123456789abcdef");

    public static bool IsFullDigest(string? value) =>
        value is { Length: 71 } &&
        value.StartsWith("sha256:", StringComparison.Ordinal) &&
        value.AsSpan(7).IndexOfAnyExcept(hexCharacters) < 0;
}
