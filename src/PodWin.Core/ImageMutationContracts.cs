namespace PodWin.Core;

public enum ImageMutationKind
{
    Remove,
    Prune,
    Tag
}

public enum ImageMutationItemStatus
{
    Succeeded,
    Failed,
    Unknown,
    NotAttempted
}

public enum ImageMutationOverallStatus
{
    Succeeded,
    Failed,
    PartialFailure,
    Canceled
}

public sealed record ImageMutationTarget(string ImageId, int? ReferencingContainerCount)
{
    public bool IsInUse => ReferencingContainerCount is > 0;
    public bool IsUsageUnknown => ReferencingContainerCount is null;
}

public sealed class ImageMutationPlan
{
    internal ImageMutationPlan(
        Guid id,
        ImageMutationKind kind,
        string inventoryFingerprint,
        IReadOnlyList<ImageMutationTarget> targets,
        bool force,
        string? targetReference)
    {
        Id = id;
        Kind = kind;
        InventoryFingerprint = inventoryFingerprint;
        Targets = targets;
        Force = force;
        TargetReference = targetReference;
        Fingerprint = ImageMutationPlanner.ComputePlanFingerprint(this);
    }

    public Guid Id { get; }
    public ImageMutationKind Kind { get; }
    public string InventoryFingerprint { get; }
    public IReadOnlyList<ImageMutationTarget> Targets { get; }
    public bool Force { get; }
    public string? TargetReference { get; }
    public string Fingerprint { get; }
}

public sealed class ImageMutationConfirmationToken
{
    internal ImageMutationConfirmationToken(Guid id) => Id = id;
    internal Guid Id { get; }
}

public sealed record ImageMutationPortResult(ImageMutationItemStatus Status, string? ErrorCode = null);

public static class ImageMutationErrorCodes
{
    public const string InventoryChanged = "InventoryChanged";
    public const string UnknownRuntimeOutcome = "UnknownRuntimeOutcome";
    public const string ConfirmationRequired = "ConfirmationRequired";
    public const string MultipleReferences = "ImageReferencedMultipleTimes";
    public const string InUse = "ImageInUse";
    public const string SessionNotFound = "SessionNotFound";
    public const string ImageNotFound = "ImageNotFound";
    public const string ImageRemovalConflict = "ImageRemovalConflict";
}

public sealed record ImageMutationItemResult(
    string ImageId,
    ImageMutationItemStatus Status,
    string? ErrorCode = null,
    Exception? Error = null);

public sealed class ImageMutationExecutionResult(
    IReadOnlyList<ImageMutationItemResult> items,
    bool wasCanceled)
{
    public IReadOnlyList<ImageMutationItemResult> Items { get; } = items;
    public bool WasCanceled { get; } = wasCanceled;

    public ImageMutationOverallStatus Status
    {
        get
        {
            if (WasCanceled)
                return ImageMutationOverallStatus.Canceled;
            if (Items.All(item => item.Status == ImageMutationItemStatus.Succeeded))
                return ImageMutationOverallStatus.Succeeded;
            if (!Items.Any(item => item.Status == ImageMutationItemStatus.Succeeded))
                return ImageMutationOverallStatus.Failed;
            return ImageMutationOverallStatus.PartialFailure;
        }
    }

    public bool IsSuccess => Status == ImageMutationOverallStatus.Succeeded;
}

public interface IImageMutationPort
{
    Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken);

    Task<ImageMutationPortResult> RemoveImageAsync(
        string exactImageId,
        bool force,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sends one tag. <see cref="ImageMutationItemStatus.Failed"/> means that nothing was sent, and the code says why: no read of
    /// the list follows it. Any other result, and an exception that is not a cancellation, means that the call may have gone out,
    /// so only a read of the list can say whether the tag exists.
    /// </summary>
    Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken);
}

public sealed class ImageMutationConfirmationRequiredException(string message)
    : InvalidOperationException(message);

public sealed class ImageMutationPlanStaleException()
    : InvalidOperationException("The image inventory changed after this plan was created. Preview the operation again.");

public sealed class ImageMutationInUseException()
    : InvalidOperationException("Image usage is unknown or one or more images are in use. Review usage and explicitly confirm force to continue.");
