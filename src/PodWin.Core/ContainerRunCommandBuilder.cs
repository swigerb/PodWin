using System.Globalization;
using System.Text.RegularExpressions;

namespace PodWin.Core;

/// <summary>
/// Plans exact-session CLI syntax; it neither authorizes nor executes mutation.
/// Execution still requires SDK ownership, specific consent, and a qualified adapter.
/// Grammar reference: microsoft/WSL commit 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0,
/// src/windows/wslc/{commands/Container*Command.cpp,arguments/ArgumentParser.cpp,arguments/ArgumentDefinitions.h}.
/// Validation: arguments/{ArgumentValidation,SpecParsing}.cpp, services/ContainerService.cpp;
/// health shell behavior: src/windows/wslcsession/WSLCContainer.cpp.
/// Also reviewed at stable 3.0.3 (15ea3b3846c5f18318722d1381186b2ff6ed72eb) and
/// 3.0.4 (ce886386d3093e339593e2729a0721972546fa69).
/// CLI preview is not an SDK mapping: the SDK that PodWin is built with (see <see cref="WslcSdk"/>) lacks entrypoint,
/// user, labels, CPU/memory, restart policy and health settings. Do not silently drop them in a future adapter.
/// </summary>
public static partial class ContainerRunCommandBuilder
{
    private static readonly Regex environmentNamePattern = new(@"\A[A-Za-z_][A-Za-z0-9_]*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex namedVolumePattern = new(@"\A[A-Za-z0-9][A-Za-z0-9_.-]+\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex userPattern = new(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*(?::[A-Za-z0-9_][A-Za-z0-9_.-]*)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex identifierPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9_.-]*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static ContainerRunPreview BuildPreview(ContainerRunConfiguration configuration,
        RuntimeSession session, RuntimeCapabilityContext capabilities, ContainerCreationMode mode)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        List<RunConfigurationError> errors = [];
        var command = configuration.Command?.ToArray();
        var ports = configuration.Ports?.ToArray();
        var environment = configuration.Environment?.ToArray();
        var environmentFiles = configuration.EnvironmentFiles?.ToArray();
        var mounts = configuration.Mounts?.ToArray();
        var networks = configuration.Networks?.ToArray();
        var entrypoint = configuration.Entrypoint?.ToArray();
        var labels = configuration.Labels?.ToArray();
        var health = configuration.HealthCheck;
        var additionalArguments = BuildAdditionalOptions(configuration, capabilities, errors);
        if (mode is not (ContainerCreationMode.Create or ContainerCreationMode.Run))
            errors.Add(new(nameof(mode), "Select create or run."));
        if (session.Id < 0 || !IsToken(session.Name) || session.Name.StartsWith('-'))
            errors.Add(new(nameof(session), "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid));
        if (!ImageReferenceValidator.IsValid(configuration.Image))
            errors.Add(new(nameof(configuration.Image), "Use a lowercase image path with an optional registry/port, tag, or sha256 digest.",
                RunConfigurationErrorCode.ImageReferenceInvalid));
        if (configuration.Name is { } name &&
            (name.Length == 0 || !char.IsAsciiLetterOrDigit(name[0]) ||
             name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-'))))
            errors.Add(new(nameof(configuration.Name), "Use an alphanumeric first character, followed by letters, digits, _, . or -.",
                RunConfigurationErrorCode.NameInvalid));
        if (command is null)
            errors.Add(new(nameof(configuration.Command), "Provide an argv list, or an empty list to use the image command.",
                RunConfigurationErrorCode.CommandArgumentInvalid));
        else
            for (var index = 0; index < command.Length; index++)
                if (command[index] is null || command[index].Contains('\0') || !IsWellFormedPath(command[index]) ||
                    (index == 0 && string.IsNullOrWhiteSpace(command[index])))
                    errors.Add(new($"Command[{index}]", "Provide a nonempty executable and NUL-free arguments.",
                        RunConfigurationErrorCode.CommandArgumentInvalid));
        if (mode == ContainerCreationMode.Create && configuration.Detach)
            errors.Add(new(nameof(configuration.Detach), "Detach is available only for run, not create."));
        if (ports is null)
            errors.Add(new(nameof(configuration.Ports), "Provide a port list, or an empty list.", RunConfigurationErrorCode.PortMappingRequired));
        else
            for (var index = 0; index < ports.Length; index++)
            {
                var port = ports[index];
                if (port is null || port.ContainerPort is < 1 or > 65535 ||
                    port.HostPort is < 1 or > 65535 ||
                    port.ContainerPortEnd is < 1 or > 65535 || port.ContainerPortEnd < port.ContainerPort ||
                    port.HostPortEnd is < 1 or > 65535 || port.HostPortEnd < port.HostPort ||
                    port.HostPortEnd is not null && port.HostPort is null ||
                    port.HostPort is not null && (port.HostPortEnd ?? port.HostPort) - port.HostPort !=
                        (port.ContainerPortEnd ?? port.ContainerPort) - port.ContainerPort ||
                    port.Protocol is not (ContainerPortProtocol.Tcp or ContainerPortProtocol.Udp) ||
                    !IsIpAddress(port.HostAddress))
                    errors.Add(new($"Ports[{index}]", "Use an explicit canonical IPv4/IPv6 address, ascending matching port ranges in 1-65535 (or null host port), and TCP or UDP.",
                        RunConfigurationErrorCode.PortMappingInvalid));
            }
        if (environment is null)
            errors.Add(new(nameof(configuration.Environment), "Provide an environment list, or an empty list."));
        else
            for (var index = 0; index < environment.Length; index++)
            {
                var variable = environment[index];
                if (variable is null || variable.Name is null ||
                    !environmentNamePattern.IsMatch(variable.Name) ||
                    variable.Value is null || variable.Value.Contains('\0') || !IsWellFormedPath(variable.Value))
                    errors.Add(new($"Environment[{index}]", "Use a portable variable name and an explicit NUL-free value; host inheritance is not supported."));
            }
        if (environmentFiles is null)
            errors.Add(new(nameof(configuration.EnvironmentFiles), "Provide an environment-file list, or an empty list."));
        else
            for (var index = 0; index < environmentFiles.Length; index++)
                if (!IsWindowsAbsolutePath(environmentFiles[index], file: true))
                    errors.Add(new($"EnvironmentFiles[{index}]", "Use an absolute drive-qualified or UNC Windows file path without device names, controls, or ambiguous segments."));
        if (mounts is null)
            errors.Add(new(nameof(configuration.Mounts), "Provide a mount list, or an empty list."));
        else
        {
            HashSet<string> targets = new(StringComparer.Ordinal);
            for (var index = 0; index < mounts.Length; index++)
            {
                var mount = mounts[index];
                if (mount is null)
                {
                    errors.Add(new($"Mounts[{index}]", "Provide a bind mount or named volume."));
                    continue;
                }
                if (!Enum.IsDefined(mount.Kind))
                    errors.Add(new($"Mounts[{index}].Kind", "Select bind, named volume, anonymous volume, or tmpfs."));
                else if (mount.Kind == ContainerMountKind.Bind ? !IsBindSource(mount.Source) :
                    mount.Kind != ContainerMountKind.NamedVolume ? mount.Source != "" :
                    mount.Source is null || !namedVolumePattern.IsMatch(mount.Source))
                    errors.Add(new($"Mounts[{index}].Source", "Use an absolute drive/UNC bind path, a named volume of at least two ASCII characters, or an empty source for anonymous/tmpfs mounts."));
                var target = RunInputRules.NormalizeMountTarget(mount.Target);
                if (!IsMountTarget(target))
                    errors.Add(new($"Mounts[{index}].Target", "Use an absolute Linux path without empty, dot, or parent segments, controls, or surrounding segment whitespace."));
                else if (!targets.Add(target))
                    errors.Add(new($"Mounts[{index}].Target", "Each mount destination must be unique."));
                ValidateMountOptions(mount, $"Mounts[{index}]", errors);
            }
        }
        if (networks is null)
            errors.Add(new(nameof(configuration.Networks), "Provide a network list, or an empty list to use the runtime default."));
        else
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            for (var index = 0; index < networks.Length; index++)
            {
                var network = networks[index];
                var field = $"Networks[{index}]";
                if (network is null)
                {
                    errors.Add(new(field, "Provide a network attachment."));
                    continue;
                }
                if (!IsIdentifier(network.Name))
                    errors.Add(new(field + ".Name", "Unsupported network syntax; use a plain ASCII network name, not host/container mode or inline options."));
                else if (network.Name.Equals("host", StringComparison.OrdinalIgnoreCase))
                    errors.Add(new(field + ".Name", "Host networking is unsupported by the reviewed WSLc CLI."));
                else if (!names.Add(network.Name))
                    errors.Add(new(field + ".Name", "Each network must be unique."));
                if (network.Name is "bridge" or "none" && networks.Length > 1)
                    errors.Add(new(field + ".Name", "Built-in network modes cannot be combined with additional networks."));
                if (network.Name == "none" && ports is { Length: > 0 })
                    errors.Add(new(nameof(configuration.Ports), "Publishing ports requires networking."));
                if (network.Aliases is null)
                    errors.Add(new(field + ".Aliases", "Provide an alias list, or an empty list."));
                else
                {
                    HashSet<string> aliases = new(StringComparer.Ordinal);
                    for (var aliasIndex = 0; aliasIndex < network.Aliases.Count; aliasIndex++)
                    {
                        var alias = network.Aliases[aliasIndex];
                        if (!IsIdentifier(alias) || !aliases.Add(alias))
                            errors.Add(new($"{field}.Aliases[{aliasIndex}]", "Use a unique plain ASCII alias without inline option delimiters."));
                        if (network.Name is "bridge" or "none")
                            errors.Add(new($"{field}.Aliases[{aliasIndex}]", "Aliases require a user-defined network."));
                    }
                }
            }
        }
        if (entrypoint is { Length: > 1 })
            errors.Add(new(nameof(configuration.Entrypoint), "Unsupported exec-form entrypoint: the reviewed CLI accepts only one executable, not an argv vector."));
        if (entrypoint is { Length: 1 } && !IsLiteral(entrypoint[0]))
            errors.Add(new("Entrypoint[0]", "Use a nonempty NUL-free executable; use an empty list to clear the image entrypoint."));
        if (configuration.WorkingDirectory is { } directory &&
            (!IsLiteral(directory) || !directory.StartsWith('/') || directory.Any(char.IsControl)))
            errors.Add(new(nameof(configuration.WorkingDirectory), "Use an absolute Linux working directory without controls."));
        if (configuration.User is { } user &&
            !userPattern.IsMatch(user))
            errors.Add(new(nameof(configuration.User), "Use a user name or numeric UID, optionally followed by :group or :GID."));
        if (labels is null)
            errors.Add(new(nameof(configuration.Labels), "Provide a label list, or an empty list."));
        else
            for (var index = 0; index < labels.Length; index++)
            {
                var label = labels[index];
                if (label is null || !IsLiteral(label.Key) || label.Key.Contains('='))
                    errors.Add(new($"Labels[{index}].Key", "Provide a nonempty NUL-free label key without equals signs."));
                if (label is not null && (label.Value is null || label.Value.Contains('\0') || !IsWellFormedPath(label.Value)))
                    errors.Add(new($"Labels[{index}].Value", "Provide an explicit NUL-free label value; empty is allowed."));
            }
        // WSLc parses CPU counts as double then truncates to int64 nanocpus. Keep bounded fixed precision.
        if (configuration.Cpus is { } cpus &&
            (cpus <= 0 || cpus > 9_223_372_036m || cpus * 1_000_000_000m != decimal.Truncate(cpus * 1_000_000_000m)))
            errors.Add(new(nameof(configuration.Cpus), "Use a positive CPU count up to 9223372036 with at most nine fractional digits."));
        else if (configuration.Cpus is { } exactCpus &&
            (long)((double)exactCpus * 1_000_000_000d) != exactCpus * 1_000_000_000m)
            errors.Add(new(nameof(configuration.Cpus), "Unsupported CPU precision: the reviewed CLI would truncate this count to a different nanocpu value."));
        if (configuration.MemoryBytes is < 0)
            errors.Add(new(nameof(configuration.MemoryBytes), "Use a nonnegative byte count; zero requests no memory limit."));
        if (configuration.Gpus is { } gpus && gpus != "all")
            errors.Add(new(nameof(configuration.Gpus), "Unsupported GPU selection: the reviewed CLI accepts only all."));
        if (health is not null)
        {
            if (health.ShellCommand is { } shell && !IsLiteral(shell))
                errors.Add(new("HealthCheck.ShellCommand", "Provide a nonempty, NUL-free explicit shell health command."));
            if (health.Disable && health.ShellCommand is not null)
                errors.Add(new("HealthCheck.Disable", "A health command cannot be combined with a disabled health check."));
            if (health.Command is not null)
                errors.Add(new("HealthCheck.Command", "Unsupported exec-form health command: WSLc --health-cmd uses shell semantics; argv is never joined into shell text."));
            ValidateHealthNumber(health.IntervalNanoseconds, "IntervalNanoseconds");
            ValidateHealthNumber(health.TimeoutNanoseconds, "TimeoutNanoseconds");
            ValidateHealthNumber(health.StartPeriodNanoseconds, "StartPeriodNanoseconds");
            ValidateHealthNumber(health.Retries, "Retries");

            void ValidateHealthNumber(long? value, string field)
            {
                if (value is < 0)
                    errors.Add(new("HealthCheck." + field, "Use a nonnegative value; zero inherits the runtime default."));
                else if (value is > 9_007_199_254_740_992)
                    errors.Add(new("HealthCheck." + field, "Unsupported duration precision: use at most 9007199254740992 nanoseconds for an exact CLI conversion."));
                if (health.Disable && value is not null)
                    errors.Add(new("HealthCheck." + field, "Health overrides cannot be combined with a disabled health check."));
            }
            if (health.Disable && health.Command is not null)
                errors.Add(new("HealthCheck.Disable", "A health command cannot be combined with a disabled health check."));
        }
        foreach (var reason in RuntimeCapabilities.Evaluate(
            capabilities, RuntimeOperation.ContainerCreateStartStopDelete).UnavailableReasons)
            AddCapabilityError(nameof(capabilities), reason, RunConfigurationErrorCode.CapabilityUnavailable);
        if (configuration.Gpus is not null)
            foreach (var reason in RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.Gpu).UnavailableReasons)
                if (!errors.Any(error => error.Field == nameof(configuration.Gpus) && error.Message == reason))
                    errors.Add(new(nameof(configuration.Gpus), reason));
        if (!RuntimeCapabilities.IsReviewedClientVersion(capabilities.ClientVersion))
            AddCapabilityError(nameof(capabilities.ClientVersion), "CLI preview requires a reviewed WSLc client version.",
                RunConfigurationErrorCode.ClientVersionUnreviewed);

        void AddCapabilityError(string field, string reason, RunConfigurationErrorCode code)
        {
            var first = errors.Count;
            errors.Add(new(field, reason));
            foreach (var additionalField in AdditionalOptionFields(configuration))
                errors.Add(new(additionalField, reason));
            if (ports is { Length: > 0 })
                errors.Add(new(nameof(configuration.Ports), reason));
            if (environment is { Length: > 0 })
                errors.Add(new(nameof(configuration.Environment), reason));
            if (environmentFiles is { Length: > 0 })
                errors.Add(new(nameof(configuration.EnvironmentFiles), reason));
            if (mounts is { Length: > 0 })
                errors.Add(new(nameof(configuration.Mounts), reason));
            if (networks is { Length: > 0 })
                errors.Add(new(nameof(configuration.Networks), reason));
            if (entrypoint is not null)
                errors.Add(new(nameof(configuration.Entrypoint), reason));
            if (configuration.WorkingDirectory is not null)
                errors.Add(new(nameof(configuration.WorkingDirectory), reason));
            if (configuration.User is not null)
                errors.Add(new(nameof(configuration.User), reason));
            if (labels is { Length: > 0 })
                errors.Add(new(nameof(configuration.Labels), reason));
            if (configuration.Cpus is not null)
                errors.Add(new(nameof(configuration.Cpus), reason));
            if (configuration.MemoryBytes is not null)
                errors.Add(new(nameof(configuration.MemoryBytes), reason));
            if (configuration.Gpus is not null)
                errors.Add(new(nameof(configuration.Gpus), reason));
            if (health is not null)
                errors.Add(new(nameof(configuration.HealthCheck), reason));
            for (var index = first; index < errors.Count; index++)
                errors[index] = errors[index] with { Code = code };
        }

        List<string> arguments = [];
        if (errors.Count == 0)
        {
            arguments.AddRange(["--session", session.Name, "container",
                mode == ContainerCreationMode.Create ? "create" : "run"]);
            if (configuration.Name is not null)
                arguments.AddRange(["--name", configuration.Name]);
            if (configuration.AutoRemove)
                arguments.Add("--rm");
            if (configuration.Detach)
                arguments.Add("--detach");
            foreach (var port in ports!)
            {
                var protocol = port.Protocol == ContainerPortProtocol.Tcp ? "tcp" : "udp";
                var address = port.HostAddress.Contains(':') ? "[" + port.HostAddress + "]" : port.HostAddress;
                arguments.AddRange(["--publish",
                    $"{address}:{PortRange(port.HostPort, port.HostPortEnd)}:{PortRange(port.ContainerPort, port.ContainerPortEnd)}/{protocol}"]);
            }
            static string PortRange(int? start, int? end) => start?.ToString(CultureInfo.InvariantCulture) +
                (end is { } last ? "-" + last.ToString(CultureInfo.InvariantCulture) : "");
            // WSLc processes files before explicit variables, regardless of CLI ordering. No file reads here.
            foreach (var path in environmentFiles!)
                arguments.AddRange(["--env-file", path]);
            foreach (var variable in environment!)
                arguments.AddRange(["--env", $"{variable.Name}={variable.Value}"]);
            foreach (var mount in mounts!)
                arguments.AddRange(FormatMountArguments(mount));
            foreach (var network in networks!)
                arguments.AddRange(["--network", "name=" + network.Name +
                    string.Concat(network.Aliases.Select(alias => ",alias=" + alias))]);
            if (entrypoint is not null)
                arguments.AddRange(["--entrypoint", entrypoint.Length == 0 ? "" : entrypoint[0]]);
            if (configuration.WorkingDirectory is not null)
                arguments.AddRange(["--workdir", configuration.WorkingDirectory]);
            if (configuration.User is not null)
                arguments.AddRange(["--user", configuration.User]);
            foreach (var label in labels!)
                arguments.AddRange(["--label", label.Key + "=" + label.Value]);
            if (configuration.Cpus is { } cpuCount)
                arguments.AddRange(["--cpus", cpuCount.ToString("0.#########", CultureInfo.InvariantCulture)]);
            if (configuration.MemoryBytes is { } memory)
                arguments.AddRange(["--memory", memory.ToString(CultureInfo.InvariantCulture)]);
            if (configuration.Gpus is not null)
                arguments.AddRange(["--gpus", "all"]);
            arguments.AddRange(additionalArguments);
            if (health is not null)
            {
                if (health.Disable)
                    arguments.Add("--no-healthcheck");
                if (health.ShellCommand is not null)
                    arguments.AddRange(["--health-cmd", health.ShellCommand]);
                AddHealthNumber("--health-interval", health.IntervalNanoseconds, "ns");
                AddHealthNumber("--health-timeout", health.TimeoutNanoseconds, "ns");
                AddHealthNumber("--health-start-period", health.StartPeriodNanoseconds, "ns");
                AddHealthNumber("--health-retries", health.Retries, "");
            }
            void AddHealthNumber(string flag, long? value, string suffix)
            {
                if (value is { } number)
                    arguments.AddRange([flag, number.ToString(CultureInfo.InvariantCulture) + suffix]);
            }
            // The first positional (image) anchors forwarding; all options must precede it.
            arguments.Add(configuration.Image);
            arguments.AddRange(command!);
        }
        return new(arguments, errors);
    }

    internal static bool IsToken(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl) && IsWellFormedPath(value);

    private static bool IsLiteral(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Contains('\0') && IsWellFormedPath(value);

    private static bool IsIdentifier(string? value) =>
        value is not null && identifierPattern.IsMatch(value);

    private static bool IsBindSource(string? value) => IsWindowsAbsolutePath(value, file: false);

    internal static bool IsNamedVolumeName(string? value) => value is not null && namedVolumePattern.IsMatch(value);

    internal static bool IsMountTarget(string? value) =>
        value is { Length: > 1 } && IsWellFormedPath(value) && value.StartsWith('/') &&
        !value.Any(char.IsControl) && value[1..].Split('/').All(segment =>
            segment.Length > 0 && segment is not ("." or "..") &&
            !char.IsWhiteSpace(segment[0]) && !char.IsWhiteSpace(segment[^1]));

    private static bool IsWellFormedPath(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            if (char.IsHighSurrogate(value[index]))
            {
                if (++index == value.Length || !char.IsLowSurrogate(value[index]))
                    return false;
            }
            else if (char.IsLowSurrogate(value[index]))
                return false;
        }
        return true;
    }

}
