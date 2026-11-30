namespace PodWin.Core;

public sealed class VolumeMutationService
{
    private static readonly TimeSpan defaultPostCancellationRecheckTimeout = TimeSpan.FromSeconds(30);
    private readonly IVolumeMutationPort port;
    private readonly TimeSpan postCancellationRecheckTimeout;

    public VolumeMutationService(IVolumeMutationPort port)
        : this(port, defaultPostCancellationRecheckTimeout)
    {
    }

    internal VolumeMutationService(IVolumeMutationPort port, TimeSpan postCancellationRecheckTimeout)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(postCancellationRecheckTimeout, TimeSpan.Zero);

        this.port = port;
        this.postCancellationRecheckTimeout = postCancellationRecheckTimeout;
    }

    /// <remarks>
    /// WSLc inventory echoes the requested session name, so a same-name session recreation cannot be distinguished.
    /// </remarks>
    public async Task<VolumeMutationExecutionResult> ExecuteAsync(
        VolumeMutationPlan plan,
        VolumeMutationConsent? consent,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(capabilities);

        if (!Enum.IsDefined(plan.Kind) ||
            plan.Kind is not (VolumeMutationKind.Remove or VolumeMutationKind.Prune) ||
            plan.BlockedReasons.Count > 0)
            throw new InvalidOperationException("The volume mutation plan is blocked or invalid.");
        var emptyPrune = plan.Kind == VolumeMutationKind.Prune && plan.Preview.Count == 0;
        if (!plan.IsExecutable && !(emptyPrune && plan.BlockedReasons.Count == 0))
            throw new InvalidOperationException("The volume mutation plan is blocked or invalid.");
        if (emptyPrune)
            return new([], WasCanceled: false);
        if (plan.Preview.Any(item => item.ReferencingContainerCount != 0))
            throw new InvalidOperationException("The volume mutation plan is blocked or invalid.");
        if (consent is null ||
            consent.Session != plan.Session ||
            !consent.VolumeNames.SequenceEqual(plan.Preview.Select(item => item.Name), StringComparer.Ordinal))
            throw new VolumeMutationConsentRequiredException();

        List<VolumeMutationItemResult> results = [];
        var wasCanceled = false;
        for (var index = 0; index < plan.Preview.Count; index++)
        {
            var target = plan.Preview[index];
            if (cancellationToken.IsCancellationRequested)
            {
                AddNotAttempted(results, plan.Preview, index);
                wasCanceled = true;
                break;
            }

            VolumeInventory freshInventory;
            try
            {
                freshInventory = await port.ReadVolumeInventoryAsync(
                    plan.Session, capabilities, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AddNotAttempted(results, plan.Preview, index);
                wasCanceled = true;
                break;
            }
            catch (Exception)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory could not be verified.");
                break;
            }

            if (freshInventory.Session != plan.Session)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "The exact session changed; volume removal was stopped.");
                break;
            }

            VolumeMutationPlan freshPlan;
            try
            {
                freshPlan = VolumeMutationPlanner.CreateRemovePlan(
                    freshInventory, [target.Name], capabilities);
            }
            catch (Exception)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory blocked removal.");
                break;
            }

            if (!freshPlan.IsExecutable)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory blocked removal.");
                break;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                AddNotAttempted(results, plan.Preview, index);
                wasCanceled = true;
                break;
            }

            bool succeeded;
            try
            {
                succeeded = await port.RemoveVolumeAsync(
                    plan.Session, target.Name, capabilities,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                var rechecked = await RecheckAfterCancellationAsync(
                    plan.Session, capabilities).ConfigureAwait(false);
                results.Add(new(target.Name, VolumeMutationItemStatus.Unknown,
                    rechecked
                        ? "Outcome unknown after cancellation; refresh inventory before continuing."
                        : "Outcome unknown after cancellation; inventory refresh failed."));
                AddNotAttempted(results, plan.Preview, index + 1);
                wasCanceled = true;
                break;
            }
            catch (Exception)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Unknown, "Volume removal outcome is unknown.");
                break;
            }

            if (succeeded)
            {
                results.Add(new(target.Name, VolumeMutationItemStatus.Succeeded,
                    "Volume removal succeeded."));
                continue;
            }

            Stop(results, plan.Preview, target.Name, index, VolumeMutationItemStatus.Failed,
                "WSLc did not confirm volume removal.");
            break;
        }

        return new(Array.AsReadOnly(results.ToArray()), wasCanceled);
    }

    private async Task<bool> RecheckAfterCancellationAsync(
        RuntimeSession session, RuntimeCapabilityContext capabilities)
    {
        using var timeout = new CancellationTokenSource(postCancellationRecheckTimeout);
        try
        {
            _ = await port.ReadVolumeInventoryAsync(session, capabilities, timeout.Token)
                .WaitAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void AddNotAttempted(
        List<VolumeMutationItemResult> results,
        IReadOnlyList<VolumeMutationPreviewItem> preview,
        int startIndex)
    {
        for (var index = startIndex; index < preview.Count; index++)
            results.Add(new(preview[index].Name, VolumeMutationItemStatus.NotAttempted,
                "Not attempted after volume removal was stopped."));
    }

    private static void Stop(
        List<VolumeMutationItemResult> results,
        IReadOnlyList<VolumeMutationPreviewItem> preview,
        string volumeName,
        int index,
        VolumeMutationItemStatus status,
        string message)
    {
        results.Add(new(volumeName, status, message));
        AddNotAttempted(results, preview, index + 1);
    }
}
