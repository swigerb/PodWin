using System.Collections;
using System.Collections.Immutable;
using System.Reflection;

namespace PodWin.Core;

public sealed record OrdinaryRunPort(string HostAddress, int HostPort, int ContainerPort);

public sealed class OrdinaryContainerRunPlan : IEquatable<OrdinaryContainerRunPlan>
{
    public OrdinaryContainerRunPlan(
        RuntimeSession target,
        string imageReference,
        string imageId,
        string name,
        ImmutableArray<string> command,
        OrdinaryRunPort? port)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(imageReference);
        ArgumentNullException.ThrowIfNull(imageId);
        ArgumentNullException.ThrowIfNull(name);
        if (command.IsDefault)
            throw new ArgumentException("Use a materialized command sequence.", nameof(command));

        Target = target;
        ImageReference = imageReference;
        ImageId = imageId;
        Name = name;
        Command = command;
        Port = port;
    }

    public RuntimeSession Target { get; }
    public string ImageReference { get; }
    public string ImageId { get; }
    public string Name { get; }
    public ImmutableArray<string> Command { get; }
    public OrdinaryRunPort? Port { get; }

    public bool Equals(OrdinaryContainerRunPlan? other) =>
        other is not null &&
        Target == other.Target &&
        string.Equals(ImageReference, other.ImageReference, StringComparison.Ordinal) &&
        string.Equals(ImageId, other.ImageId, StringComparison.Ordinal) &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        CommandsEqual(Command, other.Command) &&
        Equals(Port, other.Port);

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
        hash.Add(Port);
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
        nameof(ContainerRunConfiguration.Ports)
    };

    public static OrdinaryContainerRunValidation Validate(
        ContainerRunConfiguration configuration,
        ImageSummary image,
        RuntimeSession target,
        RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(configuration);
        var command = configuration.Command?.ToArray();
        var ports = configuration.Ports?.ToArray();
        var preview = ContainerRunCommandBuilder.BuildPreview(
            SnapshotForPreview(configuration, command, ports),
            target, capabilities, ContainerCreationMode.Create);
        List<RunConfigurationError> errors = [.. preview.Errors];

        AddUnsupportedFieldErrors(configuration, errors);
        if (string.IsNullOrEmpty(configuration.Name))
            errors.Add(new(nameof(configuration.Name), "A container name is required.", RunConfigurationErrorCode.NameRequired));

        if (command is not null)
            for (var index = 0; index < command.Length; index++)
                if (command[index]?.Length == 0)
                    errors.Add(new($"Command[{index}]", "Command elements cannot be empty.", RunConfigurationErrorCode.CommandArgumentEmpty)
                    {
                        Index = index
                    });

        var port = ValidatePorts(ports, errors);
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
                port)
            : null;

        return new(plan, preview, errors.AsReadOnly());
    }

    private static ContainerRunConfiguration SnapshotForPreview(
        ContainerRunConfiguration configuration,
        string[]? command,
        ContainerPortMapping[]? ports) =>
        new()
        {
            Image = configuration.Image,
            Name = configuration.Name,
            Command = command!,
            AutoRemove = configuration.AutoRemove,
            Detach = configuration.Detach,
            Ports = ports!,
            Environment = configuration.Environment,
            EnvironmentFiles = configuration.EnvironmentFiles,
            Mounts = configuration.Mounts,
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
            RestartPolicy = configuration.RestartPolicy,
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

    private static OrdinaryRunPort? ValidatePorts(
        ContainerPortMapping[]? ports,
        List<RunConfigurationError> errors)
    {
        if (ports is null)
            return null;
        if (ports.Length > 1)
            errors.Add(new(nameof(ContainerRunConfiguration.Ports), "Only one port mapping is supported.", RunConfigurationErrorCode.PortsTooMany));

        OrdinaryRunPort? result = null;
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

            if (valid && ports.Length == 1)
                result = new(port.HostAddress, port.HostPort!.Value, port.ContainerPort);
        }

        return result;
    }
}
