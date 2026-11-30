using YamlDotNet.RepresentationModel;

namespace PodWin.Compose;

public sealed record ComposeDocument(
    IReadOnlyDictionary<string, ComposeService> Services,
    IReadOnlyDictionary<string, YamlNode> UnknownKeys)
{
    // Parsing and environment resolution are not capability validation or permission to execute.
    public bool IsExecutionReady { get; }
    public bool IsProjectResolved { get; internal init; }
    internal string? ProjectScope { get; init; }
    public IReadOnlyList<ComposeDiagnostic> Diagnostics { get; init; } = [];
}

public sealed record ComposeService(
    string? Image, string? ContainerName, string? WorkingDirectory,
    IReadOnlyDictionary<string, YamlNode> UnknownKeys)
{
    public string? User { get; init; }
    public string? Hostname { get; init; }
    public string? DomainName { get; init; }
    public string? RestartPolicy { get; init; }
    public ComposeStringOrList? Command { get; init; }
    public ComposeStringOrList? Entrypoint { get; init; }

    // Null means explicitly unset, not an instruction to inherit process environment.
    public IReadOnlyDictionary<string, ComposeEnvironmentValue> ContainerEnvironment { get; init; } =
        new Dictionary<string, ComposeEnvironmentValue>().AsReadOnly();
}

public sealed record ComposeStringOrList(string? StringValue, IReadOnlyList<string>? Values);

public sealed record ComposeDiagnostic(string Code, long Line, long Column)
{
    // Stable input identity, not an untrusted or interpolated filesystem path.
    public string? Source { get; init; }
}

public sealed record ComposeSourceLocation(string Source, long Line, long Column);

public sealed record ComposeEnvironmentValue(string? Value, ComposeSourceLocation Location);

public sealed record ComposeParseResult(ComposeDocument? Document, ComposeDiagnostic? Error);
