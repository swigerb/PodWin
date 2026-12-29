using PodWin.Core;

namespace PodWin.Presentation;

public interface IConnectionDialogs
{
    Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken);
}

public sealed class ConnectionService(WslcClient client, IConnectionDialogs dialogs, IRuntimePrerequisites prerequisites)
{
    private RuntimeSession? connectedSession;
    private long connectionGeneration;

    /// <summary>
    /// Changes with every connect and disconnect, so a check can tell that it is still on the connection that it started on.
    /// It can be read from any thread.
    /// </summary>
    public long Generation => Volatile.Read(ref connectionGeneration);

    public void Disconnect()
    {
        connectedSession = null;
        connectionGeneration++;
    }

    public async Task<Inventory?> ConnectAsync(RuntimeSession session, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var accepted = await dialogs.ConfirmConnectionAsync(session, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!accepted)
            return null;

        Disconnect();
        await ConfirmSessionAsync(session, RuntimeOperation.Inventory, cancellationToken);
        var snapshot = await client.ReadInventoryAsync(session, cancellationToken);
        connectedSession = session;
        connectionGeneration++;
        return snapshot;
    }

    public Task<Inventory> RefreshAsync(RuntimeSession session, CancellationToken cancellationToken) =>
        RefreshAsync(session, beforeChange: false, cancellationToken);

    /// <summary>The read that a run or a copy relies on, with the full check of a change.</summary>
    public Task<Inventory> RefreshBeforeChangeAsync(RuntimeSession session, CancellationToken cancellationToken) =>
        RefreshAsync(session, beforeChange: true, cancellationToken);

    private async Task<Inventory> RefreshAsync(RuntimeSession session, bool beforeChange, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inventory, cancellationToken, currentGeneration, beforeChange);
        RequireConnection(session, currentGeneration);
        return await client.ReadInventoryAsync(session, cancellationToken);
    }

    public async Task<ContainerLogs> ReadLogsAsync(
        RuntimeSession session, ContainerSummary container, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Logs, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.ReadLogsAsync(session, container, cancellationToken);
    }

    public async Task<IContainerLogSource> CreateLogSourceAsync(
        RuntimeSession session,
        ContainerSummary container,
        Func<IContainerLogSource> createSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(createSource);
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Logs, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        cancellationToken.ThrowIfCancellationRequested();
        return createSource();
    }

    public async Task<string> ReadInspectJsonAsync(
        RuntimeSession session, ContainerSummary container, CancellationToken cancellationToken) =>
        await ReadInspectJsonAsync(session, container.Id, cancellationToken);

    public Task<string> ReadInspectJsonAsync(
        RuntimeSession session, string containerId, CancellationToken cancellationToken) =>
        ReadInspectJsonAsync(session, containerId, beforeChange: false, cancellationToken);

    /// <summary>The read that opening a shell relies on, with the full check of a change.</summary>
    public Task<string> ReadInspectJsonBeforeChangeAsync(
        RuntimeSession session, string containerId, CancellationToken cancellationToken) =>
        ReadInspectJsonAsync(session, containerId, beforeChange: true, cancellationToken);

    private async Task<string> ReadInspectJsonAsync(
        RuntimeSession session, string containerId, bool beforeChange, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inspect, cancellationToken, currentGeneration, beforeChange);
        RequireConnection(session, currentGeneration);
        return await client.InspectContainerJsonAsync(session, containerId, cancellationToken);
    }

    public async Task<ImageInspect> ReadImageInspectAsync(
        RuntimeSession session, ImageSummary image, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inspect, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        var inspect = await client.InspectImageAsync(session, image.Id, cancellationToken);
        if (!string.Equals(inspect.Id, image.Id, StringComparison.Ordinal))
            throw new FormatException("WSLc returned a different image inspect target; no result was applied.");
        return inspect;
    }

    public async Task<ImageMutationExecutionResult> RemoveImagesAsync(
        RuntimeSession session,
        ImageMutationPlan plan,
        RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(
            session, RuntimeOperation.ImageRemove, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.RemoveImagesAsync(session, plan, context, cancellationToken);
    }

    public async Task<IReadOnlyList<VolumeSummary>> ReadVolumesAsync(
        RuntimeSession session, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inventory, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.ReadVolumesAsync(session, cancellationToken);
    }

    public async Task<VolumeInspect> ReadVolumeInspectAsync(
        RuntimeSession session, VolumeSummary volume, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inspect, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.InspectVolumeAsync(session, volume.Name, cancellationToken);
    }

    public async Task<VolumeInventory> ReadVolumeInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(session, RuntimeOperation.Inspect, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.ReadVolumeInventoryAsync(session, context, cancellationToken);
    }

    public async Task<VolumeMutationExecutionResult> RemoveVolumeAsync(
        VolumeMutationPlan plan, VolumeMutationConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.VolumeRemove, cancellationToken);
        return await new VolumeMutationService(client).ExecuteAsync(
            plan, consent, context, cancellationToken);
    }

    // Creation uses the host gates and the CLI route of removal; the service adds the WSLc 3.1.0 floor.
    public async Task<ResourceCreateExecutionResult> CreateVolumeAsync(
        VolumeCreatePlan plan, VolumeCreateConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.VolumeRemove, cancellationToken);
        return await new VolumeMutationService(client).CreateAsync(
            plan, consent, context, cancellationToken);
    }

    public async Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(
            session, RuntimeOperation.NetworkInspect, cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        return await client.ReadNetworkInventoryAsync(session, context, cancellationToken);
    }

    public async Task<NetworkMutationExecutionResult> RemoveNetworkAsync(
        NetworkMutationPlan plan, NetworkMutationConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.NetworkRemove, cancellationToken);
        return await new NetworkMutationService(client).ExecuteAsync(
            plan, consent, context, cancellationToken);
    }

    // Like volumes, a network is created with the host gates and the CLI route of removal.
    public async Task<ResourceCreateExecutionResult> CreateNetworkAsync(
        NetworkCreatePlan plan, NetworkCreateConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.NetworkRemove, cancellationToken);
        return await new NetworkMutationService(client).CreateAsync(
            plan, consent, context, cancellationToken);
    }

    // Connecting and disconnecting a container use the same gates and route as removing a network.
    public async Task<NetworkMutationExecutionResult> ConnectNetworkAsync(
        NetworkAttachmentPlan plan, NetworkAttachmentConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.NetworkRemove, cancellationToken);
        return await new NetworkMutationService(client).ConnectAsync(
            plan, consent, context, cancellationToken);
    }

    public async Task<NetworkMutationExecutionResult> DisconnectNetworkAsync(
        NetworkAttachmentPlan plan, NetworkAttachmentConsent consent, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        await ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.NetworkRemove, cancellationToken);
        return await new NetworkMutationService(client).DisconnectAsync(
            plan, consent, context, cancellationToken);
    }

    public async Task<ContainerLifecycleItemStatus> MutateContainerAsync(
        RuntimeSession session,
        ContainerMutationAction action,
        string exactContainerId,
        ContainerMutationOptions options,
        RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var currentGeneration = RequireConnection(session);
        await ConfirmSessionAsync(
            session, RuntimeOperation.ContainerCreateStartStopDelete,
            cancellationToken, currentGeneration);
        RequireConnection(session, currentGeneration);
        if (action == ContainerMutationAction.Delete)
            return await client.RemoveContainerAsync(
                session, exactContainerId, context, options.Force, options.RemoveVolumes,
                cancellationToken);

        var lifecycleAction = action switch
        {
            ContainerMutationAction.Start => ContainerLifecycleAction.Start,
            ContainerMutationAction.Stop => ContainerLifecycleAction.Stop,
            ContainerMutationAction.Restart => ContainerLifecycleAction.Restart,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var result = await new ContainerLifecycleExecutor(client).ExecuteAsync(
            session, lifecycleAction, [exactContainerId],
            new ContainerLifecycleConsent(session, lifecycleAction, [exactContainerId]),
            context, cancellationToken);
        return result.Items.Single().Status;
    }

    private long RequireConnection(RuntimeSession session)
    {
        if (connectedSession is null || connectedSession != session)
            throw new InvalidOperationException("Connect to the exact session before reading its inventory, logs, or inspect data.");
        return connectionGeneration;
    }

    // Until these checks pass no command has run, so a stop in them changed nothing. The exception says that, and why,
    // so that the result isn't "unknown", which is for a command whose answer was lost.
    private async Task ConfirmBeforeChangeAsync(
        RuntimeSession session, RuntimeOperation operation, CancellationToken cancellationToken)
    {
        try
        {
            var currentGeneration = RequireConnection(session);
            await ConfirmSessionAsync(session, operation, cancellationToken, currentGeneration);
            RequireConnection(session, currentGeneration);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            throw new CommandNotStartedException(ReasonOf(failure), failure);
        }
    }

    // The checks throw these two plain types themselves: RequireConnection an InvalidOperationException, and
    // ConfirmSessionAsync an IOException when the session isn't the one that was connected. A failed query has its own type.
    private static CommandNotStartedReason ReasonOf(Exception failure) => failure switch
    {
        RuntimePrerequisiteException => CommandNotStartedReason.Requirements,
        _ when failure.GetType() == typeof(InvalidOperationException) => CommandNotStartedReason.Connection,
        _ when failure.GetType() == typeof(IOException) => CommandNotStartedReason.Session,
        _ => CommandNotStartedReason.Unchecked
    };

    private void RequireConnection(RuntimeSession session, long expectedGeneration)
    {
        if (connectionGeneration != expectedGeneration || connectedSession is null || connectedSession != session)
            throw new InvalidOperationException("Connect to the exact session before reading its inventory, logs, or inspect data.");
    }

    private async Task ConfirmSessionAsync(
        RuntimeSession session,
        RuntimeOperation operation,
        CancellationToken cancellationToken,
        long? expectedGeneration = null,
        bool beforeChange = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        (await (beforeChange
            ? prerequisites.CheckBeforeChangeAsync(operation, cancellationToken)
            : prerequisites.CheckAsync(operation, cancellationToken))).EnsureReady();
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedGeneration is { } generation)
            RequireConnection(session, generation);

        var current = await client.DiscoverAsync(cancellationToken);
        if (expectedGeneration is { } currentGeneration)
            RequireConnection(session, currentGeneration);
        if (!current.MeetsBaseline || !current.Sessions.Contains(session))
            throw new IOException("The runtime or session identity changed. Choose Discover and connect again.");
    }
}
