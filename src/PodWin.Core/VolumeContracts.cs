using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core;

// Pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0.
// In-memory only: never log or persist runtime metadata or inspect payloads.
public sealed class VolumeSummary
{
    public required string Availability { get; init; }
    public required string Driver { get; init; }
    public required string Group { get; init; }
    public required string Labels { get; init; }
    public required string Links { get; init; }
    public required string Mountpoint { get; init; }
    public required string Name { get; init; }
    public required string Scope { get; init; }
    public required string Size { get; init; }
    public required string Status { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class VolumeInspect
{
    public required string Name { get; init; }
    public required string Driver { get; init; }
    public required string CreatedAt { get; init; }
    public required string Mountpoint { get; init; }
    public required string Scope { get; init; }
    public Dictionary<string, string>? Options { get; init; }
    public Dictionary<string, string>? Labels { get; init; }
    public Dictionary<string, string>? Status { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}
