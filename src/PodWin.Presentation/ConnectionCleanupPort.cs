using PodWin.Core;
using PodWin.Core.Cleanup;

namespace PodWin.Presentation;

/// <summary>
/// The cleanup of the connected session. Every call goes through the same checks as the actions of the pages, and no removal has
/// force or takes the volumes of a container with it.
/// </summary>
public sealed class ConnectionCleanupPort(
    ConnectionService connection, RuntimeSession session, RuntimeCapabilityContext containers, RuntimeCapabilityContext resources)
    : ICleanupPort
{
    public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken) =>
        connection.RefreshAsync(session, cancellationToken);

    public Task<VolumeInventory> ReadVolumesAsync(CancellationToken cancellationToken) =>
        connection.ReadVolumeInventoryAsync(session, resources, cancellationToken);

    public Task<ContainerLifecycleItemStatus> RemoveContainerAsync(string exactId, CancellationToken cancellationToken) =>
        connection.MutateContainerAsync(
            session, ContainerMutationAction.Delete, exactId, new(Force: false, RemoveVolumes: false), containers, cancellationToken);

    public Task<ImageMutationExecutionResult> RemoveImageAsync(ImageMutationPlan plan, CancellationToken cancellationToken) =>
        connection.RemoveImagesAsync(session, plan, resources, cancellationToken);

    public Task<VolumeMutationExecutionResult> RemoveVolumeAsync(
        VolumeInventory inventory, string exactName, CancellationToken cancellationToken) =>
        connection.RemoveVolumeAsync(
            VolumeMutationPlanner.CreateRemovePlan(inventory, [exactName], resources),
            new VolumeMutationConsent(session, [exactName]), resources, cancellationToken);
}
