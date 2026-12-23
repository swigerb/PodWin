namespace PodWin.Core;

/// <summary>
/// Builds one reviewed exact-session network removal argv and never includes force.
/// Grammar and resolution are pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0:
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/NetworkRemoveCommand.cpp#L25-L32">NetworkRemoveCommand.cpp</see>
/// accepts NetworkNameOrId targets and optional force, while
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/NetworkTasks.cpp#L155-L171">NetworkTasks.cpp</see>
/// echoes a successful target and returns exit code 1 for a not-found target.
/// Because resolution accepts exact names, full IDs, and unique ID prefixes
/// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSession.h#L330-L338">WSLCSession.h</see>),
/// this Core executor always supplies the verified full network ID rather than an ambiguous prefix.
/// The service refuses reserved or unmanaged networks and in-use networks before that dispatch
/// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslcsession/WSLCSession.cpp#L3432-L3517">WSLCSession.cpp</see>).
/// </summary>
public static class NetworkMutationCommandBuilder
{
    public static IReadOnlyList<string> BuildRemove(
        RuntimeSession session, string exactFullNetworkId, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateTarget(exactFullNetworkId);
        ValidateSession(session);
        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.NetworkRemove);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));

        return Array.AsReadOnly(
            new[] { "--session", session.Name, "network", "remove", exactFullNetworkId });
    }

    /// <summary>
    /// Builds the one reviewed create argv: <c>--session</c> first, then only the options that were chosen, then the exact
    /// name. It never includes force or prune. Option names come from microsoft/WSL 3.1.0:
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/commands/NetworkCreateCommand.cpp#L27-L40">NetworkCreateCommand.cpp</see>
    /// declares the name, <c>--driver</c>, <c>--opt</c>, <c>--label</c>, <c>--gateway</c>, <c>--internal</c>,
    /// <c>--ipv6</c>, <c>--ip-range</c> and <c>--subnet</c>. PodWin sends none of <c>--driver</c>, <c>--label</c> and
    /// <c>--ip-range</c>.
    /// </summary>
    public static IReadOnlyList<string> BuildCreate(
        RuntimeSession session, NetworkCreateRequest request, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateSession(session);
        if (NetworkCreateValidator.Validate(request).Count != 0)
            throw new ArgumentException("Select one valid network to create.", nameof(request));
        var capability = ResourceCreationCapability.Evaluate(capabilities);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));

        List<string> arguments = ["--session", session.Name, "network", "create"];
        if (request.Subnet.Length > 0)
            arguments.AddRange(["--subnet", request.Subnet]);
        if (request.Gateway.Length > 0)
            arguments.AddRange(["--gateway", request.Gateway]);
        if (request.Internal)
            arguments.Add("--internal");
        if (request.IPv6)
            arguments.Add("--ipv6");
        foreach (var option in request.Options)
            arguments.AddRange(["--opt", option]);
        arguments.Add(request.Name);
        return arguments.AsReadOnly();
    }

    /// <summary>
    /// Builds the one reviewed connect argv: <c>--session</c> first, then the alias when there is one, then the full ID of the
    /// network and of the container. The order of the two IDs is the order of the positional arguments in
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/commands/NetworkConnectCommand.cpp#L27-L37">NetworkConnectCommand.cpp</see>;
    /// <c>--network-alias</c> is declared in
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/arguments/ArgumentDefinitions.h#L105">ArgumentDefinitions.h</see>.
    /// PodWin sends none of <c>--ip</c>, <c>--link</c>, <c>--link-local-ip</c> and <c>--driver-opt</c>.
    /// </summary>
    public static IReadOnlyList<string> BuildConnect(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateSession(session);
        ValidateAttachment(request);
        if (request.Action != NetworkAttachmentAction.Connect)
            throw new ArgumentException("Select a connect request.", nameof(request));
        RequireAttachmentCapability(capabilities);

        List<string> arguments = ["--session", session.Name, "network", "connect"];
        if (request.Alias.Length > 0)
            arguments.AddRange(["--network-alias", request.Alias]);
        arguments.AddRange([request.NetworkId, request.ContainerId]);
        return arguments.AsReadOnly();
    }

    /// <summary>
    /// Builds the one reviewed disconnect argv with both full IDs
    /// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/commands/NetworkDisconnectCommand.cpp#L27-L32">NetworkDisconnectCommand.cpp</see>).
    /// </summary>
    public static IReadOnlyList<string> BuildDisconnect(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateSession(session);
        ValidateAttachment(request);
        if (request.Action != NetworkAttachmentAction.Disconnect)
            throw new ArgumentException("Select a disconnect request.", nameof(request));
        RequireAttachmentCapability(capabilities);

        return Array.AsReadOnly(new[]
        {
            "--session", session.Name, "network", "disconnect", request.NetworkId, request.ContainerId
        });
    }

    // Both IDs must be full IDs, so that the runtime can never resolve a name or a prefix to another target.
    internal static void ValidateAttachment(NetworkAttachmentRequest request)
    {
        if (!Enum.IsDefined(request.Action) || !NetworkAttachments.IsFullId(request.NetworkId) ||
            !NetworkAttachments.IsFullId(request.ContainerId))
            throw new ArgumentException("Select one network and one container by their full IDs.", nameof(request));
        if (request.Action == NetworkAttachmentAction.Disconnect
                ? request.Alias.Length > 0
                : NetworkAlias.Check(request.Alias) is not null)
            throw new ArgumentException("Select a valid network alias.", nameof(request));
    }

    private static void RequireAttachmentCapability(RuntimeCapabilityContext capabilities)
    {
        var capability = ResourceCreationCapability.Evaluate(capabilities);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
    }

    internal static void ValidateTarget(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        if (target.StartsWith('-') || target.Any(char.IsControl))
            throw new ArgumentException("Select one exact network target.", nameof(target));
    }

    internal static void ValidateSession(RuntimeSession session)
    {
        if (session.Id < 0 || string.IsNullOrWhiteSpace(session.Name) ||
            session.Name.StartsWith('-') || session.Name.Any(char.IsControl))
            throw new ArgumentException("Select an exact existing session.", nameof(session));
    }
}
