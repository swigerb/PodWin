namespace PodWin.Core;

public static class NetworkMutationPlanner
{
    /// <summary>
    /// Resolves one target only by exact full ID or exact name. The pinned runtime also permits ID prefixes
    /// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/WslcSDK/wslcsdk.h#L810-L827">wslcsdk.h</see>),
    /// so plans retain and dispatch only the inventory's full ID. Reserved bridge, host, and none networks are
    /// unmanaged and refused by
    /// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCNetworkMetadata.h#L19-L29">WSLCNetworkMetadata.h</see>.
    /// </summary>
    public static NetworkMutationPlan CreateRemovePlan(
        NetworkMutationInventory inventory, string target, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(inventory.Session);
        ArgumentNullException.ThrowIfNull(inventory.Items);
        ArgumentNullException.ThrowIfNull(capabilities);
        NetworkMutationCommandBuilder.ValidateSession(inventory.Session);
        NetworkMutationCommandBuilder.ValidateTarget(target);

        List<NetworkMutationBlock> blocks = [];
        foreach (var operation in new[]
                 {
                     RuntimeOperation.NetworkRemove,
                     RuntimeOperation.NetworkInventory,
                     RuntimeOperation.NetworkInspect
                 })
        {
            var capability = RuntimeCapabilities.Evaluate(capabilities, operation);
            blocks.AddRange(capability.UnavailableReasons
                .Distinct(StringComparer.Ordinal)
                .Select(reason => new NetworkMutationBlock(
                    NetworkMutationBlockCode.CapabilityUnavailable, reason)));
        }

        var items = inventory.Items.ToArray();
        if (items.Any(item => item?.Network is null || string.IsNullOrWhiteSpace(item.Network.Id) ||
                string.IsNullOrWhiteSpace(item.Network.Name) || item.AttachedContainerCount < 0))
            throw new ArgumentException("Network inventory contains an invalid identity or attachment count.",
                nameof(inventory));
        if (items.Select(item => item.Network.Id).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw new ArgumentException("Network inventory contains duplicate full IDs.", nameof(inventory));

        var exactIds = items.Where(item =>
            string.Equals(item.Network.Id, target, StringComparison.Ordinal)).ToArray();
        var matches = exactIds.Length > 0 ? exactIds : items.Where(item =>
            string.Equals(item.Network.Name, target, StringComparison.Ordinal)).ToArray();
        if (matches.Length == 0)
        {
            blocks.Add(new(NetworkMutationBlockCode.UnknownTarget,
                "The target is not present in the fresh network inventory."));
            return new(inventory.Session, target, null, null, null, blocks);
        }
        if (matches.Length != 1)
        {
            blocks.Add(new(NetworkMutationBlockCode.AmbiguousTarget,
                "The target does not identify exactly one network."));
            return new(inventory.Session, target, null, null, null, blocks);
        }

        var match = matches[0];
        if (match.Network.Name is "bridge" or "host" or "none")
            blocks.Add(new(NetworkMutationBlockCode.BuiltIn, "Built-in networks cannot be removed."));
        if (!match.IsRemovable)
            blocks.Add(new(NetworkMutationBlockCode.NotRemovable,
                "The network is not marked removable by the verified reader."));
        if (match.AttachedContainerCount is null)
            blocks.Add(new(NetworkMutationBlockCode.AttachmentUnknown,
                "Network attachment state could not be verified."));
        else if (match.AttachedContainerCount > 0)
            blocks.Add(new(NetworkMutationBlockCode.Attached,
                $"The network has {match.AttachedContainerCount} attached container(s)."));

        return new(inventory.Session, target, match.Network.Name, match.Network.Id,
            match.AttachedContainerCount, blocks);
    }
}

public sealed class NetworkMutationService(INetworkMutationPort port)
{
    public async Task<NetworkMutationExecutionResult> ExecuteAsync(
        NetworkMutationPlan plan, NetworkMutationConsent? consent,
        RuntimeCapabilityContext capabilities, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (!plan.IsExecutable)
            throw new InvalidOperationException("The network removal plan is blocked.");
        if (consent is null || consent.Session != plan.Session ||
            !string.Equals(consent.Target, plan.Target, StringComparison.Ordinal))
            throw new NetworkMutationConsentRequiredException();
        if (cancellationToken.IsCancellationRequested)
            return new(NetworkMutationStatus.NotAttempted, true,
                "Network removal was canceled before dispatch.");

        NetworkMutationInventory fresh;
        try
        {
            fresh = await port.ReadNetworkInventoryAsync(
                plan.Session, capabilities, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(NetworkMutationStatus.NotAttempted, true,
                "Network removal was canceled before dispatch.");
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.Failed, false,
                "Fresh network inventory could not be verified.");
        }

        NetworkMutationPlan current;
        try
        {
            if (fresh.Session != plan.Session)
                throw new InvalidOperationException("Session changed.");
            current = NetworkMutationPlanner.CreateRemovePlan(fresh, plan.Target, capabilities);
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.Failed, false,
                "Fresh network inventory could not be verified.");
        }
        if (!current.IsExecutable || current.FullNetworkId != plan.FullNetworkId)
            return new(NetworkMutationStatus.Failed, false,
                "Fresh inventory no longer identifies the same unattached network; removal was stopped.");
        if (cancellationToken.IsCancellationRequested)
            return new(NetworkMutationStatus.NotAttempted, true,
                "Network removal was canceled before dispatch.");

        try
        {
            var outcome = await port.RemoveNetworkAsync(
                plan.Session, plan.FullNetworkId!, capabilities, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(NetworkMutationStatus.Unknown, true,
                    "Network removal outcome is unknown after cancellation.");
            return outcome switch
            {
                NetworkMutationPortStatus.Succeeded =>
                    new(NetworkMutationStatus.Succeeded, false, "Network removal succeeded."),
                NetworkMutationPortStatus.Failed =>
                    new(NetworkMutationStatus.Failed, false, "WSLc did not confirm network removal."),
                _ => new(NetworkMutationStatus.Unknown, false, "Network removal outcome is unknown.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(NetworkMutationStatus.Unknown, true,
                "Network removal outcome is unknown after cancellation.");
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.Unknown, false, "Network removal outcome is unknown.");
        }
    }
}
