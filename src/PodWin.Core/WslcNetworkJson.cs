using System.Text.Json;

namespace PodWin.Core;

public static partial class WslcJson
{
    public static IReadOnlyList<NetworkSummary> ParseNetworks(string output)
    {
        const string failure = "WSLc returned an invalid network list contract; no partial result was applied.";
        try
        {
            return ReadLines(output, row =>
            {
                var network = row.Deserialize<NetworkSummary>(inspectOptions)!;
                if (!ValidNetworkIdentity(network.ID, network.Name, network.Driver, network.Scope) ||
                    !WireBoolean(network.IPv4) || !WireBoolean(network.IPv6) || !WireBoolean(network.Internal))
                    throw new FormatException(failure);
                return network;
            });
        }
        catch (JsonException)
        {
            throw new FormatException(failure);
        }
    }

    public static NetworkInspect ParseNetworkInspect(string output)
    {
        const string failure = "WSLc returned an invalid network inspect contract; exactly one target is required.";
        return ValidateNetworkInspect(ParseSingleInspect<NetworkInspect>(output, failure), failure);
    }

    public static IReadOnlyList<NetworkInspect> ParseNetworkInspectBatch(string output, IReadOnlyList<string> requestedIds) =>
        ParseInspectBatch<NetworkInspect>(output, requestedIds, static network => network.Id, ValidateNetworkInspect,
            "WSLc returned an invalid network inspect contract; every requested target must be returned exactly once.");

    private static NetworkInspect ValidateNetworkInspect(NetworkInspect network, string failure)
    {
        if (!ValidNetworkIdentity(network.Id, network.Name, network.Driver, network.Scope) ||
            HasNullValues(network.Options) || HasNullValues(network.Labels) || HasNullValues(network.Containers) ||
            HasNullValues(network.IPAM.Options) || HasNull(network.IPAM.Config))
            throw new FormatException(failure);
        return network;
    }

    private static bool ValidNetworkIdentity(string id, string name, string driver, string scope) =>
        !string.IsNullOrWhiteSpace(id) && ValidVolumeIdentity(name, driver, scope);

    private static bool WireBoolean(string value) => value is "true" or "false";
}
