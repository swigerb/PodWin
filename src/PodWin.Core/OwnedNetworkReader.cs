namespace PodWin.Core;

public interface INetworkReader
{
    /// <summary>Nonconnecting metadata only; null unless the retained owner is confirmed Running.</summary>
    RuntimeSession? Target { get; }
    Task<IReadOnlyList<NetworkInspect>> ReadAsync(
        RuntimeSession confirmedTarget, RuntimeCapabilityContext context, CancellationToken cancellationToken);
}

/// <summary>Observational reads only. Endpoint observations never establish deletion safety.</summary>
public sealed class OwnedNetworkReader(OwnedSessionService owner) : INetworkReader
{
    public RuntimeSession? Target =>
        owner.Lifecycle is { State: SessionState.Running } lifecycle ? lifecycle.Target : null;

    public async Task<IReadOnlyList<NetworkInspect>> ReadAsync(
        RuntimeSession confirmedTarget, RuntimeCapabilityContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Target is not { } target || target != confirmedTarget)
            throw new InvalidOperationException("An exact confirmed Running owner is required for network reads.");
        await using var helper = await owner.AcquireHelperLeaseAsync(confirmedTarget, cancellationToken).ConfigureAwait(false);
        var networks = await helper.ReadNetworksAsync(context, cancellationToken).ConfigureAwait(false);
        if (networks.Select(row => row.ID).Distinct(StringComparer.Ordinal).Count() != networks.Count ||
            networks.Select(row => row.Name).Distinct(StringComparer.Ordinal).Count() != networks.Count ||
            networks.Any(row => row.ID.StartsWith('-')))
            throw new FormatException("WSLc returned ambiguous network identities; no result was applied.");
        var details = await helper.InspectNetworksAsync(
            [.. networks.Select(network => network.ID)], context, cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < networks.Count; index++)
        {
            var network = networks[index];
            var detail = details[index];
            if (detail.Id != network.ID || detail.Name != network.Name ||
                detail.Driver != network.Driver || detail.Scope != network.Scope)
                throw new FormatException("The network changed during inspection; no result was applied.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        return details;
    }
}
