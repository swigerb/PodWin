namespace PodWin.Core;

public sealed partial class WslcClient
{
    internal const int InspectBatchSize = 32;

    public async Task<IReadOnlyList<ContainerInspect>> InspectContainersAsync(
        RuntimeSession session, IReadOnlyList<string> containerIds, CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ValidateInspectTargets(containerIds, "container");
        List<ContainerInspect> results = [];
        foreach (var chunk in containerIds.Chunk(InspectBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await runner.RunAsync(
                ["--session", session.Name, "container", "inspect", "--format", "json", .. chunk],
                cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new WslcCommandException(result.ExitCode, "Container inspect failed; no partial result was applied.");
            results.AddRange(WslcJson.ParseContainerInspectBatch(result.StandardOutput, chunk));
        }
        return results.AsReadOnly();
    }

    public async Task<IReadOnlyList<NetworkInspect>> InspectNetworksAsync(
        RuntimeSession session, IReadOnlyList<string> networkIds, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        ValidateSession(session);
        ValidateInspectTargets(networkIds, "network");
        RequireNetworkCapability(context, RuntimeOperation.NetworkInspect, cancellationToken);
        List<NetworkInspect> results = [];
        foreach (var chunk in networkIds.Chunk(InspectBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await RunNetworkReadAsync(
                ["--session", session.Name, "network", "inspect", "--format", "json", .. chunk],
                cancellationToken).ConfigureAwait(false);
            results.AddRange(WslcJson.ParseNetworkInspectBatch(result.StandardOutput, chunk));
        }
        return results.AsReadOnly();
    }

    private static void ValidateInspectTargets(IReadOnlyList<string> ids, string noun)
    {
        ArgumentNullException.ThrowIfNull(ids);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id) || id.StartsWith('-') || !seen.Add(id))
                throw new ArgumentException($"Select valid, distinct {noun} targets.", nameof(ids));
        }
    }
}
