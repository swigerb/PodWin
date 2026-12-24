namespace PodWin.Core;

public enum WslcCommandFailureKind
{
    Unknown = 0,
    SessionVirtualMachineUnavailable,
    ContainersBlockedByPolicy
}

public sealed class WslcCommandException(int exitCode, string details)
    : IOException($"WSLc exited with code {exitCode}.{Environment.NewLine}{details}")
{
    private const string sessionVirtualMachineUnavailableToken = "HCS_E_SERVICE_NOT_AVAILABLE";

    // The CLI ends a failure with "Error code: <name>" and names this code the same way in every WSLc version from
    // 3.0.3 to 3.1.0 (the WSLContainerDisabledCli test in microsoft/WSL expects it). The name is not localized.
    internal const string ContainersBlockedByPolicyToken = "WSLC_E_CONTAINER_DISABLED";
    private readonly WslcCommandFailureKind failureKind = Classify(details);
    public int ExitCode { get; } = exitCode;
    public WslcCommandFailureKind FailureKind => failureKind;

    private static WslcCommandFailureKind Classify(string? details)
    {
        if (details is null)
            return WslcCommandFailureKind.Unknown;
        if (ContainsToken(details, ContainersBlockedByPolicyToken))
            return WslcCommandFailureKind.ContainersBlockedByPolicy;
        return ContainsToken(details, sessionVirtualMachineUnavailableToken)
            ? WslcCommandFailureKind.SessionVirtualMachineUnavailable
            : WslcCommandFailureKind.Unknown;
    }

    private static bool ContainsToken(string details, string token)
    {
        var index = 0;
        while ((index = details.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            var end = index + token.Length;
            if ((index == 0 || !IsIdentifierCharacter(details[index - 1])) &&
                (end == details.Length || !IsIdentifierCharacter(details[end])))
                return true;
            index = end;
        }
        return false;
    }

    private static bool IsIdentifierCharacter(char value) =>
        value is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_';
}

public sealed partial class WslcClient(ICommandRunner runner) :
    IVolumeMutationPort, INetworkMutationPort, IContainerLifecyclePort
{
    public async Task<RuntimeEnvironment> DiscoverAsync(CancellationToken cancellationToken)
    {
        var result = await RunCheckedAsync(["info", "--format", "json"], cancellationToken).ConfigureAwait(false);
        return WslcJson.ParseEnvironment(result.StandardOutput);
    }

    public async Task<Inventory> ReadInventoryAsync(RuntimeSession session, CancellationToken cancellationToken) =>
        (await ReadInventoryAsync(session, static () => true, cancellationToken).ConfigureAwait(false))!;

    public Task<ImageMutationExecutionResult> RemoveImagesAsync(
        RuntimeSession session,
        ImageMutationPlan plan,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        var service = new ImageMutationService(
            new WslcImageMutationPort(runner, session, capabilities));
        // The UI confirm delegate has already granted this exact, non-force or force plan.
        // This short-lived Core token binds that plan at the reviewed execution boundary.
        var confirmation = plan.Force ? service.ConfirmForce(plan) : service.Confirm(plan);
        return service.ExecuteAsync(plan, confirmation, cancellationToken);
    }

    /// <summary>Returns null, without dispatching, when <paramref name="mayDispatch"/> refuses a constituent command.</summary>
    internal async Task<Inventory?> ReadInventoryAsync(
        RuntimeSession session, Func<bool> mayDispatch, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        cancellationToken.ThrowIfCancellationRequested();
        if (!mayDispatch())
            return null;
        var containers = await RunCheckedAsync(
            ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
            cancellationToken).ConfigureAwait(false);
        var parsedContainers = WslcJson.ParseContainers(containers.StandardOutput);
        cancellationToken.ThrowIfCancellationRequested();
        if (!mayDispatch())
            return null;
        var images = await RunCheckedAsync(
            ["--session", session.Name, "image", "list", "--all", "--no-trunc", "--format", "json"],
            cancellationToken).ConfigureAwait(false);
        return new Inventory(parsedContainers, WslcJson.ParseImages(images.StandardOutput), DateTimeOffset.UtcNow);
    }

    public async Task<ContainerLogs> ReadLogsAsync(RuntimeSession session, ContainerSummary container, CancellationToken cancellationToken)
    {
        var result = await RunCheckedAsync(
            ContainerLogArguments.Build(session, container.Id, new()),
            cancellationToken).ConfigureAwait(false);
        // Container stderr is application output, not proof of CLI failure.
        return new ContainerLogs(result.StandardOutput, result.StandardError);
    }

    public async Task<ImageInspect> InspectImageAsync(RuntimeSession session, string image, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(image);
        if (image.StartsWith('-'))
            throw new ArgumentException("Select a valid image target.", nameof(image));
        var result = await runner.RunAsync(
            ["--session", session.Name, "image", "inspect", "--format", "json", image],
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, "Image inspect failed; no partial result was applied.");
        return WslcJson.ParseImageInspect(result.StandardOutput);
    }

    public async Task<ContainerInspect> InspectContainerAsync(RuntimeSession session, string container, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(container);
        if (container.StartsWith('-'))
            throw new ArgumentException("Select a valid container target.", nameof(container));
        var result = await runner.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json", container],
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, "Container inspect failed; no partial result was applied.");
        return WslcJson.ParseContainerInspect(result.StandardOutput);
    }

    public async Task<string> InspectContainerJsonAsync(
        RuntimeSession session, string containerId, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(containerId);
        if (containerId.StartsWith('-') ||
            containerId.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
            throw new ArgumentException("Select a valid container ID.", nameof(containerId));

        var result = await runner.RunAsync(
            ["--session", session.Name, "container", "inspect", "--format", "json", containerId],
            cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, "Container inspect failed; no partial result was applied.");
        if (!string.Equals(WslcJson.ParseContainerInspect(result.StandardOutput).Id, containerId, StringComparison.Ordinal))
            throw new FormatException("WSLc returned a different container inspect target; no result was applied.");
        return result.StandardOutput;
    }

    public async Task<IReadOnlyList<VolumeSummary>> ReadVolumesAsync(RuntimeSession session, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        var result = await RunVolumeReadAsync(
            ["--session", session.Name, "volume", "list", "--format", "json"], cancellationToken).ConfigureAwait(false);
        return WslcJson.ParseVolumes(result.StandardOutput);
    }

    public async Task<VolumeInspect> InspectVolumeAsync(RuntimeSession session, string volume, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(volume);
        if (volume.StartsWith('-'))
            throw new ArgumentException("Select a valid volume target.", nameof(volume));
        var result = await RunVolumeReadAsync(
            ["--session", session.Name, "volume", "inspect", "--format", "json", volume], cancellationToken).ConfigureAwait(false);
        var inspected = WslcJson.ParseVolumeInspect(result.StandardOutput);
        if (!string.Equals(inspected.Name, volume, StringComparison.Ordinal))
            throw new FormatException("WSLc returned a different volume inspect target; no result was applied.");
        return inspected;
    }

    public async Task<IReadOnlyList<NetworkSummary>> ReadNetworksAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        RequireNetworkCapability(context, RuntimeOperation.NetworkInventory, cancellationToken);
        var result = await RunNetworkReadAsync(
            ["--session", session.Name, "network", "list", "--no-trunc", "--format", "json"], cancellationToken).ConfigureAwait(false);
        return WslcJson.ParseNetworks(result.StandardOutput);
    }

    public async Task<bool> RemoveVolumeAsync(
        RuntimeSession session, string exactVolumeName, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = VolumeMutationCommandBuilder.BuildRemove(session, exactVolumeName, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task<NetworkMutationPortStatus> RemoveNetworkAsync(
        RuntimeSession session, string exactFullNetworkId, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = NetworkMutationCommandBuilder.BuildRemove(session, exactFullNetworkId, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            return NetworkMutationPortStatus.Failed;
        var lines = result.StandardOutput.Split(
            ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 1 &&
            string.Equals(lines[0], exactFullNetworkId, StringComparison.Ordinal) &&
            string.IsNullOrWhiteSpace(result.StandardError)
                ? NetworkMutationPortStatus.Succeeded
                : NetworkMutationPortStatus.Unknown;
    }

    public async Task<bool> StartContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        var arguments = ContainerLifecycleCommandBuilder.BuildStart(session, exactContainerId, capabilities);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task<bool> StopContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        var arguments = ContainerLifecycleCommandBuilder.BuildStop(session, exactContainerId, capabilities);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task<bool> RestartContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        var arguments = ContainerLifecycleCommandBuilder.BuildRestart(session, exactContainerId, capabilities);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    public async Task<ContainerLifecycleItemStatus> RemoveContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        bool force, bool removeVolumes, CancellationToken cancellationToken)
    {
        var arguments = ContainerLifecycleCommandBuilder.BuildRemove(
            session, exactContainerId, capabilities, force, removeVolumes);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            return ContainerLifecycleItemStatus.Failed;
        var lines = result.StandardOutput.Split(
            ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.IsNullOrWhiteSpace(result.StandardError) &&
            lines.Length == 1 &&
            string.Equals(lines[0], exactContainerId, StringComparison.Ordinal)
                ? ContainerLifecycleItemStatus.Succeeded
                : ContainerLifecycleItemStatus.Unknown;
    }

    public async Task<NetworkInspect> InspectNetworkAsync(
        RuntimeSession session, string network, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(network);
        if (network.StartsWith('-'))
            throw new ArgumentException("Select a valid network name.", nameof(network));
        RequireNetworkCapability(context, RuntimeOperation.NetworkInspect, cancellationToken);
        var result = await RunNetworkReadAsync(
            ["--session", session.Name, "network", "inspect", "--format", "json", network], cancellationToken).ConfigureAwait(false);
        var inspected = WslcJson.ParseNetworkInspect(result.StandardOutput);
        if (!string.Equals(inspected.Id, network, StringComparison.Ordinal) &&
            !string.Equals(inspected.Name, network, StringComparison.Ordinal))
            throw new FormatException("WSLc returned a different network inspect target; no result was applied.");
        return inspected;
    }

    private static void RequireNetworkCapability(
        RuntimeCapabilityContext context, RuntimeOperation operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capability = RuntimeCapabilities.Evaluate(context, operation);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
    }

    private async Task<CommandResult> RunNetworkReadAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, "Network read failed; no partial result was applied.");
        return result;
    }

    private async Task<CommandResult> RunVolumeReadAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, "Volume read failed; no partial result was applied.");
        return result;
    }

    private async Task<CommandResult> RunCheckedAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new WslcCommandException(result.ExitCode, result.StandardError);
        return result;
    }

    private static void ValidateSession(RuntimeSession session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session.Name);
        if (session.Name.StartsWith('-') || session.Id < 0)
            throw new ArgumentException("Select a valid existing WSLc session.", nameof(session));
    }
}
