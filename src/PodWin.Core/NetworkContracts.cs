using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core;

// Source-backed CLI contracts, not SDK network APIs. Keep runtime metadata in memory only.
public sealed class NetworkSummary
{
    public required string ID { get; init; }
    public required string Name { get; init; }
    public required string CreatedAt { get; init; }
    public required string Driver { get; init; }
    public required string Scope { get; init; }
    public required string IPv4 { get; init; }
    public required string IPv6 { get; init; }
    public required string Internal { get; init; }
    public required string Labels { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class NetworkInspect
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Created { get; init; }
    public required string Driver { get; init; }
    public required string Scope { get; init; }
    public required bool EnableIPv4 { get; init; }
    public required bool EnableIPv6 { get; init; }
    public required bool Internal { get; init; }
    public required bool Attachable { get; init; }
    public required bool Ingress { get; init; }
    public required bool ConfigOnly { get; init; }
    public required NetworkConfigFrom ConfigFrom { get; init; }
    public required NetworkIpam IPAM { get; init; }
    public required Dictionary<string, string> Options { get; init; }
    public required Dictionary<string, string> Labels { get; init; }
    public required Dictionary<string, NetworkContainer> Containers { get; init; }
    public required JsonElement Status { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class NetworkConfigFrom
{
    public required string Network { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class NetworkIpam
{
    public required string Driver { get; init; }
    public NetworkIpamConfig[]? Config { get; init; }
    public required Dictionary<string, string> Options { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class NetworkIpamConfig
{
    public required string Subnet { get; init; }
    public string Gateway { get; init; } = "";
    public string IPRange { get; init; } = "";
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class NetworkContainer
{
    public required string Name { get; init; }
    public required string EndpointID { get; init; }
    public required string MacAddress { get; init; }
    public required string IPv4Address { get; init; }
    public required string IPv6Address { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}
