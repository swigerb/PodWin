namespace PodWin.Core;

public sealed class ImageMutationService(IImageMutationPort port, TimeProvider? timeProvider = null)
{
    private const int confirmationCapacity = 128;
    private static readonly TimeSpan confirmationLifetime = TimeSpan.FromMinutes(10);
    private readonly Lock confirmationGate = new();
    private readonly Dictionary<Guid, ConfirmationScope> confirmations = [];
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    public ImageMutationConfirmationToken Confirm(ImageMutationPlan plan)
    {
        ValidatePlan(plan);
        if (plan.Force)
            throw new InvalidOperationException("Force plans require a separate force confirmation.");
        return IssueToken(plan, forceConfirmed: false);
    }

    public ImageMutationConfirmationToken ConfirmForce(ImageMutationPlan plan)
    {
        ValidatePlan(plan);
        if (!plan.Force)
            throw new InvalidOperationException("This plan does not request force.");
        return IssueToken(plan, forceConfirmed: true);
    }

    public async Task<ImageMutationExecutionResult> ExecuteAsync(
        ImageMutationPlan plan,
        ImageMutationConfirmationToken? confirmation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(port);
        ValidatePlan(plan);
        ConsumeToken(plan, confirmation);

        var freshInventory = await ReadAndValidateInventoryAsync(plan, cancellationToken).ConfigureAwait(false);
        if (plan.Kind == ImageMutationKind.Tag &&
            IsMappedTo(plan.TargetReference!, plan.Targets[0].ImageId, freshInventory))
            return new(
                [new(plan.Targets[0].ImageId, ImageMutationItemStatus.Succeeded, nameof(AlreadyTaggedOutcome.AlreadyTagged))],
                wasCanceled: false);

        var usage = ImageUsage.CountContainers(freshInventory.Images, freshInventory.Containers);
        if (plan.Kind == ImageMutationKind.Remove && !plan.Force &&
            (usage is null || plan.Targets.Any(target => usage[target.ImageId] > 0)))
            throw new ImageMutationInUseException();

        List<ImageMutationItemResult> results = [];
        var wasCanceled = false;
        for (var index = 0; index < plan.Targets.Count; index++)
        {
            var target = plan.Targets[index];
            if (cancellationToken.IsCancellationRequested)
            {
                AddNotAttempted(results, plan.Targets, index);
                wasCanceled = true;
                break;
            }

            try
            {
                if (plan.Kind == ImageMutationKind.Tag)
                    await ReadAndValidateInventoryAsync(plan, cancellationToken).ConfigureAwait(false);
                var portResult = plan.Kind == ImageMutationKind.Tag
                    ? await port.TagImageAsync(target.ImageId, plan.TargetReference!, cancellationToken).ConfigureAwait(false)
                    : await port.RemoveImageAsync(target.ImageId, plan.Force, cancellationToken).ConfigureAwait(false);
                var status = portResult.Status is ImageMutationItemStatus.Succeeded or
                    ImageMutationItemStatus.Failed or ImageMutationItemStatus.Unknown
                    ? portResult.Status
                    : ImageMutationItemStatus.Unknown;
                results.Add(new(target.ImageId, status,
                    status == portResult.Status ? portResult.ErrorCode : "InvalidPortOutcome"));
                if (plan.Kind == ImageMutationKind.Tag)
                {
                    results[^1] = await VerifyTagAsync(
                        plan, target.ImageId, freshInventory, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException error)
            {
                results.Add(new(target.ImageId, ImageMutationItemStatus.Unknown, "CanceledDuringMutation", error));
                AddNotAttempted(results, plan.Targets, index + 1);
                wasCanceled = true;
                break;
            }
            catch (ImageMutationPlanStaleException)
            {
                throw;
            }
            catch (ImageMutationInUseException)
            {
                results.Add(new(
                    target.ImageId, ImageMutationItemStatus.Failed, ImageMutationErrorCodes.InUse));
                AddNotAttempted(results, plan.Targets, index + 1);
                break;
            }
            catch (Exception error)
            {
                results.Add(new(target.ImageId, ImageMutationItemStatus.Unknown, "PortOutcomeUnknown", error));
            }
        }

        return new(Array.AsReadOnly(results.ToArray()), wasCanceled);
    }

    private async Task<Inventory> ReadAndValidateInventoryAsync(
        ImageMutationPlan plan, CancellationToken cancellationToken)
    {
        var inventory = await port.ReadInventoryAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(
                plan.InventoryFingerprint,
                ImageMutationPlanner.ComputeInventoryFingerprint(inventory),
                StringComparison.Ordinal))
            throw new ImageMutationPlanStaleException();
        return inventory;
    }

    private async Task<ImageMutationItemResult> VerifyTagAsync(
        ImageMutationPlan plan,
        string imageId,
        Inventory before,
        CancellationToken cancellationToken)
    {
        try
        {
            var after = await port.ReadInventoryAsync(cancellationToken).ConfigureAwait(false);
            var beforeReferences = ReferencesFor(imageId, before);
            var afterReferences = ReferencesFor(imageId, after);
            var mapped = IsMappedTo(plan.TargetReference!, imageId, after);
            var preserved = beforeReferences.All(afterReferences.Contains);
            return mapped && preserved
                ? new(imageId, ImageMutationItemStatus.Succeeded)
                : new(imageId, ImageMutationItemStatus.Unknown, "TagOutcomeUnverifiable");
        }
        catch (OperationCanceledException error)
        {
            return new(imageId, ImageMutationItemStatus.Unknown, "CanceledDuringTagVerification", error);
        }
        catch (Exception error)
        {
            return new(imageId, ImageMutationItemStatus.Unknown, "TagRefreshFailed", error);
        }
    }

    private static bool IsMappedTo(string reference, string imageId, Inventory inventory) =>
        inventory.Images.Any(image =>
            string.Equals(image.Id, imageId, StringComparison.Ordinal) &&
            string.Equals($"{image.Repository}:{image.Tag}", reference, StringComparison.Ordinal));

    private static HashSet<string> ReferencesFor(string imageId, Inventory inventory) =>
        inventory.Images
            .Where(image => string.Equals(image.Id, imageId, StringComparison.Ordinal))
            .Select(image => $"{image.Repository}:{image.Tag}")
            .ToHashSet(StringComparer.Ordinal);

    private ImageMutationConfirmationToken IssueToken(ImageMutationPlan plan, bool forceConfirmed)
    {
        lock (confirmationGate)
        {
            var now = clock.GetUtcNow();
            var stale = confirmations
                .Where(entry => entry.Value.PlanId == plan.Id || IsExpired(entry.Value, now))
                .Select(entry => entry.Key).ToArray();
            foreach (var id in stale)
                confirmations.Remove(id);
            if (confirmations.Count >= confirmationCapacity)
                throw new ImageMutationConfirmationRequiredException("Too many image mutation confirmations are pending. Run or abandon pending plans, wait up to ten minutes for them to expire, then confirm again.");
            var tokenId = Guid.NewGuid();
            confirmations.Add(tokenId, new(plan.Id, plan.Fingerprint, forceConfirmed, now));
            return new(tokenId);
        }
    }

    private void ConsumeToken(ImageMutationPlan plan, ImageMutationConfirmationToken? token)
    {
        lock (confirmationGate)
        {
            if (token is null ||
                !confirmations.TryGetValue(token.Id, out var scope) ||
                scope.PlanId != plan.Id ||
                !string.Equals(scope.PlanFingerprint, plan.Fingerprint, StringComparison.Ordinal) ||
                scope.ForceConfirmed != plan.Force)
                throw new ImageMutationConfirmationRequiredException("Confirm this exact image mutation plan before execution.");
            confirmations.Remove(token.Id);
            if (IsExpired(scope, clock.GetUtcNow()))
                throw new ImageMutationConfirmationRequiredException("This image mutation confirmation has expired; confirm the plan again.");
        }
    }

    private static void ValidatePlan(ImageMutationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Id == Guid.Empty ||
            !Enum.IsDefined(plan.Kind) ||
            plan.Targets is null ||
            !string.Equals(plan.Fingerprint, ImageMutationPlanner.ComputePlanFingerprint(plan), StringComparison.Ordinal))
            throw new ArgumentException("The image mutation plan is invalid or has been modified.", nameof(plan));
    }

    private static void AddNotAttempted(
        List<ImageMutationItemResult> results,
        IReadOnlyList<ImageMutationTarget> targets,
        int startIndex)
    {
        for (var index = startIndex; index < targets.Count; index++)
            results.Add(new(targets[index].ImageId, ImageMutationItemStatus.NotAttempted));
    }

    private static bool IsExpired(ConfirmationScope scope, DateTimeOffset now) =>
        now - scope.IssuedAt >= confirmationLifetime;

    private sealed record ConfirmationScope(Guid PlanId, string PlanFingerprint, bool ForceConfirmed, DateTimeOffset IssuedAt);

    private enum AlreadyTaggedOutcome
    {
        AlreadyTagged
    }
}
