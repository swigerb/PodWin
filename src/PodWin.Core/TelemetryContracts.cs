using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core;

public sealed class ContainerStatsSample
{
    public required string ID { get; init; }
    public required string Name { get; init; }
    public required string CPUPerc { get; init; }
    public required string MemUsage { get; init; }
    public required string MemPerc { get; init; }
    public required string NetIO { get; init; }
    public required string BlockIO { get; init; }
    public required ulong PIDs { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class RuntimeEventActor
{
    public required string ID { get; init; }
    public required Dictionary<string, string> Attributes { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class RuntimeEvent
{
    public required string Type { get; init; }
    public required string Action { get; init; }
    public required RuntimeEventActor Actor { get; init; }
    [JsonPropertyName("scope")]
    public required string Scope { get; init; }
    [JsonPropertyName("time")]
    public required long Time { get; init; }
    [JsonPropertyName("timeNano")]
    public required long TimeNano { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}
