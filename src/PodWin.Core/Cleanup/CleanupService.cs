namespace PodWin.Core.Cleanup;

/// <summary>What happened to one reviewed item.</summary>
public enum CleanupOutcome
{
    Removed,

    /// <summary>A container started or began to use the item after the review. Nothing was sent.</summary>
    InUse,

    /// <summary>The item was gone before its turn. Nothing was sent.</summary>
    AlreadyGone,

    /// <summary>The item isn't what was reviewed: the image has another name by now. Nothing was sent.</summary>
    Changed,

    /// <summary>The check right before the removal failed, so nothing was sent.</summary>
    NotChecked,

    /// <summary>WSLc refused the removal.</summary>
    Failed,

    /// <summary>The removal was sent, and nobody knows how it ended.</summary>
    Unknown,

    /// <summary>The person stopped the cleanup before the turn of this item.</summary>
    NotAttempted
}

/// <param name="Failure">Why the check failed or the outcome is unknown, when an exception says it.</param>
public sealed record CleanupResult(CleanupItem Item, CleanupOutcome Outcome, Exception? Failure = null);

/// <summary>The reads and the three removals that a cleanup uses. None of them has a way to ask for force or for a prune.</summary>
public interface ICleanupPort
{
    Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken);

    Task<VolumeInventory> ReadVolumesAsync(CancellationToken cancellationToken);

    /// <summary>Removes one container and leaves its volumes.</summary>
    Task<ContainerLifecycleItemStatus> RemoveContainerAsync(string exactId, CancellationToken cancellationToken);

    /// <summary>Removes the one image of a plan that was made from a fresh list.</summary>
    Task<ImageMutationExecutionResult> RemoveImageAsync(ImageMutationPlan plan, CancellationToken cancellationToken);

    /// <summary>Removes one volume, after another check that nothing uses it.</summary>
    Task<VolumeMutationExecutionResult> RemoveVolumeAsync(
        VolumeInventory inventory, string exactName, CancellationToken cancellationToken);
}

/// <summary>
/// Removes the exact items that a person reviewed, one after the other: containers, then images, then volumes. Right before each
/// removal the list is read again, and an item that is in use, gone or changed is skipped. One failure never stops the others, and
/// nothing is sent twice.
/// </summary>
public sealed class CleanupService(ICleanupPort port)
{
    /// <param name="reviewed">The items that the review listed. Nothing else is removed.</param>
    /// <param name="isProtected">Asks now whether an agent sandbox owns a container. If it can't tell, nothing is sent.</param>
    /// <param name="started">Called with the place of an item before its turn.</param>
    /// <param name="stop">The person asked to stop. The removal that runs ends first, so that its outcome is known.</param>
    /// <param name="cancellationToken">The app closes. This one ends a removal that runs.</param>
    public async Task<IReadOnlyList<CleanupResult>> RemoveAsync(
        IReadOnlyList<CleanupItem> reviewed, Func<string, CancellationToken, Task<bool>> isProtected, Action<int>? started,
        CancellationToken stop, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reviewed);
        ArgumentNullException.ThrowIfNull(isProtected);
        if (reviewed.Any(item => !Enum.IsDefined(item.Kind) || string.IsNullOrWhiteSpace(item.Id) || !item.CanRemove) ||
            reviewed.DistinctBy(item => (item.Kind, item.Id)).Count() != reviewed.Count)
            throw new ArgumentException("Review each exact item once.", nameof(reviewed));

        List<CleanupResult> results = [];
        foreach (var item in reviewed.OrderBy(item => item.Kind))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stop.IsCancellationRequested)
            {
                results.Add(new(item, CleanupOutcome.NotAttempted));
                continue;
            }
            started?.Invoke(results.Count);
            using var check = CancellationTokenSource.CreateLinkedTokenSource(stop, cancellationToken);
            try
            {
                results.Add(item.Kind switch
                {
                    CleanupKind.Container => await RemoveContainerAsync(item, isProtected, check.Token, cancellationToken),
                    CleanupKind.Image => await RemoveImageAsync(item, check.Token, cancellationToken),
                    _ => await RemoveVolumeAsync(item, check.Token, cancellationToken)
                });
            }
            // Only the check listens to a stop, so nothing was sent for this item. A check that a stop ends can fail in any way.
            catch (Exception) when (!cancellationToken.IsCancellationRequested && stop.IsCancellationRequested)
            {
                results.Add(new(item, CleanupOutcome.NotAttempted));
            }
        }
        return results;
    }

    private async Task<CleanupResult> RemoveContainerAsync(
        CleanupItem item, Func<string, CancellationToken, Task<bool>> isProtected, CancellationToken check, CancellationToken cancellationToken)
    {
        ContainerSummary[] rows;
        try
        {
            var inventory = await port.ReadInventoryAsync(check);
            rows = [.. inventory.Containers.Where(row => string.Equals(row.Id, item.Id, StringComparison.Ordinal))];
            if (rows.Length > 0 && await isProtected(item.Id, check))
                return new(item, CleanupOutcome.InUse);
        }
        catch (Exception failure) when (!check.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.NotChecked, failure);
        }
        check.ThrowIfCancellationRequested();
        if (rows.Length == 0)
            return new(item, CleanupOutcome.AlreadyGone);
        if (rows.Length > 1 || !CleanupCandidates.IsAtRest(rows[0]))
            return new(item, CleanupOutcome.InUse);
        try
        {
            return new(item, await port.RemoveContainerAsync(item.Id, cancellationToken) switch
            {
                ContainerLifecycleItemStatus.Succeeded => CleanupOutcome.Removed,
                ContainerLifecycleItemStatus.Failed => CleanupOutcome.Failed,
                ContainerLifecycleItemStatus.NotAttempted => CleanupOutcome.NotChecked,
                _ => CleanupOutcome.Unknown
            });
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.Unknown, failure);
        }
    }

    private async Task<CleanupResult> RemoveImageAsync(
        CleanupItem item, CancellationToken check, CancellationToken cancellationToken)
    {
        ImageMutationPlan plan;
        try
        {
            var inventory = await port.ReadInventoryAsync(check);
            ImageSummary[] rows = [.. inventory.Images.Where(row => string.Equals(row.Id, item.Id, StringComparison.Ordinal))];
            if (rows.Length == 0)
                return new(item, CleanupOutcome.AlreadyGone);
            if (ImageUsage.CountContainers(inventory.Images, inventory.Containers) is not { } usage)
                return new(item, CleanupOutcome.NotChecked);
            if (usage[item.Id] > 0)
                return new(item, CleanupOutcome.InUse);
            if (!string.Equals(CleanupCandidates.ToItem(item.Id, rows).Name, item.Name, StringComparison.Ordinal))
                return new(item, CleanupOutcome.Changed);
            plan = ImageMutationPlanner.CreateRemovePlan(inventory, [item.Id], force: false);
        }
        catch (Exception failure) when (!check.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.NotChecked, failure);
        }
        check.ThrowIfCancellationRequested();
        try
        {
            var result = (await port.RemoveImageAsync(plan, cancellationToken)).Items.Single();
            return new(item, (result.Status, result.ErrorCode) switch
            {
                (ImageMutationItemStatus.Succeeded, _) => CleanupOutcome.Removed,
                (ImageMutationItemStatus.Failed, ImageMutationErrorCodes.InUse) => CleanupOutcome.InUse,
                (ImageMutationItemStatus.Failed, ImageMutationErrorCodes.ImageNotFound) => CleanupOutcome.AlreadyGone,
                (ImageMutationItemStatus.Failed, ImageMutationErrorCodes.MultipleReferences) => CleanupOutcome.Changed,
                (ImageMutationItemStatus.Failed, _) => CleanupOutcome.Failed,
                (ImageMutationItemStatus.NotAttempted, _) => CleanupOutcome.NotChecked,
                _ => CleanupOutcome.Unknown
            }, result.Error);
        }
        catch (ImageMutationInUseException)
        {
            return new(item, CleanupOutcome.InUse);
        }
        // The service reads the list once more before it sends anything, and only a failure of that read, or a list that changed
        // meanwhile, leaves it as an exception. What happens after it sent the removal is in its result.
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.NotChecked, failure);
        }
    }

    private async Task<CleanupResult> RemoveVolumeAsync(
        CleanupItem item, CancellationToken check, CancellationToken cancellationToken)
    {
        VolumeInventory inventory;
        try
        {
            inventory = await port.ReadVolumesAsync(check);
        }
        catch (Exception failure) when (!check.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.NotChecked, failure);
        }
        check.ThrowIfCancellationRequested();
        VolumeInventoryItem[] rows =
            [.. inventory.Items.Where(row => string.Equals(row.Volume.Name, item.Id, StringComparison.Ordinal))];
        if (rows.Length == 0)
            return new(item, CleanupOutcome.AlreadyGone);
        if (inventory.UsageUnavailableReason is not null || rows is not [{ ReferencingContainerCount: { } count }])
            return new(item, CleanupOutcome.NotChecked);
        if (count > 0)
            return new(item, CleanupOutcome.InUse);
        try
        {
            var result = (await port.RemoveVolumeAsync(inventory, item.Id, cancellationToken)).Items.Single();
            return new(item, (result.Status, result.Skip) switch
            {
                (VolumeMutationItemStatus.Succeeded, _) => CleanupOutcome.Removed,
                (VolumeMutationItemStatus.Failed, VolumeMutationSkip.InUse) => CleanupOutcome.InUse,
                (VolumeMutationItemStatus.Failed, VolumeMutationSkip.Gone) => CleanupOutcome.AlreadyGone,
                (VolumeMutationItemStatus.Failed, VolumeMutationSkip.NotVerified) => CleanupOutcome.NotChecked,
                (VolumeMutationItemStatus.Failed, _) => CleanupOutcome.Failed,
                (VolumeMutationItemStatus.NotAttempted, _) => CleanupOutcome.NotChecked,
                _ => CleanupOutcome.Unknown
            });
        }
        // As for an image: an exception comes from before the removal was sent, and what comes after it is in the result.
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
        {
            return new(item, CleanupOutcome.NotChecked, failure);
        }
    }
}
