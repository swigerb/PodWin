using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PodWin.Compose;

public enum ComposeDependencyCondition
{
    Started,
    Healthy,
    CompletedSuccessfully
}

public sealed record ComposePlanDependency(string Service, ComposeDependencyCondition Condition);

public enum ComposePlanCode
{
    ProjectNotResolved, EmptyProject, UnavailableCapability, UnsupportedRootKey,
    UnsupportedServiceKey, UnsupportedNetworking, UnsupportedServiceField,
    UnsupportedCommand, UnsupportedDependencySemantics, InvalidDependencies,
    MissingDependency, DependencyCycle, MissingContainerName, DuplicateContainerName,
    UnsetEnvironment, InvalidServiceConfiguration, UnsupportedNetworkResource,
    UnsupportedNetworkExternal, UnsupportedNetworkDriverOptions, UnsupportedVolumeResource,
    UnsupportedVolumeExternal, UnsupportedVolumeDriverOptions
}

// No YAML values, service names, environment names, paths, or capability messages.
public sealed record ComposePlanDiagnostic(ComposePlanCode Code, int? ServiceIndex = null);

/// <summary>Sensitive in-memory CLI preview, not an SDK mapping or authorization to mutate.</summary>
public sealed class ComposePlan
{
    internal ComposePlan(PodWin.Core.RuntimeSession targetSession, IReadOnlyList<string> services,
        IReadOnlyList<ComposePlanStep> steps, IReadOnlyList<ComposePlanDiagnostic> diagnostics)
        : this(targetSession, services, [], steps, diagnostics)
    {
    }

    internal ComposePlan(PodWin.Core.RuntimeSession targetSession, IReadOnlyList<string> services,
        IReadOnlyList<ComposePlanResourceStep> resourceSteps, IReadOnlyList<ComposePlanStep> steps,
        IReadOnlyList<ComposePlanDiagnostic> diagnostics)
    {
        TargetSession = targetSession;
        Services = services;
        ResourceSteps = resourceSteps;
        Steps = steps;
        Diagnostics = diagnostics;
    }

    public PodWin.Core.RuntimeSession TargetSession { get; }
    public IReadOnlyList<string> Services { get; }
    public IReadOnlyList<ComposePlanResourceStep> ResourceSteps { get; }
    public IReadOnlyList<ComposePlanStep> Steps { get; }
    public IReadOnlyList<ComposePlanDiagnostic> Diagnostics { get; }
    public bool CanPreview => Diagnostics.Count == 0;
    public bool IsExecutionReady { get; }
}

public enum ComposePlanResourceKind
{
    Network,
    Volume
}

/// <summary>Sensitive in-memory resource name and CLI argv; never log or persist.</summary>
public sealed class ComposePlanResourceStep
{
    internal ComposePlanResourceStep(ComposePlanResourceKind kind, string name, IReadOnlyList<string> arguments)
    {
        Kind = kind;
        Name = name;
        Arguments = arguments;
    }

    public ComposePlanResourceKind Kind { get; }
    public string Name { get; }
    public IReadOnlyList<string> Arguments { get; }
}

public sealed class ComposePlanStep
{
    internal ComposePlanStep(string service, string containerName, IReadOnlyList<string> arguments,
        IReadOnlyList<ComposePlanDependency> dependencies)
    {
        Service = service;
        ContainerName = containerName;
        Arguments = arguments;
        Dependencies = dependencies;
        ConfigurationFingerprint = ComposeConfigurationFingerprint.Compute(arguments.Skip(2));
    }

    public string Service { get; }
    public string ContainerName { get; }
    public IReadOnlyList<string> Arguments { get; }
    public IReadOnlyList<ComposePlanDependency> Dependencies { get; }
    public string ConfigurationFingerprint { get; }
}

/// <summary>Computes an opaque fingerprint from normalized configuration arguments.</summary>
public static class ComposeConfigurationFingerprint
{
    public static string Compute(IEnumerable<string> normalizedConfigurationArguments)
    {
        ArgumentNullException.ThrowIfNull(normalizedConfigurationArguments);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (var argument in normalizedConfigurationArguments)
        {
            ArgumentNullException.ThrowIfNull(argument);
            var bytes = Encoding.UTF8.GetBytes(argument);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
