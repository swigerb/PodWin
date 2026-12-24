namespace PodWin.Core;

public enum NetworkAttachmentAction { Connect, Disconnect }

/// <summary>A port that a container publishes: the host side as the runtime reports it, and the container side such as <c>80/tcp</c>.</summary>
public sealed record NetworkPublishedPort(string HostAddress, string HostPort, string ContainerPort);

/// <summary>
/// One container of the session, as far as Connect and Disconnect need it. It keeps no environment values, commands or
/// other inspect fields, and it lives in memory only.
/// </summary>
public sealed record NetworkContainerFact(
    string Id, string Name, string State, string NetworkMode,
    IReadOnlyList<string> Networks, IReadOnlyList<NetworkPublishedPort> PublishedPorts);

public static class NetworkAttachments
{
    /// <summary>
    /// A container is on a network when the network lists its endpoint, or when the container lists the network by name or
    /// ID. Its network mode never proves it: Docker keeps the mode that a container was made with when the container is
    /// disconnected, so a container can have the mode of a network that it has left. A created or a stopped container has
    /// no endpoint, but it does list its networks. Docker adds the entry of the network when it creates the container,
    /// clears only the addresses of the entry when the container stops, and removes the entry only for a disconnect
    /// (moby <c>daemon/container_operations.go</c>: <c>updateContainerNetworkSettings</c>, <c>releaseNetwork</c>,
    /// <c>DisconnectFromNetwork</c>). WSLc copies the entries and the mode into its inspect as they are
    /// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCContainer.cpp#L2597-L2792">WSLCContainer.cpp</see>).
    /// </summary>
    public static bool IsAttached(NetworkInspect network, NetworkContainerFact container)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(container);
        return network.Containers.ContainsKey(container.Id) ||
            container.Networks.Contains(network.Name, StringComparer.Ordinal) ||
            container.Networks.Contains(network.Id, StringComparer.Ordinal);
    }

    /// <summary>
    /// The container can join other networks only when it has a network of its own. WSLc refuses the host, none and
    /// shared modes
    /// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCContainer.cpp#L186-L189">WSLCContainer.cpp</see>).
    /// </summary>
    public static bool UsesOwnNetwork(string networkMode) =>
        networkMode is not ("host" or "none") && !networkMode.StartsWith("container:", StringComparison.Ordinal);

    /// <summary>The two networks that WSLc keeps for its own use and that no container is connected to or from.</summary>
    public static bool IsHostOrNone(string networkName) => networkName is "host" or "none";

    /// <summary>A full ID is 64 hexadecimal digits. It is never a name and never a prefix of another ID.</summary>
    public static bool IsFullId(string? id) =>
        id is { Length: 64 } && id.All(char.IsAsciiHexDigit);
}

/// <summary>
/// The alias of a container on a network, a DNS label: 1 to 63 ASCII letters, digits and hyphens, starting and ending
/// with a letter or digit. A leading hyphen would read as an option to the command line.
/// </summary>
public static class NetworkAlias
{
    public const int MaximumLength = 63;

    public static NetworkAttachmentBlockCode? Check(string? alias)
    {
        if (string.IsNullOrEmpty(alias))
            return null;
        if (alias.Length > MaximumLength)
            return NetworkAttachmentBlockCode.AliasTooLong;
        return alias.All(value => char.IsAsciiLetterOrDigit(value) || value == '-') &&
            char.IsAsciiLetterOrDigit(alias[0]) && char.IsAsciiLetterOrDigit(alias[^1])
            ? null
            : NetworkAttachmentBlockCode.AliasInvalid;
    }
}

/// <summary>Why a container can't be connected or disconnected. The codes are stable; Presentation owns the text.</summary>
public enum NetworkAttachmentBlockCode
{
    CapabilityUnavailable,
    ContainersUnknown,
    UnknownNetwork,
    BuiltInNetwork,
    UnknownContainer,
    ContainerNetworkMode,
    AlreadyConnected,
    NotConnected,
    AliasTooLong,
    AliasInvalid,
    AliasNotAllowed
}

public sealed record NetworkAttachmentBlock(NetworkAttachmentBlockCode Code);

/// <summary>One container to connect to or disconnect from one network, by the full IDs that the list showed.</summary>
public sealed record NetworkAttachmentRequest(
    NetworkAttachmentAction Action, string NetworkId, string ContainerId, string Alias = "");

public sealed class NetworkAttachmentPlan
{
    internal NetworkAttachmentPlan(
        RuntimeSession session, NetworkAttachmentRequest request, string networkName, string containerName,
        string containerState, bool isInternal, bool isLastNetwork, IReadOnlyList<NetworkPublishedPort> publishedPorts,
        IReadOnlyList<NetworkAttachmentBlock> blocks)
    {
        Session = session;
        Request = request;
        NetworkName = networkName;
        ContainerName = containerName;
        ContainerState = containerState;
        IsInternal = isInternal;
        IsLastNetwork = isLastNetwork;
        PublishedPorts = Array.AsReadOnly(publishedPorts.ToArray());
        Blocks = Array.AsReadOnly(blocks.ToArray());
    }

    public RuntimeSession Session { get; }
    public NetworkAttachmentRequest Request { get; }
    public string NetworkName { get; }
    public string ContainerName { get; }
    public string ContainerState { get; }

    /// <summary>
    /// The network is internal only: containers on it can't reach other networks. The review of a connect says what the
    /// network opens up, so the plan keeps what the list reported. The inspect of a network always reports it, and a list
    /// that lacks it, or holds anything but a boolean, is a failed read that never reaches a plan.
    /// </summary>
    public bool IsInternal { get; }

    /// <summary>Disconnect only: the network is the only one that the container is on.</summary>
    public bool IsLastNetwork { get; }

    /// <summary>Disconnect only: the ports that the container publishes, which may stop answering.</summary>
    public IReadOnlyList<NetworkPublishedPort> PublishedPorts { get; }

    public IReadOnlyList<NetworkAttachmentBlock> Blocks { get; }
    public bool IsExecutable => Blocks.Count == 0;

    /// <summary>
    /// The second check: the fresh list shows the same session, the same two IDs, the same names, the same container
    /// state and the same consequences that the person reviewed.
    /// </summary>
    public bool Matches(NetworkAttachmentPlan other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Session == other.Session && Request == other.Request &&
            string.Equals(NetworkName, other.NetworkName, StringComparison.Ordinal) &&
            string.Equals(ContainerName, other.ContainerName, StringComparison.Ordinal) &&
            string.Equals(ContainerState, other.ContainerState, StringComparison.Ordinal) &&
            IsInternal == other.IsInternal &&
            IsLastNetwork == other.IsLastNetwork && PublishedPorts.SequenceEqual(other.PublishedPorts);
    }
}

/// <summary>Consent names the exact session, the action, both full IDs and the alias.</summary>
public sealed class NetworkAttachmentConsent
{
    public NetworkAttachmentConsent(RuntimeSession session, NetworkAttachmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        NetworkMutationCommandBuilder.ValidateSession(session);
        NetworkMutationCommandBuilder.ValidateAttachment(request);
        Session = session;
        Request = request;
    }

    public RuntimeSession Session { get; }
    public NetworkAttachmentRequest Request { get; }
}

public static class NetworkAttachmentPlanner
{
    /// <summary>
    /// Checks one container and one network against the list that PodWin holds. Everything is looked up by full ID, and
    /// the plan keeps the names and the state that the review shows.
    /// </summary>
    public static NetworkAttachmentPlan Plan(
        NetworkMutationInventory inventory, NetworkAttachmentRequest request, RuntimeCapabilityContext capabilities)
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
        var containers = inventory.Containers;
        if (containers is not null && (containers.Any(container => container is null ||
                string.IsNullOrWhiteSpace(container.Id) || container.Networks is null || container.PublishedPorts is null) ||
            containers.Select(container => container.Id).Distinct(StringComparer.Ordinal).Count() != containers.Count))
            throw new ArgumentException("The container list contains an invalid identity.", nameof(inventory));
        if (inventory.Items.Select(item => item.Network.Id).Distinct(StringComparer.Ordinal).Count() != inventory.Items.Count)
            throw new ArgumentException("Network inventory contains duplicate full IDs.", nameof(inventory));

        List<NetworkAttachmentBlock> blocks = [];
        void Block(NetworkAttachmentBlockCode code) => blocks.Add(new(code));

        if (!ResourceCreationCapability.Evaluate(capabilities).IsAvailable)
            Block(NetworkAttachmentBlockCode.CapabilityUnavailable);
        if (containers is null)
            Block(NetworkAttachmentBlockCode.ContainersUnknown);

        var network = NetworkAttachments.IsFullId(request.NetworkId)
            ? inventory.Items.Select(item => item.Network)
                .SingleOrDefault(candidate => string.Equals(candidate.Id, request.NetworkId, StringComparison.Ordinal))
            : null;
        if (network is null)
            Block(NetworkAttachmentBlockCode.UnknownNetwork);
        else if (NetworkAttachments.IsHostOrNone(network.Name))
            Block(NetworkAttachmentBlockCode.BuiltInNetwork);

        var container = containers is not null && NetworkAttachments.IsFullId(request.ContainerId)
            ? containers.SingleOrDefault(candidate => string.Equals(candidate.Id, request.ContainerId, StringComparison.Ordinal))
            : null;
        if (containers is not null && container is null)
            Block(NetworkAttachmentBlockCode.UnknownContainer);

        var isLast = false;
        if (network is not null && container is not null)
        {
            if (!NetworkAttachments.UsesOwnNetwork(container.NetworkMode))
                Block(NetworkAttachmentBlockCode.ContainerNetworkMode);
            else
            {
                var attached = NetworkAttachments.IsAttached(network, container);
                if (request.Action == NetworkAttachmentAction.Connect && attached)
                    Block(NetworkAttachmentBlockCode.AlreadyConnected);
                else if (request.Action == NetworkAttachmentAction.Disconnect && !attached)
                    Block(NetworkAttachmentBlockCode.NotConnected);
                else if (request.Action == NetworkAttachmentAction.Disconnect)
                    isLast = OnlyNetworkOf(inventory, network, container);
            }
        }

        if (request.Action == NetworkAttachmentAction.Disconnect)
        {
            if (request.Alias.Length > 0)
                Block(NetworkAttachmentBlockCode.AliasNotAllowed);
        }
        else if (NetworkAlias.Check(request.Alias) is { } aliasProblem)
            Block(aliasProblem);
        // Docker keeps aliases for networks that people made. The default bridge takes none.
        else if (request.Alias.Length > 0 && network is { Name: "bridge" })
            Block(NetworkAttachmentBlockCode.AliasNotAllowed);

        return new(inventory.Session, request, network?.Name ?? "", container?.Name ?? "", container?.State ?? "",
            network?.Internal == true, isLast,
            request.Action == NetworkAttachmentAction.Disconnect ? container?.PublishedPorts ?? [] : [], blocks);
    }

    /// <summary>
    /// The container's networks are the listed ones that it is on, and every name that it lists but the list doesn't hold.
    /// A name that PodWin can't place counts as another network, so "last network" is said only when it is known. The
    /// network mode of the container plays no part, as in <see cref="NetworkAttachments.IsAttached"/>.
    /// </summary>
    private static bool OnlyNetworkOf(
        NetworkMutationInventory inventory, NetworkInspect network, NetworkContainerFact container)
    {
        var known = inventory.Items.Select(item => item.Network)
            .Where(candidate => NetworkAttachments.IsAttached(candidate, container))
            .Select(candidate => candidate.Id).ToHashSet(StringComparer.Ordinal);
        bool Placed(string name) => inventory.Items.Any(item =>
            string.Equals(item.Network.Name, name, StringComparison.Ordinal) ||
            string.Equals(item.Network.Id, name, StringComparison.Ordinal));
        return known.Count == 1 && known.Contains(network.Id) && container.Networks.All(Placed);
    }
}

public sealed partial class NetworkMutationService
{
    /// <summary>
    /// Connects one container to one network. The plan and the consent name the exact session, both IDs and the alias.
    /// Right before the command the list is read again: a changed session, network, container or state ends the
    /// operation before the command. A result that isn't certain is unknown, and nothing runs twice.
    /// </summary>
    public Task<NetworkMutationExecutionResult> ConnectAsync(
        NetworkAttachmentPlan plan, NetworkAttachmentConsent? consent,
        RuntimeCapabilityContext capabilities, CancellationToken cancellationToken) =>
        ChangeAttachmentAsync(NetworkAttachmentAction.Connect, plan, consent, capabilities, cancellationToken);

    /// <summary>The same steps as <see cref="ConnectAsync"/>, for one container that leaves one network.</summary>
    public Task<NetworkMutationExecutionResult> DisconnectAsync(
        NetworkAttachmentPlan plan, NetworkAttachmentConsent? consent,
        RuntimeCapabilityContext capabilities, CancellationToken cancellationToken) =>
        ChangeAttachmentAsync(NetworkAttachmentAction.Disconnect, plan, consent, capabilities, cancellationToken);

    private async Task<NetworkMutationExecutionResult> ChangeAttachmentAsync(
        NetworkAttachmentAction action, NetworkAttachmentPlan plan, NetworkAttachmentConsent? consent,
        RuntimeCapabilityContext capabilities, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (plan.Request.Action != action)
            throw new InvalidOperationException("The plan is for the other action.");
        if (!plan.IsExecutable)
            throw new InvalidOperationException("The network attachment plan is blocked.");
        if (consent is null || consent.Session != plan.Session || consent.Request != plan.Request)
            throw new NetworkMutationConsentRequiredException();
        if (cancellationToken.IsCancellationRequested)
            return new(NetworkMutationStatus.NotAttempted, true, "The change was canceled before dispatch.");

        NetworkMutationInventory fresh;
        try
        {
            fresh = await port.ReadNetworkInventoryAsync(
                plan.Session, capabilities, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(NetworkMutationStatus.NotAttempted, true, "The change was canceled before dispatch.");
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.NotAttempted, false, "Fresh inventory could not be verified; nothing ran.");
        }

        if (fresh.Session != plan.Session)
            return new(NetworkMutationStatus.NotAttempted, false, "The exact session changed; the change was stopped.");

        NetworkAttachmentPlan current;
        try
        {
            current = NetworkAttachmentPlanner.Plan(fresh, plan.Request, capabilities);
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.NotAttempted, false, "Fresh inventory could not be verified; nothing ran.");
        }

        if (!current.IsExecutable || !current.Matches(plan))
            return new(NetworkMutationStatus.NotAttempted, false,
                "The network or the container changed after the review; the change was stopped.");
        if (cancellationToken.IsCancellationRequested)
            return new(NetworkMutationStatus.NotAttempted, true, "The change was canceled before dispatch.");

        try
        {
            var outcome = action == NetworkAttachmentAction.Connect
                ? await port.ConnectNetworkAsync(plan.Session, plan.Request, capabilities, cancellationToken)
                    .ConfigureAwait(false)
                : await port.DisconnectNetworkAsync(plan.Session, plan.Request, capabilities, cancellationToken)
                    .ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return new(NetworkMutationStatus.Unknown, true, "The outcome is unknown after cancellation.");
            return outcome switch
            {
                NetworkMutationPortStatus.Succeeded => new(NetworkMutationStatus.Succeeded, false, "The change succeeded."),
                NetworkMutationPortStatus.Failed => new(NetworkMutationStatus.Failed, false, "WSLc did not confirm the change."),
                _ => new(NetworkMutationStatus.Unknown, false, "The outcome is unknown.")
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(NetworkMutationStatus.Unknown, true, "The outcome is unknown after cancellation.");
        }
        catch (Exception)
        {
            return new(NetworkMutationStatus.Unknown, false, "The outcome is unknown.");
        }
    }
}
