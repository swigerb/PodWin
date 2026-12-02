namespace PodWin.Core;

public sealed partial class WslcClient
{
    public async Task<NetworkMutationInventory> ReadNetworkInventoryAsync(
        RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        var summaries = await ReadNetworksAsync(session, context, cancellationToken).ConfigureAwait(false);
        if (summaries.Select(network => network.ID).Distinct(StringComparer.Ordinal).Count() != summaries.Count ||
            summaries.Select(network => network.Name).Distinct(StringComparer.Ordinal).Count() != summaries.Count)
            throw new FormatException("WSLc returned ambiguous network identities; no result was applied.");

        List<NetworkInspect> networks = [];
        foreach (var summary in summaries)
        {
            var network = await InspectNetworkAsync(
                session, summary.ID, context, cancellationToken).ConfigureAwait(false);
            if (network.Name != summary.Name || network.Driver != summary.Driver || network.Scope != summary.Scope)
                throw new FormatException("The network changed during inspection; no result was applied.");
            networks.Add(network);
        }

        var attachments = await ReadNetworkAttachmentsAsync(
            session, cancellationToken).ConfigureAwait(false);
        var items = networks.Select(network =>
        {
            if (attachments is null)
                return new NetworkMutationInventoryItem(network, null);

            HashSet<string> attachedIds = new(network.Containers.Keys, StringComparer.Ordinal);
            foreach (var container in attachments)
            {
                if (string.Equals(container.HostConfig.NetworkMode, network.Name, StringComparison.Ordinal) ||
                    string.Equals(container.HostConfig.NetworkMode, network.Id, StringComparison.Ordinal) ||
                    container.NetworkSettings.Networks.ContainsKey(network.Name) ||
                    container.NetworkSettings.Networks.ContainsKey(network.Id))
                    attachedIds.Add(container.Id);
            }
            return new NetworkMutationInventoryItem(network, attachedIds.Count);
        });
        return new(session, items.ToArray());
    }

    private async Task<IReadOnlyList<ContainerInspect>?> ReadNetworkAttachmentsAsync(
        RuntimeSession session, CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunNetworkReadAsync(
                ["--session", session.Name, "container", "list", "--all", "--no-trunc", "--format", "json"],
                cancellationToken).ConfigureAwait(false);
            var containers = WslcJson.ParseContainers(result.StandardOutput);
            var inspections = await InspectContainersAsync(
                session, [.. containers.Select(container => container.Id)], cancellationToken).ConfigureAwait(false);
            return inspections.Any(container =>
                container.HostConfig.NetworkMode.StartsWith("container:", StringComparison.Ordinal))
                ? null
                : inspections;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
