namespace PodWin.Core;

public enum ContainerCreationMode { Create, Run }
public enum ContainerPortProtocol { Tcp, Udp }

/// <summary>
/// Port mapping with an explicit canonical IPv4/IPv6 address; null HostPort requests ephemeral ports,
/// and optional ends define matching inclusive ranges.
/// </summary>
public sealed class ContainerPortMapping
{
    public string HostAddress { get; init; } = "";
    public int? HostPort { get; init; }
    public int? HostPortEnd { get; init; }
    public int ContainerPort { get; init; }
    public int? ContainerPortEnd { get; init; }
    public ContainerPortProtocol Protocol { get; init; }
}

/// <summary>Explicit value only; never import a host variable or include values in diagnostics.</summary>
public sealed class ContainerEnvironmentVariable
{
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    /// <summary>Keeps the value out of the review, out of presets and out of every text that PodWin writes.</summary>
    public bool Hidden { get; init; }
    /// <summary>The value can't be empty. A starter marks a password this way, and PodWin never makes one up.</summary>
    public bool Required { get; init; }
    /// <summary>The name of a license that comes with this value, such as an EULA. The Run is refused until it is accepted.</summary>
    public string? License { get; init; }
    public bool LicenseAccepted { get; init; }

    public override string ToString() => $"{nameof(ContainerEnvironmentVariable)} {{ Name = {Name} }}";
}

public sealed class ContainerNetworkAttachment
{
    public string Name { get; init; } = "";
    public IReadOnlyList<string> Aliases { get; init; } = [];
}

/// <summary>Explicit label values; repeated keys retain CLI order. Never log label contents.</summary>
public sealed class ContainerLabel
{
    public string Key { get; init; } = "";
    public string Value { get; init; } = "";
}

/// <summary>Null inherits; zero timings/retries inherit defaults. Timings are exact nanoseconds up to 2^53.</summary>
public sealed class ContainerHealthCheck
{
    public bool Disable { get; init; }
    /// <summary>Exec-form argv is unsupported by the reviewed CLI; never join it into shell text.</summary>
    public IReadOnlyList<string>? Command { get; init; }
    /// <summary>Explicit shell program for --health-cmd; never inferred from Command argv.</summary>
    public string? ShellCommand { get; init; }
    public long? IntervalNanoseconds { get; init; }
    public long? TimeoutNanoseconds { get; init; }
    public long? StartPeriodNanoseconds { get; init; }
    public int? Retries { get; init; }
}

/// <summary>Structured in-memory input. Command is argv, never an implicitly interpreted shell string.</summary>
public sealed partial class ContainerRunConfiguration
{
    public string Image { get; init; } = "";
    public string? Name { get; init; }
    public IReadOnlyList<string> Command { get; init; } = [];
    public bool AutoRemove { get; init; }
    public bool Detach { get; init; }
    public IReadOnlyList<ContainerPortMapping> Ports { get; init; } = [];
    public IReadOnlyList<ContainerEnvironmentVariable> Environment { get; init; } = [];
    /// <summary>Absolute drive/UNC Windows paths. Preview never opens files or imports host variables.</summary>
    public IReadOnlyList<string> EnvironmentFiles { get; init; } = [];
    public IReadOnlyList<ContainerMount> Mounts { get; init; } = [];
    public IReadOnlyList<ContainerNetworkAttachment> Networks { get; init; } = [];
    /// <summary>Null inherits; an empty list clears; the CLI supports only a single executable.</summary>
    public IReadOnlyList<string>? Entrypoint { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? User { get; init; }
    public IReadOnlyList<ContainerLabel> Labels { get; init; } = [];
    /// <summary>Positive fixed-point count, at most nine fractional digits; lossy CLI conversions are rejected.</summary>
    public decimal? Cpus { get; init; }
    /// <summary>Null inherits; zero requests no limit; otherwise an exact positive byte count.</summary>
    public long? MemoryBytes { get; init; }
    /// <summary>Only "all" is supported, not device selectors/counts.</summary>
    public string? Gpus { get; init; }
    public ContainerHealthCheck? HealthCheck { get; init; }
}

/// <summary>Stable category for errors reachable from the ordinary Run form; other sites stay Unspecified.</summary>
public enum RunConfigurationErrorCode
{
    Unspecified,
    NameRequired,
    NameInvalid,
    CommandArgumentEmpty,
    CommandArgumentInvalid,
    ImageDangling,
    ImageDigestRequired,
    ImageReferenceMismatch,
    ImageReferenceInvalid,
    SessionInvalid,
    FieldNotSupported,
    PortsTooMany,
    PortMappingRequired,
    PortMappingInvalid,
    PortHostAddressNotLoopback,
    PortHostPortOutOfRange,
    PortContainerPortOutOfRange,
    PortRangeNotSupported,
    PortProtocolNotSupported,
    CapabilityUnavailable,
    ClientVersionUnreviewed,
    PortHostPortDuplicate,
    PortHostPortInUse,
    WorkingDirectoryInvalid,
    EnvironmentTooMany,
    EnvironmentNameRequired,
    EnvironmentNameInvalid,
    EnvironmentNameDuplicate,
    EnvironmentValueInvalid,
    EnvironmentValueRequired,
    EnvironmentLicenseNotAccepted,
    MountsTooMany,
    MountSourceRequired,
    MountFolderInvalid,
    MountFolderNotLocal,
    MountFolderDriveRoot,
    MountFolderProtected,
    MountFolderLink,
    MountFolderMissing,
    MountFolderUnreadable,
    MountVolumeUnknown,
    MountTargetInvalid,
    MountTargetDuplicate,
    RestartPolicyUnavailable,
    EnvironmentValueLineBreak,
    /// <summary>The folder exists, but Windows can't say where it really is.</summary>
    MountFolderRealPathUnknown,
    /// <summary>Windows doesn't let PodWin bind the host port: it is reserved, or another program holds it. The error's subject is the port.</summary>
    PortHostPortReserved,
    /// <summary>The value has U+001A (Ctrl+Z), which ends a file that WSLc reads in text mode.</summary>
    EnvironmentValueControlZ,
    /// <summary>A container of the session, running or stopped, already has the name.</summary>
    NameInUse
}

public sealed record RunConfigurationError(
    string Field,
    string Message,
    RunConfigurationErrorCode Code = RunConfigurationErrorCode.Unspecified)
{
    /// <summary>The position in a list field, such as an argument. Null for other fields.</summary>
    public int? Index { get; init; }

    /// <summary>What a message names, such as an environment variable. Never a value that the person typed in secret.</summary>
    public string? Subject { get; init; }
}

/// <summary>In-memory preview only. Never log or persist arguments, which may contain secrets.</summary>
public sealed class ContainerRunPreview
{
    internal ContainerRunPreview(List<string> arguments, List<RunConfigurationError> errors)
    {
        Errors = errors.AsReadOnly();
        CliArguments = errors.Count == 0 ? arguments.AsReadOnly() : null;
    }

    public IReadOnlyList<RunConfigurationError> Errors { get; }
    public IReadOnlyList<string>? CliArguments { get; }
    public RuntimeRoute RequiredMutationRoute { get; } = RuntimeRoute.SdkOwner;
}
