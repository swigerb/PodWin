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
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory could not be verified.",
                    VolumeMutationSkip.NotVerified);
                break;
            }

            if (freshInventory.Session != plan.Session)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "The exact session changed; volume removal was stopped.",
                    VolumeMutationSkip.NotVerified);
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
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory blocked removal.",
                    WhyBlocked(freshInventory, target.Name));
                break;
            }

            if (!freshPlan.IsExecutable)
            {
                Stop(results, plan.Preview, target.Name, index,
                    VolumeMutationItemStatus.Failed, "Fresh volume inventory blocked removal.",
                    WhyBlocked(freshInventory, target.Name));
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

    /// <summary>
    /// Creates one volume. The plan and the consent name the exact session and every option. Right before the
    /// command the list is read again: a changed session, or a name that exists by now, ends the operation before
    /// the command. A name that appears after that read comes back as "already exists". A result that isn't certain
    /// is unknown, and nothing runs twice.
    /// </summary>
    public async Task<ResourceCreateExecutionResult> CreateAsync(
        VolumeCreatePlan plan,
        VolumeCreateConsent? consent,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (!plan.IsExecutable)
            throw new InvalidOperationException("The volume creation plan is blocked.");
        if (consent is null || consent.Session != plan.Session || consent.Request != plan.Request)
            throw new VolumeMutationConsentRequiredException();
        if (cancellationToken.IsCancellationRequested)
            return new(ResourceCreateStatus.NotAttempted, true, "Volume creation was canceled before dispatch.");

        VolumeInventory fresh;
        try
        {
            fresh = await port.ReadVolumeInventoryAsync(
                plan.Session, capabilities, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ResourceCreateStatus.NotAttempted, true, "Volume creation was canceled before dispatch.");
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.NotAttempted, false, "Fresh volume inventory could not be verified; nothing ran.");
        }

        if (fresh.Session != plan.Session)
            return new(ResourceCreateStatus.NotAttempted, false, "The exact session changed; volume creation was stopped.");

        VolumeCreatePlan current;
        try
        {
            current = VolumeMutationPlanner.PlanCreate(fresh, plan.Request, capabilities);
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.NotAttempted, false, "Fresh volume inventory could not be verified; nothing ran.");
        }

        if (!current.IsExecutable)
            return current.Errors.Any(error => error.Code is ResourceCreateErrorCode.NameExists or
                    ResourceCreateErrorCode.NameExistsDifferingCase)
                ? new(ResourceCreateStatus.AlreadyExists, false, "The volume name exists now; creation was stopped.")
                : new(ResourceCreateStatus.NotAttempted, false, "Fresh volume inventory blocked creation.");
        if (cancellationToken.IsCancellationRequested)
            return new(ResourceCreateStatus.NotAttempted, true, "Volume creation was canceled before dispatch.");

        try
        {
            var outcome = await port.CreateVolumeAsync(
                plan.Session, plan.Request, capabilities, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(ResourceCreateStatus.Unknown, true, "Volume creation outcome is unknown after cancellation.");
            return outcome switch
            {
                ResourceCreatePortStatus.Succeeded =>
                    new(ResourceCreateStatus.Succeeded, false, "Volume creation succeeded."),
                ResourceCreatePortStatus.AlreadyExists =>
                    new(ResourceCreateStatus.AlreadyExists, false, "WSLc reported that the volume name exists."),
                ResourceCreatePortStatus.Failed =>
                    new(ResourceCreateStatus.Failed, false, "WSLc did not confirm volume creation."),
                _ => new(ResourceCreateStatus.Unknown, false, "Volume creation outcome is unknown.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ResourceCreateStatus.Unknown, true, "Volume creation outcome is unknown after cancellation.");
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.Unknown, false, "Volume creation outcome is unknown.");
        }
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

    private static VolumeMutationSkip WhyBlocked(VolumeInventory inventory, string volumeName)
    {
        var rows = inventory.Items.Where(item => string.Equals(item.Volume.Name, volumeName, StringComparison.Ordinal)).ToArray();
        return rows.Length == 0 ? VolumeMutationSkip.Gone
            : rows.Any(row => row.ReferencingContainerCount > 0) ? VolumeMutationSkip.InUse
            : VolumeMutationSkip.NotVerified;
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
        string message,
        VolumeMutationSkip? skip = null)
    {
        results.Add(new(volumeName, status, message, skip));
        AddNotAttempted(results, preview, index + 1);
    }
}
