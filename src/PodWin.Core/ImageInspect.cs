using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core;

// Contract pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0.
// Sensitive, in-memory data only; never log or persist these objects.
public sealed class ImageInspect
{
    public required string Id { get; init; }
    public string[]? RepoTags { get; init; }
    public string[]? RepoDigests { get; init; }
    public required string Parent { get; init; }
    public required string Comment { get; init; }
    public required string Created { get; init; }
    public required string Author { get; init; }
    public required string Architecture { get; init; }
    public required string Os { get; init; }
    public required long Size { get; init; }
    public Dictionary<string, string>? Metadata { get; init; }
    public ImageInspectConfig? Config { get; init; }
    public ImageInspectRootFS? RootFS { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class ImageInspectConfig
{
    public string[]? Cmd { get; init; }
    public string[]? Entrypoint { get; init; }
    public string[]? Env { get; init; }
    public Dictionary<string, JsonElement>? ExposedPorts { get; init; }
    public Dictionary<string, string>? Labels { get; init; }
    public required string StopSignal { get; init; }
    public required string User { get; init; }
    public Dictionary<string, JsonElement>? Volumes { get; init; }
    public required string WorkingDir { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class ImageInspectRootFS
{
    public required string Type { get; init; }
    public string[]? Layers { get; init; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}
