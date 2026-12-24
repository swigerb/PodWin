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
        // A container that shares another container's network makes every count unknown, but it still can be listed.
        var countsKnown = attachments is not null &&
            !attachments.Inspections.Any(container =>
                container.HostConfig.NetworkMode.StartsWith("container:", StringComparison.Ordinal));
        var facts = attachments is null ? null : ToContainerFacts(attachments);
        var items = networks.Select(network =>
        {
            if (!countsKnown || facts is null)
                return new NetworkMutationInventoryItem(network, null);

            HashSet<string> attachedIds = new(network.Containers.Keys, StringComparer.Ordinal);
            foreach (var container in facts)
            {
                if (NetworkAttachments.IsAttached(network, container))
                    attachedIds.Add(container.Id);
            }
            return new NetworkMutationInventoryItem(network, attachedIds.Count);
        });
        return new(session, items.ToArray(), facts);
    }

    private sealed record NetworkAttachmentRead(
        IReadOnlyList<ContainerSummary> Summaries, IReadOnlyList<ContainerInspect> Inspections);

    private async Task<NetworkAttachmentRead?> ReadNetworkAttachmentsAsync(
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
            return new(containers, inspections);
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

    // Only what Connect and Disconnect need leaves here: no environment values, commands or labels.
    private static NetworkContainerFact[] ToContainerFacts(NetworkAttachmentRead read)
    {
        var names = read.Summaries.GroupBy(container => container.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Name, StringComparer.Ordinal);
        return [.. read.Inspections.Select(container => new NetworkContainerFact(
            container.Id,
            names.TryGetValue(container.Id, out var name) && name.Length > 0 ? name : container.Name.TrimStart('/'),
            container.State.Status,
            container.HostConfig.NetworkMode,
            [.. container.NetworkSettings.Networks.Keys],
            [.. container.Ports.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .SelectMany(entry => (entry.Value ?? [])
                    .Where(binding => binding is { HostPort.Length: > 0 })
                    .Select(binding => new NetworkPublishedPort(binding.HostIp ?? "", binding.HostPort, entry.Key)))]))];
    }
}
