using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodWin.Core;

// Contract covers the microsoft/WSL 3.0.4 and 3.0.5 shapes; provenance is in
// tests/PodWin.Core.Tests/Fixtures/README.rst.
// Sensitive, in-memory data only; never log or persist these objects.
public sealed class ContainerInspect : ContainerInspectObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Created { get; init; }
    public required string Image { get; init; }
    public required ContainerInspectState State { get; init; }
    public required ContainerInspectHostConfig HostConfig { get; init; }
    public required ContainerInspectConfig Config { get; init; }
    public required Dictionary<string, ContainerInspectPortBinding[]> Ports { get; init; }
    public required ContainerInspectMount[] Mounts { get; init; }
    public required Dictionary<string, string> Labels { get; init; }
    public required ContainerInspectNetworkSettings NetworkSettings { get; init; }
    public long? SizeRw { get; init; }
    public long? SizeRootFs { get; init; }
}

public abstract class ContainerInspectObject
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement> AdditionalFields { get; init; } = [];
}

public sealed class ContainerInspectState : ContainerInspectObject
{
    public required string Status { get; init; }
    public required bool Running { get; init; }
    public required int ExitCode { get; init; }
    public required string StartedAt { get; init; }
    public required string FinishedAt { get; init; }
    public ContainerInspectHealth? Health { get; init; }
}

public sealed class ContainerInspectHealth : ContainerInspectObject
{
    // A missing word reads as "not reported". It never fails the whole inspect.
    public string? Status { get; init; }
    public required int FailingStreak { get; init; }
    public required ContainerInspectHealthcheckResult[] Log { get; init; }
}

public sealed class ContainerInspectHealthcheckResult : ContainerInspectObject
{
    public required string Start { get; init; }
    public required string End { get; init; }
    public required int ExitCode { get; init; }

    // The output of a health command can hold secrets. The parser checks that it is text and does not keep it,
    // so this is always empty and no screen or log can show what the command printed.
    [JsonConverter(typeof(DroppedTextConverter))]
    public required string Output { get; init; }
}

internal sealed class DroppedTextConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? "" : throw new JsonException();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue("");
}

public sealed class ContainerInspectHostConfig : ContainerInspectObject
{
    public required string NetworkMode { get; init; }
    public required long Memory { get; init; }
    public required long NanoCpus { get; init; }
    public required ContainerInspectUlimit[] Ulimits { get; init; }
    public ContainerInspectRestartPolicy? RestartPolicy { get; init; }
    public string[]? CapAdd { get; init; }
    public string[]? CapDrop { get; init; }
}

public sealed class ContainerInspectUlimit : ContainerInspectObject
{
    public required string Name { get; init; }
    public required long Soft { get; init; }
    public required long Hard { get; init; }
}

public sealed class ContainerInspectRestartPolicy : ContainerInspectObject
{
    public required string Name { get; init; }
    public required long MaximumRetryCount { get; init; }
}

public sealed class ContainerInspectConfig : ContainerInspectObject
{
    public required string Image { get; init; }
    public string[]? Env { get; init; }
    public string[]? Cmd { get; init; }
    public string[]? Entrypoint { get; init; }
    public required string User { get; init; }
    public required string WorkingDir { get; init; }
    public int? StopTimeout { get; init; }
    public ContainerInspectHealthConfig? Healthcheck { get; init; }
    public required Dictionary<string, string> Labels { get; init; }
}

public sealed class ContainerInspectHealthConfig : ContainerInspectObject
{
    public string[]? Test { get; init; }
    public long? Interval { get; init; }
    public long? Timeout { get; init; }
    public long? StartPeriod { get; init; }
    public int? Retries { get; init; }
}

public sealed class ContainerInspectPortBinding : ContainerInspectObject
{
    public required string HostIp { get; init; }
    public required string HostPort { get; init; }
}

public sealed class ContainerInspectMount : ContainerInspectObject
{
    public required string Type { get; init; }
    public required string Name { get; init; }
    public required string Source { get; init; }
    public required string Destination { get; init; }
    public required bool ReadWrite { get; init; }
}

public sealed class ContainerInspectNetworkSettings : ContainerInspectObject
{
    public required Dictionary<string, ContainerInspectEndpointSettings> Networks { get; init; }
}

public sealed class ContainerInspectEndpointSettings : ContainerInspectObject
{
    public required string IPAddress { get; init; }
    public required string Gateway { get; init; }
    public required string MacAddress { get; init; }
    public required int IPPrefixLen { get; init; }
    public required string[] Aliases { get; init; }
    public required string[] Links { get; init; }
    public required Dictionary<string, string> DriverOpts { get; init; }
    public ContainerInspectEndpointIPAMConfig? IPAMConfig { get; init; }
}

public sealed class ContainerInspectEndpointIPAMConfig : ContainerInspectObject
{
    public required string IPv4Address { get; init; }
    public string? IPv6Address { get; init; }
    public required string[] LinkLocalIPs { get; init; }
}
