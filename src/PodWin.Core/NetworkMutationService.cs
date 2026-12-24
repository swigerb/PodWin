namespace PodWin.Core;

internal static class NetworkNames
{
    /// <summary>The three networks that WSLc keeps for itself. They are unmanaged, so PodWin never removes them.</summary>
    public static bool IsReserved(string name) =>
        name is "bridge" or "host" or "none";

    /// <summary>
    /// The names that Docker refuses for a new network, because it predefines them: the three above and "default", the
    /// network mode that means the default network
    /// (<see href="https://github.com/moby/moby/blob/docker-v29.0.0/daemon/network/network_mode_unix.go#L12-L15">isPreDefined</see>).
    /// Docker compares the name exactly, so "Default" is another name.
    /// </summary>
    public static bool IsPredefined(string name) =>
        IsReserved(name) || name is "default";
}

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
        if (NetworkNames.IsReserved(match.Network.Name))
            blocks.Add(new(NetworkMutationBlockCode.BuiltIn, "Built-in networks cannot be removed."));
        if (match.AttachedContainerCount is null)
            blocks.Add(new(NetworkMutationBlockCode.AttachmentUnknown,
                "Network attachment state could not be verified."));
        else if (match.AttachedContainerCount > 0)
            blocks.Add(new(NetworkMutationBlockCode.Attached,
                $"The network has {match.AttachedContainerCount} attached container(s)."));

        return new(inventory.Session, target, match.Network.Name, match.Network.Id,
            match.AttachedContainerCount, blocks);
    }

    /// <summary>
    /// Checks one network to create against the list that PodWin holds. An existing name is refused, never reused.
    /// Network names are case-sensitive in WSLc, so a name that differs only by capital letters is another network.
    /// </summary>
    public static NetworkCreatePlan PlanCreate(
        NetworkMutationInventory inventory, NetworkCreateRequest request, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(inventory.Session);
        ArgumentNullException.ThrowIfNull(inventory.Items);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);
        NetworkMutationCommandBuilder.ValidateSession(inventory.Session);
        if (inventory.Items.Any(item => item?.Network is null || string.IsNullOrWhiteSpace(item.Network.Id) ||
                string.IsNullOrWhiteSpace(item.Network.Name)))
            throw new ArgumentException("Network inventory contains an invalid identity.", nameof(inventory));

        List<ResourceCreateError> errors = [.. NetworkCreateValidator.Validate(request)];
        if (errors.All(error => error.Code is not (ResourceCreateErrorCode.NameRequired or
                ResourceCreateErrorCode.NameTooLong or ResourceCreateErrorCode.NameInvalidStart or
                ResourceCreateErrorCode.NameInvalidCharacter or ResourceCreateErrorCode.NameReserved)) &&
            inventory.Items.Any(item => string.Equals(item.Network.Name, request.Name, StringComparison.Ordinal)))
            errors.Add(new(ResourceCreateErrorCode.NameExists));

        return new(inventory.Session, request, errors, ResourceCreationCapability.Evaluate(capabilities));
    }
}

public sealed partial class NetworkMutationService(INetworkMutationPort port)
{
    /// <summary>
    /// Creates one network. The plan and the consent name the exact session and every option. Right before the command
    /// the list is read again: a changed session, or a name that exists by now, ends the operation before the command.
    /// A name that appears after that read comes back as "already exists". A result that isn't certain is unknown, and
    /// nothing runs twice.
    /// </summary>
    public async Task<ResourceCreateExecutionResult> CreateAsync(
        NetworkCreatePlan plan, NetworkCreateConsent? consent,
        RuntimeCapabilityContext capabilities, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (!plan.IsExecutable)
            throw new InvalidOperationException("The network creation plan is blocked.");
        if (consent is null || consent.Session != plan.Session || consent.Request != plan.Request)
            throw new NetworkMutationConsentRequiredException();
        if (cancellationToken.IsCancellationRequested)
            return new(ResourceCreateStatus.NotAttempted, true, "Network creation was canceled before dispatch.");

        NetworkMutationInventory fresh;
        try
        {
            fresh = await port.ReadNetworkInventoryAsync(
                plan.Session, capabilities, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ResourceCreateStatus.NotAttempted, true, "Network creation was canceled before dispatch.");
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.NotAttempted, false, "Fresh network inventory could not be verified; nothing ran.");
        }

        if (fresh.Session != plan.Session)
            return new(ResourceCreateStatus.NotAttempted, false, "The exact session changed; network creation was stopped.");

        NetworkCreatePlan current;
        try
        {
            current = NetworkMutationPlanner.PlanCreate(fresh, plan.Request, capabilities);
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.NotAttempted, false, "Fresh network inventory could not be verified; nothing ran.");
        }

        if (!current.IsExecutable)
            return current.Errors.Any(error => error.Code == ResourceCreateErrorCode.NameExists)
                ? new(ResourceCreateStatus.AlreadyExists, false, "The network name exists now; creation was stopped.")
                : new(ResourceCreateStatus.NotAttempted, false, "Fresh network inventory blocked creation.");
        if (cancellationToken.IsCancellationRequested)
            return new(ResourceCreateStatus.NotAttempted, true, "Network creation was canceled before dispatch.");

        try
        {
            var outcome = await port.CreateNetworkAsync(
                plan.Session, plan.Request, capabilities, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(ResourceCreateStatus.Unknown, true, "Network creation outcome is unknown after cancellation.");
            return outcome switch
            {
                ResourceCreatePortStatus.Succeeded =>
                    new(ResourceCreateStatus.Succeeded, false, "Network creation succeeded."),
                ResourceCreatePortStatus.AlreadyExists =>
                    new(ResourceCreateStatus.AlreadyExists, false, "WSLc reported that the network name exists."),
                ResourceCreatePortStatus.Failed =>
                    new(ResourceCreateStatus.Failed, false, "WSLc did not confirm network creation."),
                _ => new(ResourceCreateStatus.Unknown, false, "Network creation outcome is unknown.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(ResourceCreateStatus.Unknown, true, "Network creation outcome is unknown after cancellation.");
        }
        catch (Exception)
        {
            return new(ResourceCreateStatus.Unknown, false, "Network creation outcome is unknown.");
        }
    }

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
