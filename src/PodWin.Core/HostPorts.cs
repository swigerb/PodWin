using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PodWin.Core;

public enum HostPortChoiceKind
{
    /// <summary>The port is free, so it stays as it was asked for.</summary>
    AsRequested,
    /// <summary>The port is in use, and <see cref="HostPortChoice.Port"/> is the next free one above it.</summary>
    Moved,
    /// <summary>The port and every one that was tried above it are in use.</summary>
    NoneFree,
    /// <summary>Windows could not say which ports are in use, so nothing is known.</summary>
    Unknown
}

public readonly record struct HostPortChoice(HostPortChoiceKind Kind, int Port);

/// <summary>
/// The TCP ports that Windows reports as in use on this PC, or nothing when it couldn't report them. A failed read is
/// never an empty list. It comes from the system's own table; PodWin never opens a listener to find out.
/// </summary>
public sealed class HostPortSnapshot
{
    public const int DefaultSearchSpan = 20;

    private readonly ImmutableHashSet<int>? inUse;

    public HostPortSnapshot(IEnumerable<int>? inUse) => this.inUse = inUse?.ToImmutableHashSet();

    public static HostPortSnapshot Unknown { get; } = new(null);

    public bool IsKnown => inUse is not null;

    public bool IsInUse(int port) => inUse?.Contains(port) == true;

    /// <summary>
    /// Keeps <paramref name="preferred"/> when it is free; otherwise takes the next free port, up to
    /// <paramref name="span"/> above it. <paramref name="alsoTaken"/> holds ports that the same form already uses.
    /// </summary>
    public HostPortChoice Choose(int preferred, int span = DefaultSearchSpan, IReadOnlySet<int>? alsoTaken = null)
    {
        if (!IsKnown)
            return new(HostPortChoiceKind.Unknown, preferred);

        bool Free(int port) => !IsInUse(port) && alsoTaken?.Contains(port) != true;
        if (Free(preferred))
            return new(HostPortChoiceKind.AsRequested, preferred);
        for (var port = preferred + 1; port <= Math.Min(preferred + span, 65535); port++)
            if (Free(port))
                return new(HostPortChoiceKind.Moved, port);
        return new(HostPortChoiceKind.NoneFree, preferred);
    }
}

public interface IHostPortReader
{
    HostPortSnapshot Read();
}

/// <summary>Reads the TCP table of Windows: the listeners, and the local ports of connections that a new listener would collide with.</summary>
public sealed class WindowsHostPortReader : IHostPortReader
{
    public HostPortSnapshot Read()
    {
        try
        {
            var properties = IPGlobalProperties.GetIPGlobalProperties();
            return FromEndpoints(
                properties.GetActiveTcpListeners(),
                properties.GetActiveTcpConnections().Select(connection => connection.LocalEndPoint));
        }
        catch (Exception exception) when (
            exception is NetworkInformationException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return HostPortSnapshot.Unknown;
        }
    }

    // A listener on another address of this PC doesn't stop PodWin from using the same port on 127.0.0.1.
    internal static HostPortSnapshot FromEndpoints(IEnumerable<IPEndPoint> listeners, IEnumerable<IPEndPoint> connections) =>
        new(listeners.Concat(connections).Where(Collides).Select(endpoint => endpoint.Port));

    private static bool Collides(IPEndPoint endpoint) =>
        endpoint.Address.Equals(IPAddress.Any) ||
        endpoint.Address.Equals(IPAddress.Loopback) ||
        (endpoint.Address.AddressFamily == AddressFamily.InterNetworkV6 && endpoint.Address.Equals(IPAddress.IPv6Any));
}
