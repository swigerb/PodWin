using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PodWin.Core;

public enum PortLinkScheme
{
    Http,
    Https
}

public enum PortLinkDisabledReason
{
    SchemeRequired,
    UnsupportedScheme,
    UnsupportedProtocol,
    Unbound,
    InvalidPort,
    InvalidAddress,
    RuntimeNotRunning,
    RuntimeStateUnknown
}

public sealed class PublishedPortLink
{
    internal PublishedPortLink(
        string containerPort,
        string protocol,
        string? hostAddress,
        int? hostPort,
        Uri? url,
        PortLinkDisabledReason? disabledReason)
    {
        ContainerPort = containerPort;
        Protocol = protocol;
        HostAddress = hostAddress;
        HostPort = hostPort;
        Url = url;
        DisabledReason = disabledReason;
    }

    public string ContainerPort { get; }
    public string Protocol { get; }
    public string? HostAddress { get; }
    public int? HostPort { get; }
    public Uri? Url { get; }
    public PortLinkDisabledReason? DisabledReason { get; }
    public bool CanOpen => Url is not null && DisabledReason is null;
}

public static class PublishedPortLinkBuilder
{
    public static PublishedPortLink? BuildObservedExplicitLoopback(
        ContainerInspect inspect,
        OrdinaryRunPort requested)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        ArgumentNullException.ThrowIfNull(requested);

        if (GetRuntimeStateReason(inspect.State.Status, inspect.State.Running) is not null ||
            !string.Equals(requested.HostAddress, "127.0.0.1", StringComparison.Ordinal) ||
            !inspect.Ports.TryGetValue(
                $"{requested.ContainerPort.ToString(CultureInfo.InvariantCulture)}/tcp",
                out var bindings) ||
            bindings is not { Length: > 0 })
            return null;

        foreach (var binding in bindings)
        {
            if (binding is null ||
                !string.Equals(binding.HostIp, requested.HostAddress, StringComparison.Ordinal) ||
                !TryParsePort(binding.HostPort, out var hostPort) ||
                hostPort != requested.HostPort)
                continue;

            var uri = CreateUri("http", IPAddress.Loopback, hostPort);
            return IsBrowserLaunchUri(uri)
                ? new(
                    requested.ContainerPort.ToString(CultureInfo.InvariantCulture),
                    "tcp",
                    requested.HostAddress,
                    hostPort,
                    uri,
                    null)
                : null;
        }

        return null;
    }

    public static IReadOnlyList<PublishedPortLink> Build(
        ContainerInspect inspect,
        PortLinkScheme? scheme)
    {
        ArgumentNullException.ThrowIfNull(inspect);

        var stateReason = GetRuntimeStateReason(inspect.State.Status, inspect.State.Running);
        var candidates = new List<PublishedPortLink>();
        foreach (var (key, bindings) in inspect.Ports.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (!TryParseContainerPort(key, out var containerPort, out var protocol))
            {
                candidates.Add(new("", "", null, null, null, PortLinkDisabledReason.InvalidPort));
                continue;
            }

            if (!string.Equals(protocol, "tcp", StringComparison.OrdinalIgnoreCase))
            {
                AddDisabled(candidates, containerPort, "unsupported", bindings,
                    PortLinkDisabledReason.UnsupportedProtocol);
                continue;
            }

            if (bindings is null || bindings.Length == 0)
            {
                candidates.Add(new(containerPort, "tcp", null, null, null, PortLinkDisabledReason.Unbound));
                continue;
            }

            foreach (var binding in bindings)
            {
                if (binding is null || string.IsNullOrEmpty(binding.HostPort))
                {
                    candidates.Add(new(containerPort, "tcp", null, null, null, PortLinkDisabledReason.Unbound));
                    continue;
                }

                if (!TryParsePort(binding.HostPort, out var hostPort))
                {
                    candidates.Add(new(containerPort, "tcp", null, null, null, PortLinkDisabledReason.InvalidPort));
                    continue;
                }

                if (!TryParseHostAddress(binding.HostIp, out var hostAddress))
                {
                    candidates.Add(new(containerPort, "tcp", null, hostPort, null, PortLinkDisabledReason.InvalidAddress));
                    continue;
                }

                var canonicalAddress = hostAddress.ToString();
                if (stateReason is { } unavailableReason)
                {
                    candidates.Add(new(containerPort, "tcp", canonicalAddress, hostPort, null, unavailableReason));
                    continue;
                }

                if (!TryGetScheme(scheme, out var schemeText, out var schemeReason))
                {
                    candidates.Add(new(containerPort, "tcp", canonicalAddress, hostPort, null, schemeReason));
                    continue;
                }

                var uri = CreateUri(schemeText, hostAddress, hostPort);
                candidates.Add(new(containerPort, "tcp", canonicalAddress, hostPort, uri, null));
            }
        }

        return candidates;
    }

    private static void AddDisabled(
        List<PublishedPortLink> candidates,
        string containerPort,
        string protocol,
        ContainerInspectPortBinding[]? bindings,
        PortLinkDisabledReason reason)
    {
        if (bindings is null || bindings.Length == 0)
        {
            candidates.Add(new(containerPort, protocol, null, null, null, reason));
            return;
        }

        foreach (var binding in bindings)
            candidates.Add(new(containerPort, protocol, null, null, null, reason));
    }

    private static bool TryParseContainerPort(string key, out string port, out string protocol)
    {
        port = "";
        protocol = "";
        var separator = key.IndexOf('/');
        if (separator <= 0 || separator != key.LastIndexOf('/') ||
            !TryParsePort(key[..separator], out var parsedPort))
            return false;

        port = parsedPort.ToString(CultureInfo.InvariantCulture);
        protocol = key[(separator + 1)..];
        return protocol.Length > 0;
    }

    private static bool TryParsePort(string value, out int port) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
        port is >= 1 and <= 65535;

    private static bool TryParseHostAddress(string value, out IPAddress address)
    {
        if (string.IsNullOrEmpty(value))
        {
            address = IPAddress.Loopback;
            return true;
        }

        if (value.Contains('%') || value.Contains('[') || value.Contains(']') ||
            value.Any(char.IsWhiteSpace) ||
            !IPAddress.TryParse(value, out var parsed))
        {
            address = IPAddress.None;
            return false;
        }

        address = parsed.AddressFamily switch
        {
            AddressFamily.InterNetwork when parsed.Equals(IPAddress.Any) => IPAddress.Loopback,
            AddressFamily.InterNetworkV6 when parsed.Equals(IPAddress.IPv6Any) => IPAddress.IPv6Loopback,
            _ => parsed
        };
        return (address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6) &&
            IPAddress.IsLoopback(address);
    }

    public static bool IsBrowserLaunchUri(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } ||
            uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 ||
            !IPAddress.TryParse(uri.DnsSafeHost, out var address) ||
            !IPAddress.IsLoopback(address) ||
            uri.Port is < 1 or > 65535)
            return false;

        var host = address.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{address}]"
            : address.ToString();
        return string.Equals(uri.OriginalString, $"{uri.Scheme}://{host}:{uri.Port}", StringComparison.Ordinal);
    }

    private static PortLinkDisabledReason? GetRuntimeStateReason(string state, bool running)
    {
        if (string.Equals(state, "running", StringComparison.OrdinalIgnoreCase) && running)
            return null;

        if (string.IsNullOrWhiteSpace(state) ||
            string.Equals(state, "unknown", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(state, "running", StringComparison.OrdinalIgnoreCase) ||
            running)
            return PortLinkDisabledReason.RuntimeStateUnknown;

        return PortLinkDisabledReason.RuntimeNotRunning;
    }

    private static bool TryGetScheme(
        PortLinkScheme? scheme,
        out string schemeText,
        out PortLinkDisabledReason reason)
    {
        switch (scheme)
        {
            case PortLinkScheme.Http:
                schemeText = "http";
                reason = default;
                return true;
            case PortLinkScheme.Https:
                schemeText = "https";
                reason = default;
                return true;
            case null:
                schemeText = "";
                reason = PortLinkDisabledReason.SchemeRequired;
                return false;
            default:
                schemeText = "";
                reason = PortLinkDisabledReason.UnsupportedScheme;
                return false;
        }
    }

    private static Uri CreateUri(string scheme, IPAddress address, int port)
    {
        var host = address.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{address}]"
            : address.ToString();
        var value = $"{scheme}://{host}:{port.ToString(CultureInfo.InvariantCulture)}";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 ||
            uri.OriginalString != value)
            throw new InvalidOperationException("Validated port data did not produce a safe browser URI.");

        return uri;
    }
}
