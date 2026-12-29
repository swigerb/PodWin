using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;

namespace PodWin.Core;

public sealed record OrdinaryRunPort(string HostAddress, int HostPort, int ContainerPort);

public sealed class OrdinaryContainerRunPlan : IEquatable<OrdinaryContainerRunPlan>
{
    /// <summary>The most host ports that one Run can publish.</summary>
    public const int MaximumPorts = 10;

    /// <summary>The most environment values that one Run can carry.</summary>
    public const int MaximumEnvironmentValues = 50;

    /// <summary>The most folders and volumes that one Run can mount.</summary>
    public const int MaximumMounts = 10;

    public OrdinaryContainerRunPlan(
        RuntimeSession target,
        string imageReference,
        string imageId,
        string name,
        ImmutableArray<string> command,
        OrdinaryRunPort? port)
        : this(target, imageReference, imageId, name, command, port is null ? ImmutableArray<OrdinaryRunPort>.Empty : [port])
    {
    }

    public OrdinaryContainerRunPlan(
        RuntimeSession target,
        string imageReference,
        string imageId,
        string name,
        ImmutableArray<string> command,
        ImmutableArray<OrdinaryRunPort> ports,
        OrdinaryRunRoute route = OrdinaryRunRoute.Sdk,
        string workingDirectory = "",
        ImmutableArray<OrdinaryRunEnvironmentValue> environment = default,
        ImmutableArray<OrdinaryRunMount> mounts = default,
        OrdinaryRestartPolicy restart = OrdinaryRestartPolicy.No)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(imageReference);
        ArgumentNullException.ThrowIfNull(imageId);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        if (command.IsDefault)
            throw new ArgumentException("Use a materialized command sequence.", nameof(command));
        if (ports.IsDefault)
            throw new ArgumentException("Use a materialized port sequence.", nameof(ports));
        if (route != OrdinaryRunRouter.Choose(restart))
            throw new ArgumentException("Only a restart policy needs the command line route, and it can't use the SDK.", nameof(route));

        Target = target;
        ImageReference = imageReference;
        ImageId = imageId;
        Name = name;
        Command = command;
        Ports = ports;
        Route = route;
        WorkingDirectory = workingDirectory;
        Environment = environment.IsDefault ? ImmutableArray<OrdinaryRunEnvironmentValue>.Empty : environment;
        Mounts = mounts.IsDefault ? ImmutableArray<OrdinaryRunMount>.Empty : mounts;
        Restart = restart;
    }

    public RuntimeSession Target { get; }
    public string ImageReference { get; }
    public string ImageId { get; }
    public string Name { get; }
    public ImmutableArray<string> Command { get; }

    /// <summary>Every published port, in the order of the form. Each one is on 127.0.0.1.</summary>
    public ImmutableArray<OrdinaryRunPort> Ports { get; }

    /// <summary>The first port. The Open in browser link of the result follows it.</summary>
    public OrdinaryRunPort? Port => Ports.IsEmpty ? null : Ports[0];

    public OrdinaryRunRoute Route { get; }

    /// <summary>An absolute Linux path, or empty to keep the image's own working directory.</summary>
    public string WorkingDirectory { get; }

    public ImmutableArray<OrdinaryRunEnvironmentValue> Environment { get; }
    public ImmutableArray<OrdinaryRunMount> Mounts { get; }
    public OrdinaryRestartPolicy Restart { get; }

    public bool Equals(OrdinaryContainerRunPlan? other) =>
        other is not null &&
        Target == other.Target &&
        string.Equals(ImageReference, other.ImageReference, StringComparison.Ordinal) &&
        string.Equals(ImageId, other.ImageId, StringComparison.Ordinal) &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        CommandsEqual(Command, other.Command) &&
        Ports.SequenceEqual(other.Ports) &&
        Route == other.Route &&
        string.Equals(WorkingDirectory, other.WorkingDirectory, StringComparison.Ordinal) &&
        Environment.SequenceEqual(other.Environment) &&
        Mounts.SequenceEqual(other.Mounts) &&
        Restart == other.Restart;

    public override bool Equals(object? obj) => Equals(obj as OrdinaryContainerRunPlan);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Target);
        hash.Add(ImageReference, StringComparer.Ordinal);
        hash.Add(ImageId, StringComparer.Ordinal);
        hash.Add(Name, StringComparer.Ordinal);
        foreach (var argument in Command)
            hash.Add(argument, StringComparer.Ordinal);
        foreach (var port in Ports)
            hash.Add(port);
        hash.Add(Route);
        hash.Add(WorkingDirectory, StringComparer.Ordinal);
        foreach (var variable in Environment)
            hash.Add(variable);
        foreach (var mount in Mounts)
            hash.Add(mount);
        hash.Add(Restart);
        return hash.ToHashCode();
    }

    public static bool operator ==(OrdinaryContainerRunPlan? left, OrdinaryContainerRunPlan? right) =>
        left is null ? right is null : left.Equals(right);

    public static bool operator !=(OrdinaryContainerRunPlan? left, OrdinaryContainerRunPlan? right) =>
        !(left == right);

    private static bool CommandsEqual(ImmutableArray<string> left, ImmutableArray<string> right)
    {
        if (left.Length != right.Length)
            return false;

        for (var index = 0; index < left.Length; index++)
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
                return false;
        return true;
    }
}

public sealed record OrdinaryContainerRunValidation(
    OrdinaryContainerRunPlan? Plan,
    ContainerRunPreview Preview,
    IReadOnlyList<RunConfigurationError> Errors);

public static class OrdinaryContainerRunPolicy
{
    private static readonly PropertyInfo[] configurationProperties =
        typeof(ContainerRunConfiguration).GetProperties(BindingFlags.Instance | BindingFlags.Public);
    private static readonly HashSet<string> allowedProperties = new(StringComparer.Ordinal)
    {
        nameof(ContainerRunConfiguration.Image),
        nameof(ContainerRunConfiguration.Name),
        nameof(ContainerRunConfiguration.Command),
        nameof(ContainerRunConfiguration.Ports),
        nameof(ContainerRunConfiguration.WorkingDirectory),
        nameof(ContainerRunConfiguration.Environment),
        nameof(ContainerRunConfiguration.Mounts),
        nameof(ContainerRunConfiguration.RestartPolicy)
    };
    private static readonly PropertyInfo[] mountProperties =
        typeof(ContainerMount).GetProperties(BindingFlags.Instance | BindingFlags.Public);
    private static readonly HashSet<string> carriedMountProperties = new(StringComparer.Ordinal)
    {
        nameof(ContainerMount.Kind),
        nameof(ContainerMount.Source),
        nameof(ContainerMount.Target),
        nameof(ContainerMount.ReadOnly)
    };

    public static OrdinaryContainerRunValidation Validate(
        ContainerRunConfiguration configuration,
        ImageSummary image,
        RuntimeSession target,
        RuntimeCapabilityContext capabilities,
        OrdinaryRunHostFacts? host = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(configuration);
        host ??= OrdinaryRunHostFacts.Unknown;
        var command = configuration.Command?.ToArray();
        var ports = configuration.Ports?.ToArray();
        var environment = configuration.Environment?.ToArray();
        var mounts = configuration.Mounts?.ToArray();
        var preview = ContainerRunCommandBuilder.BuildPreview(
            SnapshotForPreview(configuration, command, ports, NamesOnly(environment)),
            target, capabilities, ContainerCreationMode.Create);
        List<RunConfigurationError> errors = [.. preview.Errors];

        AddUnsupportedFieldErrors(configuration, errors);
        if (string.IsNullOrEmpty(configuration.Name))
            errors.Add(new(nameof(configuration.Name), "A container name is required.", RunConfigurationErrorCode.NameRequired));
        else if (host.ContainerNames.Contains(configuration.Name))
            errors.Add(new(nameof(configuration.Name), "Another container has this name.", RunConfigurationErrorCode.NameInUse));

        if (command is not null)
            for (var index = 0; index < command.Length; index++)
                if (command[index]?.Length == 0)
                    errors.Add(new($"Command[{index}]", "Command elements cannot be empty.", RunConfigurationErrorCode.CommandArgumentEmpty)
                    {
                        Index = index
                    });

        var validPorts = ValidatePorts(ports, host.Ports, errors);
        var workingDirectory = ValidateWorkingDirectory(configuration.WorkingDirectory, errors);
        var restart = ValidateRestart(configuration.RestartPolicy, capabilities, errors);
        var route = OrdinaryRunRouter.Choose(restart);
        var validEnvironment = ValidateEnvironment(environment, route, errors);
        var validMounts = ValidateMounts(mounts, host, errors);
        var imageReference = $"{image.Repository}:{image.Tag}";
        if (image.IsDangling)
            errors.Add(new(nameof(configuration.Image), "Use a non-dangling image row.", RunConfigurationErrorCode.ImageDangling));
        if (!ImageUsage.IsFullDigest(image.Id))
            errors.Add(new(nameof(configuration.Image), "Use an image row with a full digest.", RunConfigurationErrorCode.ImageDigestRequired));
        if (!string.Equals(configuration.Image, imageReference, StringComparison.Ordinal))
            errors.Add(new(nameof(configuration.Image), "Use the exact image row reference.", RunConfigurationErrorCode.ImageReferenceMismatch));
        if (string.IsNullOrEmpty(target.Name))
            errors.Add(new("Target", "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid));

        var plan = errors.Count == 0
            ? new OrdinaryContainerRunPlan(
                target,
                imageReference,
                image.Id,
                configuration.Name!,
                command!.ToImmutableArray(),
                validPorts,
                route,
                workingDirectory,
                validEnvironment,
                validMounts,
                restart)
            : null;

        return new(plan, preview, errors.AsReadOnly());
    }

    // The builder would report a restart policy as unsupported, because the SDK has no such setting. The Run carries it on
    // the command line route, so this check decides from the WSLc versions alone.
    private static OrdinaryRestartPolicy ValidateRestart(
        string? name,
        RuntimeCapabilityContext capabilities,
        List<RunConfigurationError> errors)
    {
        const string field = nameof(ContainerRunConfiguration.RestartPolicy);
        if (name is null)
            return OrdinaryRestartPolicy.No;
        if (!OrdinaryRestartPolicyNames.TryParse(name, out var policy))
        {
            errors.Add(new(field, "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported));
            return OrdinaryRestartPolicy.No;
        }

        if (policy == OrdinaryRestartPolicy.No)
            return policy;
        var reasons = OrdinaryRunRouter.CliRouteUnavailableReasons(capabilities);
        if (reasons.Count == 0)
            return policy;

        errors.Add(new(field, string.Join(' ', reasons), RunConfigurationErrorCode.RestartPolicyUnavailable));
        return OrdinaryRestartPolicy.No;
    }

    // The preview never holds a mount either: a mount needs the host's folder and volume facts, which the policy reads
    // from OrdinaryRunHostFacts, so the policy checks every mount itself.
    private static ImmutableArray<OrdinaryRunMount> ValidateMounts(
        ContainerMount[]? mounts,
        OrdinaryRunHostFacts host,
        List<RunConfigurationError> errors)
    {
        const string list = nameof(ContainerRunConfiguration.Mounts);
        if (mounts is null)
        {
            errors.Add(new(list, "Provide a mount list, or an empty list."));
            return [];
        }

        if (mounts.Length > OrdinaryContainerRunPlan.MaximumMounts)
            errors.Add(new(list, "At most 10 mounts are supported.", RunConfigurationErrorCode.MountsTooMany));

        var result = ImmutableArray.CreateBuilder<OrdinaryRunMount>(mounts.Length);
        HashSet<string> targets = new(StringComparer.Ordinal);
        var defaults = new ContainerMount();
        for (var index = 0; index < mounts.Length; index++)
        {
            var mount = mounts[index];
            var field = $"{list}[{index}]";
            if (mount is null)
            {
                errors.Add(new(field + ".Source", "Choose what to mount.", RunConfigurationErrorCode.MountSourceRequired)
                {
                    Index = index
                });
                continue;
            }

            if (mount.Kind is not (ContainerMountKind.Bind or ContainerMountKind.NamedVolume))
            {
                errors.Add(new(field + ".Kind", "Field is not supported in this version",
                    RunConfigurationErrorCode.FieldNotSupported) { Index = index });
                continue;
            }

            var valid = true;
            foreach (var property in mountProperties.Where(property => !carriedMountProperties.Contains(property.Name)))
                if (ValuesDiffer(property.GetValue(mount), property.GetValue(defaults), property.PropertyType))
                {
                    errors.Add(new($"{field}.{property.Name}", "Field is not supported in this version",
                        RunConfigurationErrorCode.FieldNotSupported) { Index = index });
                    valid = false;
                }

            string? realPath = null;
            var sourceError = mount.Kind == ContainerMountKind.Bind
                ? FolderError(mount.Source, host.Folders, out realPath)
                : VolumeError(mount.Source, host.Volumes);
            if (sourceError is { } code)
            {
                errors.Add(new(field + ".Source", "This mount source can't be used.", code) { Index = index });
                valid = false;
            }

            // The pages of many images write the path with a slash at its end. It is the same folder without it.
            var target = mount.Target is ['/', _, .., '/'] ? mount.Target[..^1] : mount.Target;
            if (!ContainerRunCommandBuilder.IsMountTarget(target) || target == "/")
            {
                errors.Add(new(field + ".Target", "Use an absolute Linux path other than /.",
                    RunConfigurationErrorCode.MountTargetInvalid) { Index = index });
                valid = false;
            }
            else if (!targets.Add(target))
            {
                errors.Add(new(field + ".Target", "Another mount already uses this path.",
                    RunConfigurationErrorCode.MountTargetDuplicate) { Index = index });
                valid = false;
            }

            if (valid)
                result.Add(mount.Kind == ContainerMountKind.Bind
                    // The review shows, and WSLc gets, the real path that Windows gave the folder, not the text that was typed.
                    ? new(OrdinaryRunMountKind.WindowsFolder, realPath!, target, mount.ReadOnly)
                    : new(OrdinaryRunMountKind.Volume, mount.Source, target, mount.ReadOnly));
        }

        return result.ToImmutable();
    }

    // Without a checker nothing can say that the folder is safe, so the answer is that it can't be read.
    private static RunConfigurationErrorCode? FolderError(string? source, IRunFolderChecker? folders, out string? realPath)
    {
        realPath = null;
        if (string.IsNullOrEmpty(source))
            return RunConfigurationErrorCode.MountSourceRequired;

        var check = folders?.Check(source);
        if (check is { IsShareable: true, RealPath: { } real })
        {
            realPath = real;
            return null;
        }

        return (check?.Problem ?? RunFolderProblem.Unreadable) switch
        {
            RunFolderProblem.Invalid => RunConfigurationErrorCode.MountFolderInvalid,
            RunFolderProblem.NotLocal => RunConfigurationErrorCode.MountFolderNotLocal,
            RunFolderProblem.DriveRoot => RunConfigurationErrorCode.MountFolderDriveRoot,
            RunFolderProblem.Protected => RunConfigurationErrorCode.MountFolderProtected,
            RunFolderProblem.Link => RunConfigurationErrorCode.MountFolderLink,
            RunFolderProblem.Missing => RunConfigurationErrorCode.MountFolderMissing,
            RunFolderProblem.RealPathUnknown => RunConfigurationErrorCode.MountFolderRealPathUnknown,
            _ => RunConfigurationErrorCode.MountFolderUnreadable
        };
    }

    private static RunConfigurationErrorCode? VolumeError(string? source, HostVolumeSnapshot volumes) =>
        string.IsNullOrEmpty(source)
            ? RunConfigurationErrorCode.MountSourceRequired
            : volumes.Contains(source) ? null : RunConfigurationErrorCode.MountVolumeUnknown;

    // The preview never holds a value. It gets the names only, so the builder still checks them and no secret can reach
    // its argument list.
    private static ContainerEnvironmentVariable[]? NamesOnly(ContainerEnvironmentVariable[]? variables) =>
        variables?.Select(variable => variable is null
            ? null!
            : new ContainerEnvironmentVariable { Name = variable.Name }).ToArray();

    // The builder reports a bad name without a code. These checks name each problem beside its own field.
    private static ImmutableArray<OrdinaryRunEnvironmentValue> ValidateEnvironment(
        ContainerEnvironmentVariable[]? variables,
        OrdinaryRunRoute route,
        List<RunConfigurationError> errors)
    {
        errors.RemoveAll(error =>
            error.Code == RunConfigurationErrorCode.Unspecified &&
            error.Field.StartsWith(nameof(ContainerRunConfiguration.Environment) + "[", StringComparison.Ordinal));
        if (variables is null)
            return [];

        if (variables.Length > OrdinaryContainerRunPlan.MaximumEnvironmentValues)
            errors.Add(new(nameof(ContainerRunConfiguration.Environment), "At most 50 environment values are supported.",
                RunConfigurationErrorCode.EnvironmentTooMany));

        var result = ImmutableArray.CreateBuilder<OrdinaryRunEnvironmentValue>(variables.Length);
        HashSet<string> names = new(StringComparer.Ordinal);
        for (var index = 0; index < variables.Length; index++)
        {
            var variable = variables[index];
            var field = $"{nameof(ContainerRunConfiguration.Environment)}[{index}]";
            if (string.IsNullOrEmpty(variable?.Name))
            {
                errors.Add(new(field + ".Name", "Enter a variable name.", RunConfigurationErrorCode.EnvironmentNameRequired)
                {
                    Index = index
                });
                continue;
            }

            var valid = true;
            var nameIsUsable = RunInputRules.IsEnvironmentName(variable.Name);
            if (!nameIsUsable)
            {
                errors.Add(new(field + ".Name", "Use letters, digits and underscores, and don't start with a digit.",
                    RunConfigurationErrorCode.EnvironmentNameInvalid) { Index = index });
                valid = false;
            }
            else if (!names.Add(variable.Name))
            {
                errors.Add(new(field + ".Name", "This name is already used.",
                    RunConfigurationErrorCode.EnvironmentNameDuplicate) { Index = index });
                valid = false;
            }

            if (!RunInputRules.CanBeSent(variable.Value))
            {
                errors.Add(new(field + ".Value", "This value can't be sent.",
                    RunConfigurationErrorCode.EnvironmentValueInvalid) { Index = index });
                valid = false;
            }
            else if (RunInputRules.HasEndOfFileCharacter(variable.Value))
            {
                // WSLc reads its environment file in text mode, where Ctrl+Z ends the file. Both routes refuse it, so that a
                // value does not become wrong when a restart policy is chosen later.
                errors.Add(new(field + ".Value", "A value with Ctrl+Z (U+001A) can't be sent.",
                    RunConfigurationErrorCode.EnvironmentValueControlZ) { Index = index });
                valid = false;
            }
            else if (route == OrdinaryRunRoute.Cli && variable.Value.AsSpan().IndexOfAny('\r', '\n') >= 0)
            {
                // The command line route sends values in a file that holds one value on each line.
                errors.Add(new(field + ".Value", "A value with a line break can't be sent with a restart policy.",
                    RunConfigurationErrorCode.EnvironmentValueLineBreak) { Index = index });
                valid = false;
            }
            else if (variable.Required && variable.Value.Length == 0 && nameIsUsable)
            {
                // The message names the variable, so it waits for a name that a person can read back safely.
                errors.Add(new(field + ".Value", "This value is required.",
                    RunConfigurationErrorCode.EnvironmentValueRequired) { Index = index, Subject = variable.Name });
                valid = false;
            }

            var license = variable.License is { Length: > 0 } ? variable.License : null;
            if (license is not null && !variable.LicenseAccepted)
            {
                errors.Add(new(field + ".License", "Accept the license to continue.",
                    RunConfigurationErrorCode.EnvironmentLicenseNotAccepted) { Index = index, Subject = license });
                valid = false;
            }

            if (valid)
                result.Add(new(variable.Name, new RunSecretText(variable.Value), variable.Hidden, license));
        }

        return result.ToImmutable();
    }

    // The builder reports the same problem without a code. This check names it beside its own field.
    private static string ValidateWorkingDirectory(string? workingDirectory, List<RunConfigurationError> errors)
    {
        if (workingDirectory is null)
            return "";
        if (RunInputRules.IsLinuxAbsolutePath(workingDirectory))
            return workingDirectory;

        errors.RemoveAll(error =>
            error.Field == nameof(ContainerRunConfiguration.WorkingDirectory) &&
            error.Code == RunConfigurationErrorCode.Unspecified);
        errors.Add(new(nameof(ContainerRunConfiguration.WorkingDirectory),
            "Use an absolute Linux working directory.", RunConfigurationErrorCode.WorkingDirectoryInvalid));
        return "";
    }

    private static ContainerRunConfiguration SnapshotForPreview(
        ContainerRunConfiguration configuration,
        string[]? command,
        ContainerPortMapping[]? ports,
        ContainerEnvironmentVariable[]? environmentNames) =>
        new()
        {
            Image = configuration.Image,
            Name = configuration.Name,
            Command = command!,
            AutoRemove = configuration.AutoRemove,
            Detach = configuration.Detach,
            Ports = ports!,
            Environment = environmentNames!,
            EnvironmentFiles = configuration.EnvironmentFiles,
            Mounts = [],
            Networks = configuration.Networks,
            Entrypoint = configuration.Entrypoint,
            WorkingDirectory = configuration.WorkingDirectory,
            User = configuration.User,
            Labels = configuration.Labels,
            Cpus = configuration.Cpus,
            MemoryBytes = configuration.MemoryBytes,
            Gpus = configuration.Gpus,
            HealthCheck = configuration.HealthCheck,
            Hostname = configuration.Hostname,
            Domainname = configuration.Domainname,
            DnsServers = configuration.DnsServers,
            DnsSearchDomains = configuration.DnsSearchDomains,
            DnsOptions = configuration.DnsOptions,
            PrimaryIpAddress = configuration.PrimaryIpAddress,
            NetworkContainerId = configuration.NetworkContainerId,
            Interactive = configuration.Interactive,
            Tty = configuration.Tty,
            PublishAll = configuration.PublishAll,
            PullPolicy = configuration.PullPolicy,
            ContainerIdFile = configuration.ContainerIdFile,
            SharedMemoryBytes = configuration.SharedMemoryBytes,
            StopSignal = configuration.StopSignal,
            StopTimeoutSeconds = configuration.StopTimeoutSeconds,
            Ulimits = configuration.Ulimits,
            // The policy checks the restart policy itself, and the preview never carries one.
            RestartPolicy = null,
            Privileged = configuration.Privileged,
            CapabilitiesToAdd = configuration.CapabilitiesToAdd,
            CapabilitiesToDrop = configuration.CapabilitiesToDrop
        };

    private static void AddUnsupportedFieldErrors(
        ContainerRunConfiguration configuration,
        List<RunConfigurationError> errors)
    {
        var defaults = new ContainerRunConfiguration();
        foreach (var property in configurationProperties)
        {
            if (allowedProperties.Contains(property.Name))
                continue;

            if (ValuesDiffer(
                property.GetValue(configuration),
                property.GetValue(defaults),
                property.PropertyType))
                errors.Add(new(property.Name, "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported));
        }
    }

    private static bool ValuesDiffer(object? value, object? defaultValue, Type type)
    {
        if (type == typeof(string))
            return !string.Equals((string?)value, (string?)defaultValue, StringComparison.Ordinal);

        var values = value as IEnumerable;
        var defaults = defaultValue as IEnumerable;
        if (values is not null || defaults is not null)
        {
            if (values is null || defaults is null)
                return true;

            var valueEnumerator = values.GetEnumerator();
            var defaultEnumerator = defaults.GetEnumerator();
            while (true)
            {
                var hasValue = valueEnumerator.MoveNext();
                var hasDefault = defaultEnumerator.MoveNext();
                if (hasValue != hasDefault)
                    return true;
                if (!hasValue)
                    return false;
                if (!Equals(valueEnumerator.Current, defaultEnumerator.Current))
                    return true;
            }
        }

        return !Equals(value, defaultValue);
    }

    private static ImmutableArray<OrdinaryRunPort> ValidatePorts(
        ContainerPortMapping[]? ports,
        HostPortSnapshot inUse,
        List<RunConfigurationError> errors)
    {
        if (ports is null)
            return [];
        if (ports.Length > OrdinaryContainerRunPlan.MaximumPorts)
            errors.Add(new(nameof(ContainerRunConfiguration.Ports), "At most 10 port mappings are supported.", RunConfigurationErrorCode.PortsTooMany));

        var result = ImmutableArray.CreateBuilder<OrdinaryRunPort>(ports.Length);
        HashSet<int> hostPorts = [];
        for (var index = 0; index < ports.Length; index++)
        {
            var port = ports[index];
            var field = $"Ports[{index}]";
            if (port is null)
            {
                errors.Add(new(field, "Provide a port mapping.", RunConfigurationErrorCode.PortMappingRequired));
                continue;
            }

            var valid = true;
            if (!string.Equals(port.HostAddress, "127.0.0.1", StringComparison.Ordinal))
            {
                errors.Add(new(field + ".HostAddress", "Bind to the exact IPv4 loopback address.",
                    RunConfigurationErrorCode.PortHostAddressNotLoopback));
                valid = false;
            }
            if (port.HostPort is null or < 1 or > 65535)
            {
                errors.Add(new(field + ".HostPort", "Provide a host port from 1 through 65535.",
                    RunConfigurationErrorCode.PortHostPortOutOfRange));
                valid = false;
            }
            if (port.HostPortEnd is not null)
            {
                errors.Add(new(field + ".HostPortEnd", "Host port ranges are not supported.",
                    RunConfigurationErrorCode.PortRangeNotSupported));
                valid = false;
            }
            if (port.ContainerPort is < 1 or > 65535)
            {
                errors.Add(new(field + ".ContainerPort", "Provide a container port from 1 through 65535.",
                    RunConfigurationErrorCode.PortContainerPortOutOfRange));
                valid = false;
            }
            if (port.ContainerPortEnd is not null)
            {
                errors.Add(new(field + ".ContainerPortEnd", "Container port ranges are not supported.",
                    RunConfigurationErrorCode.PortRangeNotSupported));
                valid = false;
            }
            if (port.Protocol != ContainerPortProtocol.Tcp)
            {
                errors.Add(new(field + ".Protocol", "Only TCP is supported.",
                    RunConfigurationErrorCode.PortProtocolNotSupported));
                valid = false;
            }

            if (valid)
            {
                var hostPort = port.HostPort!.Value;
                if (!hostPorts.Add(hostPort))
                {
                    errors.Add(new(field + ".HostPort", "This host port is used twice.",
                        RunConfigurationErrorCode.PortHostPortDuplicate) { Index = index });
                    valid = false;
                }
                else
                {
                    // Only a port that is known to be taken or reserved is flagged. A port that could not be checked is not.
                    switch (inUse.StateOf(hostPort))
                    {
                        case HostPortState.InUse:
                            errors.Add(new(field + ".HostPort", "This host port is in use.",
                                RunConfigurationErrorCode.PortHostPortInUse) { Index = index });
                            valid = false;
                            break;
                        case HostPortState.Reserved:
                            errors.Add(new(field + ".HostPort", "Windows doesn't let PodWin use this host port.",
                                RunConfigurationErrorCode.PortHostPortReserved)
                            {
                                Index = index,
                                Subject = hostPort.ToString(CultureInfo.InvariantCulture)
                            });
                            valid = false;
                            break;
                    }
                }
            }

            if (valid)
                result.Add(new(port.HostAddress, port.HostPort!.Value, port.ContainerPort));
        }

        return result.ToImmutable();
    }
}
