using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace PodWin.Core;

public enum ContainerPullPolicy { Always, Missing, Never }

public sealed class ContainerUlimit
{
    public string Name { get; init; } = "";
    public long Soft { get; init; }
    /// <summary>Null uses Soft; -1 is unlimited.</summary>
    public long? Hard { get; init; }
}

public sealed partial class ContainerRunConfiguration
{
    public string? Hostname { get; init; }
    public string? Domainname { get; init; }
    public IReadOnlyList<string> DnsServers { get; init; } = [];
    public IReadOnlyList<string> DnsSearchDomains { get; init; } = [];
    public IReadOnlyList<string> DnsOptions { get; init; } = [];
    public string? PrimaryIpAddress { get; init; }
    /// <summary>Share an exact existing container's network namespace instead of attaching networks.</summary>
    public string? NetworkContainerId { get; init; }
    public bool Interactive { get; init; }
    public bool Tty { get; init; }
    public bool PublishAll { get; init; }
    public ContainerPullPolicy? PullPolicy { get; init; }
    public string? ContainerIdFile { get; init; }
    public long? SharedMemoryBytes { get; init; }
    public int? StopSignal { get; init; }
    public int? StopTimeoutSeconds { get; init; }
    public IReadOnlyList<ContainerUlimit> Ulimits { get; init; } = [];
    public string? RestartPolicy { get; init; }
    public bool? Privileged { get; init; }
    public IReadOnlyList<string> CapabilitiesToAdd { get; init; } = [];
    public IReadOnlyList<string> CapabilitiesToDrop { get; init; } = [];
}

public static partial class ContainerRunCommandBuilder
{
    private static readonly Regex dnsOptionPattern = new(@"\A[A-Za-z0-9_-]+(?::[A-Za-z0-9_.-]+)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static List<string> BuildAdditionalOptions(ContainerRunConfiguration c,
        RuntimeCapabilityContext capabilities, List<RunConfigurationError> errors)
    {
        List<string> arguments = [];
        Add("--hostname", nameof(c.Hostname), c.Hostname, IsDnsName);
        Add("--domainname", nameof(c.Domainname), c.Domainname, IsDnsName);
        AddList("--dns", nameof(c.DnsServers), c.DnsServers, IsIpAddress);
        AddList("--dns-search", nameof(c.DnsSearchDomains), c.DnsSearchDomains, value => value == "." || IsDnsName(value));
        AddList("--dns-option", nameof(c.DnsOptions), c.DnsOptions, value =>
            value is not null && dnsOptionPattern.IsMatch(value));
        Add("--ip", nameof(c.PrimaryIpAddress), c.PrimaryIpAddress, value =>
            IsIpAddress(value) && !value.Contains(':'));
        if (c.NetworkContainerId is { } containerId)
        {
            if (!IsIdentifier(containerId) || c.Networks is not { Count: 0 } ||
                c.PrimaryIpAddress is not null || c.Ports is not { Count: 0 } || c.PublishAll ||
                c.Hostname is not null || c.DnsServers is { Count: > 0 })
                Error(nameof(c.NetworkContainerId),
                    "Use an exact container ID/name without networks, hostname, DNS servers, static IP, or published ports.");
            arguments.AddRange(["--network", "container:" + containerId]);
        }
        if (c.PrimaryIpAddress is not null &&
            (c.Networks is not { Count: 1 } || c.Networks[0] is not { } network ||
             network.Name is "bridge" or "none" or "host"))
            Error(nameof(c.PrimaryIpAddress), "A static IPv4 address requires exactly one user-defined network.");
        if (c.Interactive) arguments.Add("--interactive");
        if (c.Tty) arguments.Add("--tty");
        if (c.PublishAll)
        {
            arguments.Add("--publish-all");
            if (c.Networks?.Any(network => network?.Name == "none") == true)
                Error(nameof(c.PublishAll), "Publishing ports requires networking.");
        }
        if (c.PullPolicy is { } pull)
        {
            if (!Enum.IsDefined(pull)) Error(nameof(c.PullPolicy), "Select always, missing, or never.");
            else arguments.AddRange(["--pull", pull.ToString().ToLowerInvariant()]);
        }
        Add("--cidfile", nameof(c.ContainerIdFile), c.ContainerIdFile, value => IsWindowsAbsolutePath(value, file: true));
        if (c.SharedMemoryBytes is { } shm)
        {
            if (shm < 0) Error(nameof(c.SharedMemoryBytes), "Use a nonnegative byte count.");
            arguments.AddRange(["--shm-size", shm.ToString(CultureInfo.InvariantCulture)]);
        }
        if (c.StopSignal is { } signal)
        {
            if (signal is < 1 or > 31) Error(nameof(c.StopSignal), "Use a Linux signal number from 1 through 31.");
            arguments.AddRange(["--stop-signal", signal.ToString(CultureInfo.InvariantCulture)]);
        }
        if (c.StopTimeoutSeconds is { } timeout)
        {
            if (timeout < -1) Error(nameof(c.StopTimeoutSeconds), "Use -1 for no timeout, or nonnegative seconds.");
            arguments.AddRange(["--stop-timeout", timeout.ToString(CultureInfo.InvariantCulture)]);
        }
        if (c.Ulimits is null) Error(nameof(c.Ulimits), "Provide a limit list, or an empty list.");
        else
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            for (var index = 0; index < c.Ulimits.Count; index++)
            {
                var limit = c.Ulimits[index];
                var field = $"Ulimits[{index}]";
                if (limit is null) { Error(field, "Provide a structured limit."); continue; }
                if (limit.Name is not ("core" or "cpu" or "data" or "fsize" or "locks" or "memlock" or
                    "msgqueue" or "nice" or "nofile" or "nproc" or "rss" or "rtprio" or "rttime" or "sigpending" or "stack") ||
                    !names.Add(limit.Name))
                    Error(field + ".Name", "Use a unique Linux resource limit name.");
                var hard = limit.Hard ?? limit.Soft;
                if (limit.Soft < -1) Error(field + ".Soft", "Use -1 for unlimited or a nonnegative soft limit.");
                if (hard < -1 || (limit.Soft == -1 ? hard != -1 : hard != -1 && hard < limit.Soft))
                    Error(field + ".Hard", "The hard limit must be unlimited or at least the soft limit.");
                arguments.AddRange(["--ulimit", string.Create(CultureInfo.InvariantCulture, $"{limit.Name}={limit.Soft}:{hard}")]);
            }
        }
        if (c.RestartPolicy is { } restart)
        {
            // The SDK has no restart policy setting, so only the command line can carry one, from WSLc 3.1.0.
            if (!OrdinaryRestartPolicyNames.TryParse(restart, out _))
                Error(nameof(c.RestartPolicy), "Use no, on-failure, always or unless-stopped.");
            else
            {
                foreach (var reason in OrdinaryRunRouter.CliRouteUnavailableReasons(capabilities))
                    Error(nameof(c.RestartPolicy), "Unsupported by this runtime: " + reason);
                arguments.AddRange(["--restart", restart]);
            }
        }
        if (c.Privileged is not null) Unsupported(nameof(c.Privileged));
        if (c.CapabilitiesToAdd is null || c.CapabilitiesToAdd.Count != 0) Unsupported(nameof(c.CapabilitiesToAdd));
        if (c.CapabilitiesToDrop is null || c.CapabilitiesToDrop.Count != 0) Unsupported(nameof(c.CapabilitiesToDrop));
        return arguments;

        void Error(string field, string message) => errors.Add(new(field, message));
        void Unsupported(string field) => Error(field, "Unsupported by this runtime: no reviewed 3.0.3/3.0.4 CLI flag exists.");
        void Add(string flag, string field, string? value, Func<string, bool> validate)
        {
            if (value is null) return;
            if (!validate(value)) Error(field, "Use a supported nonempty value without ambiguous syntax or controls.");
            arguments.AddRange([flag, value]);
        }
        void AddList(string flag, string field, IReadOnlyList<string>? values, Func<string, bool> validate)
        {
            if (values is null) { Error(field, "Provide a list, or an empty list."); return; }
            for (var index = 0; index < values.Count; index++)
            {
                if (values[index] is not { } value) Error($"{field}[{index}]", "Provide an explicit value.");
                else Add(flag, $"{field}[{index}]", value, validate);
            }
        }
    }

    private static bool IsIpAddress(string? value) =>
        value is not null && IPAddress.TryParse(value, out var address) &&
        (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || address.ScopeId == 0) &&
        address.ToString() == value;

    private static bool IsDnsName(string? value) => value is { Length: > 0 and <= 253 } &&
        value.Split('.').All(label => label.Length is > 0 and <= 63 &&
            char.IsAsciiLetterOrDigit(label[0]) && char.IsAsciiLetterOrDigit(label[^1]) &&
            label.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'));

    private static IEnumerable<string> AdditionalOptionFields(ContainerRunConfiguration c)
    {
        if (c.Hostname is not null) yield return nameof(c.Hostname);
        if (c.Domainname is not null) yield return nameof(c.Domainname);
        if (c.DnsServers is { Count: > 0 }) yield return nameof(c.DnsServers);
        if (c.DnsSearchDomains is { Count: > 0 }) yield return nameof(c.DnsSearchDomains);
        if (c.DnsOptions is { Count: > 0 }) yield return nameof(c.DnsOptions);
        if (c.PrimaryIpAddress is not null) yield return nameof(c.PrimaryIpAddress);
        if (c.NetworkContainerId is not null) yield return nameof(c.NetworkContainerId);
        if (c.Interactive) yield return nameof(c.Interactive);
        if (c.Tty) yield return nameof(c.Tty);
        if (c.PublishAll) yield return nameof(c.PublishAll);
        if (c.PullPolicy is not null) yield return nameof(c.PullPolicy);
        if (c.ContainerIdFile is not null) yield return nameof(c.ContainerIdFile);
        if (c.SharedMemoryBytes is not null) yield return nameof(c.SharedMemoryBytes);
        if (c.StopSignal is not null) yield return nameof(c.StopSignal);
        if (c.StopTimeoutSeconds is not null) yield return nameof(c.StopTimeoutSeconds);
        if (c.Ulimits is { Count: > 0 }) yield return nameof(c.Ulimits);
        if (c.RestartPolicy is not null) yield return nameof(c.RestartPolicy);
    }
}
